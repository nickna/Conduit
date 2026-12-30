using System.Threading.Channels;

using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Messaging;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.SchemaStartupFixtures;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;
using Npgsql;
using StackExchange.Redis;
using Wolverine;
using Wolverine.Postgresql;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class IpFilterRepositoryParityTests
{
    [Fact]
    public async Task HandleAsync_CompetingGatewayConsumers_RefreshBothWarmRuleCaches()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        // The production queue schema has a fixed name, so isolate the entire database.
        var database = await SchemaStartupDatabase.CreateAsync(_fixture.ConnectionString, false, token);
        try
        {
            await using var source = NpgsqlDataSource.Create(database.ConnectionString);
            var factory = new TestDbContextFactory(source);
            await using (var context = factory.CreateDbContext())
            {
                await context.Database.MigrateAsync(token);
                context.VirtualKeyGroups.Add(new VirtualKeyGroup { Id = 41, GroupName = "ip-rules" });
                context.VirtualKeys.Add(new VirtualKey
                {
                    Id = 41, KeyName = "ip-rules", KeyHash = "test-key-hash", VirtualKeyGroupId = 41
                });
                await context.SaveChangesAsync(token);
            }

            var ef = new IpFilterRepository(factory, NullLogger<IpFilterRepository>.Instance);
            var deliveries = Channel.CreateUnbounded<IpFilterChanged>();
            using var admin = BuildHost(database, deliveries.Writer);
            using var first = BuildHost(database, deliveries.Writer, ef);
            using var second = BuildHost(database, deliveries.Writer, new NpgsqlIpFilterRepository(source));
            var gateways = new[] { first, second };
            try
            {
                await admin.StartAsync(token);
                await first.StartAsync(token);
                await second.StartAsync(token);
                foreach (var gateway in gateways)
                    await gateway.Services.GetRequiredService<ApplicationCacheGeneration>()
                        .GetAsync(ApplicationCacheDomain.IpFilters, token);

                using var scope = admin.Services.CreateScope();
                var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
                var writer = new AdminIpFilterService(ef, Mock.Of<IGlobalSettingRepository>(),
                    Mock.Of<IOptionsMonitor<IpFilterOptions>>(), NullLogger<AdminIpFilterService>.Instance, bus, factory);

                await CheckBothAsync(global: true, perKey: true);
                var global = await writer.CreateFilterAsync(new() { IpAddressOrCidr = "192.0.2.1" });
                Assert.True(global.Success, global.ErrorMessage);
                await DeliveredAsync(global.Filter!.Id, "Created");
                await CheckBothAsync(global: false, perKey: true);

                var scoped = await writer.CreateFilterAsync(new() { IpAddressOrCidr = "198.51.100.2", VirtualKeyId = 41 });
                Assert.True(scoped.Success, scoped.ErrorMessage);
                var created = await DeliveredAsync(scoped.Filter!.Id, "Created");
                await CheckBothAsync(global: false, perKey: false);

                var update = await writer.UpdateFilterConditionalAsync(global.Filter.Id,
                    new() { IsEnabled = false }, new(["*"]), token);
                Assert.True(update.Success, update.ErrorMessage);
                await DeliveredAsync(global.Filter.Id, "Updated");
                await CheckBothAsync(global: true, perKey: false);

                var delete = await writer.DeleteFilterConditionalAsync(scoped.Filter.Id, new(["*"]), token);
                Assert.True(delete.Success, delete.ErrorMessage);
                await DeliveredAsync(scoped.Filter.Id, "Deleted");
                await CheckBothAsync(global: true, perKey: true);

                // Redelivery of an old create must never restore a deleted rule.
                await bus.PublishAsync(created, token);
                var duplicate = await DeliveredAsync(scoped.Filter.Id, "Created");
                Assert.Equal(created.CorrelationId, duplicate.CorrelationId);
                await CheckBothAsync(global: true, perKey: true);
                Assert.False(deliveries.Reader.TryRead(out _));
            }
            finally
            {
                await Task.WhenAll(admin.StopAsync(), first.StopAsync(), second.StopAsync());
            }

            async Task<IpFilterChanged> DeliveredAsync(int filterId, string change)
            {
                var message = await deliveries.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal((filterId, change), (message.FilterId, message.ChangeType));
                return message;
            }

            async Task CheckBothAsync(bool global, bool perKey)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                foreach (var gatewayScope in gateways.Select(gateway => gateway.Services.CreateScope()))
                {
                    using (gatewayScope)
                    {
                        var service = gatewayScope.ServiceProvider.GetRequiredService<IIpFilterService>();
                        while (await service.IsIpAllowedAsync("192.0.2.1") != global ||
                            await service.IsIpAllowedForVirtualKeyAsync("198.51.100.2", 41) != perKey)
                            await Task.Delay(20, deadline.Token);
                    }
                }
            }
        }
        finally
        {
            await SchemaStartupDatabase.DropAsync(_fixture.ConnectionString, database.Name);
            using var redis = await ConnectionMultiplexer.ConnectAsync(_fixture.RedisConnectionString);
            var prefix = new ApplicationCacheOptions { Environment = database.Name }.Prefix;
            await redis.GetDatabase().KeyDeleteAsync(prefix + "generation:" + ApplicationCacheOptions.Tag(ApplicationCacheDomain.IpFilters));
        }
    }

    private IHost BuildHost(SchemaStartupDatabase database, ChannelWriter<IpFilterChanged> deliveries,
        IIpFilterRepository? repository = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [WolverineMessagingExtensions.AutoProvisionKey] = "true",
            ["ApplicationCache:DistributedReadTimeout"] = "00:00:01"
        }).Build();
        return new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddMetrics();
                services.AddWolverineEventBus();
                if (repository is null) return;
                services.AddConduitApplicationCache(config, database.Name, _fixture.RedisConnectionString);
                services.AddSingleton(repository);
                services.AddSingleton(Mock.Of<IGlobalSettingsCacheService>());
                services.AddScoped<IIpFilterService, IpFilterService>();
            })
            .AddConduitWolverine(config, database.ConnectionString,
                repository is null ? "ip-admin" : "ip-gateway", options =>
                {
                    options.ApplicationAssembly = typeof(IpFilterCacheInvalidationHandler).Assembly;
                    options.UseSystemTextJsonForSerialization(CoreMessagingJsonContext.Configure);
                    options.ApplyConduitPublishRouting();
                    if (repository is null) return;
                    options.AddEventSubscription<IpFilterChanged, IpFilterCacheInvalidationHandler>();
                    options.Services.AddSingleton<IEventHandler<IpFilterChanged>>(new DeliveryObserver(deliveries));
                    options.ListenToPostgresqlQueue(ConduitMessagingTopology.GatewayEventsQueue)
                        .PollingInterval(TimeSpan.FromMilliseconds(50));
                }).Build();
    }

    private sealed class DeliveryObserver(ChannelWriter<IpFilterChanged> deliveries) : IEventHandler<IpFilterChanged>
    {
        public Task HandleAsync(IpFilterChanged message, IEventContext context) =>
            deliveries.WriteAsync(message).AsTask();
    }
}
