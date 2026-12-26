using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Configuration;
using ConduitLLM.Core.Messaging;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Metrics;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Validation;
using ConduitLLM.Messaging.Wolverine;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Networks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Testcontainers.PostgreSql;
using Wolverine;
using Wolverine.Postgresql;
using Wolverine.Runtime;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Consumers;

namespace ConduitLLM.IntegrationTests.Infrastructure;

[CollectionDefinition("Durable media dispatch", DisableParallelization = true)]
public sealed class MediaDispatchCollection : ICollectionFixture<MediaDispatchFixture>;

public sealed class MediaDispatchFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres;
    public INetwork Network { get; } = new NetworkBuilder().Build();

    public MediaDispatchFixture() =>
        _postgres = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("media_dispatch")
            .WithUsername("conduit").WithPassword("conduitpass")
            .WithNetwork(Network).WithNetworkAliases("postgres").Build();

    public string ConnectionString => _postgres.GetConnectionString();
    public Mock<ILLMClient> Provider { get; } = new();
    public Mock<IDistributedCache> Cache { get; } = new();
    public Mock<IMediaStorageService> RecoveryStorage { get; } = new();
    public Mock<IHttpClientFactory> RecoveryClients { get; } = new();
    public int RecoveryNotifications;
    public int HandledImages;
    public Func<Task>? BeforeKeyValidation { get; set; }
    public IBatchSpendUpdateService? Reservations { get; set; }
    public Mock<IWebhookDeliveryNotificationService> WebhookNotifications { get; } = new();
    public IWebhookAdmission? ReceiverAdmission { get; set; }

    public ConduitDbContext Db() => new(new DbContextOptionsBuilder<ConduitDbContext>()
        .UseNpgsql(ConnectionString).Options);
    public IAsyncTaskRepository Repository() => new AsyncTaskRepository(new Factory(this), NullLogger<AsyncTaskRepository>.Instance);
    public async Task InitializeAsync()
    {
        await Network.CreateAsync();
        await _postgres.StartAsync();
        await using var db = Db();
        await db.Database.MigrateAsync();
        db.VirtualKeyGroups.Add(new VirtualKeyGroup { Id = 1, GroupName = "media-test", Balance = 100 });
        db.VirtualKeys.Add(new VirtualKey { Id = 1, KeyName = "media-test", KeyHash = "test-hash", VirtualKeyGroupId = 1 });
        await db.SaveChangesAsync();
        using var host = Host(worker: false);
        await host.StartAsync();
        await host.StopAsync();
    }
    public async Task DisposeAsync()
    {
        // Dependent native app/Redis containers belong to the test method and are
        // disposed before this collection fixture removes its PostgreSQL/network.
        Exception? postgresFailure = null;
        try { await _postgres.DisposeAsync(); }
        catch (Exception exception) { postgresFailure = exception; }
        try { await Network.DisposeAsync(); }
        catch (Exception exception)
        {
            if (postgresFailure is not null)
                throw new AggregateException("Media fixture PostgreSQL and network cleanup failed.", postgresFailure, exception);
            throw;
        }
        if (postgresFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(postgresFailure).Throw();
    }

    public IHost Host(bool worker, bool notificationsFail = false, bool webhooks = false, string durabilitySchema = "wolverine_media_test", bool reconciliation = false)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [WolverineMessagingExtensions.SchemaNameKey] = durabilitySchema,
            [WolverineMessagingExtensions.AutoProvisionKey] = "true"
        }).Build();
        return Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .ConfigureLogging(log => { log.ClearProviders(); if (Environment.GetEnvironmentVariable("CONDUIT_MEDIA_TEST_LOG") == "1") log.AddConsole(); })
            .ConfigureServices(services =>
            {
                services.AddWolverineEventBus();
                services.AddMetrics();
                if (notificationsFail)
                {
                    var failedBus = new Mock<IEventBus>();
                    failedBus.Setup(bus => bus.PublishAsync(It.IsAny<AsyncTaskCreated>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(new IOException("Optional notification unavailable"));
                    failedBus.Setup(bus => bus.PublishAsync(It.IsAny<AsyncTaskUpdated>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(new IOException("Optional terminal notification unavailable"));
                    services.AddSingleton(failedBus.Object);
                }
                services.AddScoped<IMediaTaskSubmission, MediaTaskSubmission>();
                services.AddSingleton(Cache.Object);
                services.AddScoped<IMediaTaskRecovery, MediaTaskRecovery>();
                services.AddScoped<IMediaTaskTerminalWriter, MediaTaskTerminalWriter>();
                services.AddScoped<IAsyncTaskService>(sp => new HybridAsyncTaskService(
                    new EfAsyncTaskRuntimeStore(Repository()), Cache.Object, sp.GetRequiredService<IEventBus>(),
                    NullLogger<HybridAsyncTaskService>.Instance, sp.GetRequiredService<IMediaTaskTerminalWriter>()));
                services.AddSingleton<ICancellableTaskRegistry, CancellableTaskRegistry>();
                services.AddScoped<AsyncTaskCancellation>();
                services.AddScoped<IMediaTaskReconciliationStore, MediaTaskReconciliationStore>();
                services.AddScoped<IWebhookRecovery, WebhookDeliveryStore>();
                if (webhooks)
                {
                    services.AddMemoryCache();
                    services.AddWebhookHttpServices(config);
                    services.AddScoped<IWebhookDeliveryStore, WebhookDeliveryStore>();
                    services.AddSingleton(WebhookNotifications.Object);
                    if (ReceiverAdmission != null) services.AddSingleton(ReceiverAdmission);
                    services.AddScoped<IEventHandler<WebhookDeliveryRequested>, WebhookDeliveryConsumer>();
                }
                if (worker)
                {
                    AddOrchestratorDependencies(services);
                    services.AddScoped<ImageGenerationOrchestrator>();
                    services.AddScoped<IEventHandler<ImageGenerationRequested>>(sp => new ObservedImages(sp.GetRequiredService<ImageGenerationOrchestrator>(), this));
                    services.AddScoped<IEventHandler<ImageGenerationCancelled>, ImageGenerationOrchestrator>();
                    services.AddScoped<IEventHandler<VideoGenerationRequested>, VideoGenerationOrchestrator>();
                    services.AddScoped<IEventHandler<VideoGenerationCancelled>, VideoGenerationOrchestrator>();
                    services.AddScoped<IEventHandler<SpendUpdateRequested>>(_ => new DebitHandler(this));
                }
                if (reconciliation)
                {
                    services.AddSingleton(RecoveryStorage.Object);
                    services.AddHttpClient();
                    var clientFactory = services.Last(x => x.ServiceType == typeof(IHttpClientFactory));
                    services.AddSingleton<IHttpClientFactory>(sp => new RecoveryClientFactory(
                        (IHttpClientFactory)clientFactory.ImplementationFactory!(sp), RecoveryClients.Object));
                    services.TryAddSingleton(_ => NpgsqlDataSource.Create(ConnectionString));
                    services.AddScoped<IEventHandler<IndeterminateMediaTaskRecoveryRequested>,
                        ConduitLLM.Gateway.EventHandlers.IndeterminateMediaTaskRecoveryRequestedHandler>();
                    services.AddScoped<IEventHandler<AsyncTaskUpdated>>(_ => new RecoveryObserver(this));
                    services.AddScoped<ConduitLLM.Persistence.Interfaces.IMediaRuntimeStore,
                        ConduitLLM.Persistence.Npgsql.NpgsqlMediaRuntimeStore>();
                    services.AddScoped<IMediaLifecycleService, MediaLifecycleService>();
                    services.AddScoped<IEventHandler<MediaGenerationCompleted>, ConduitLLM.Gateway.EventHandlers.MediaLifecycleHandler>();
                }
            })
            .AddConduitWolverine(config, ConnectionString, "media-dispatch-test", options =>
            {
                options.ApplicationAssembly = typeof(ConduitLLM.Gateway.Endpoints.ImagesEndpoints).Assembly;
                options.UseSystemTextJsonForSerialization(json =>
                    json.TypeInfoResolverChain.Insert(0, CoreMessagingJsonContext.Default));
                // Accelerate only the disposable fixture's dead-node/outbox scan;
                // production defaults can legitimately exceed a 45s test window.
                options.Durability.FirstHealthCheckExecution = TimeSpan.FromMilliseconds(100);
                options.Durability.HealthCheckPollingTime = TimeSpan.FromSeconds(1);
                options.Durability.StaleNodeTimeout = TimeSpan.FromSeconds(5);
                options.Durability.FirstNodeReassignmentExecution = TimeSpan.FromMilliseconds(100);
                options.Durability.NodeReassignmentPollingTime = TimeSpan.FromSeconds(1);
                options.Durability.OutboxStaleTime = TimeSpan.FromSeconds(1);
                options.ApplyConduitPublishRouting();
                if (webhooks)
                {
                    options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(100);
                    options.AddEventBridge<WebhookDeliveryRequested>();
                    options.ListenWithPolicy(ConduitEndpointPolicies.WebhookDelivery, [typeof(WebhookDeliveryRequested)]);
                }
                if (worker)
                {
                    options.AddEventBridge<ImageGenerationRequested>();
                    options.AddEventBridge<ImageGenerationCancelled>();
                    options.AddEventBridge<VideoGenerationRequested>();
                    options.AddEventBridge<VideoGenerationCancelled>();
                    options.AddEventBridge<SpendUpdateRequested>();
                    options.ListenToPostgresqlQueue("image-generation-events").PollingInterval(TimeSpan.FromMilliseconds(50));
                    options.ListenToPostgresqlQueue("video-generation-events").PollingInterval(TimeSpan.FromMilliseconds(50));
                    options.ListenToPostgresqlQueue("spend-update-events").PollingInterval(TimeSpan.FromMilliseconds(50));
                }
                if (reconciliation)
                {
                    options.AddEventBridge<IndeterminateMediaTaskRecoveryRequested>();
                    options.AddEventBridge<AsyncTaskUpdated>();
                    options.AddEventBridge<MediaGenerationCompleted>();
                    options.ListenToPostgresqlQueue("gateway-events").PollingInterval(TimeSpan.FromMilliseconds(50));
                }
            }).Build();
    }

    private void AddOrchestratorDependencies(IServiceCollection services)
    {
        var factory = new Mock<ILLMClientFactory>();
        factory.Setup(f => f.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Provider.Object);
        var mapping = new Mock<IModelProviderMappingReader>();
        mapping.Setup(m => m.GetMappingByModelAliasAsync(It.IsAny<string>())).ReturnsAsync(new ModelProviderMapping
        {
            Id = 1, ProviderId = 1, ModelAlias = "test-model", ProviderModelId = "provider-model", IsEnabled = true,
            Provider = new Provider { Id = 1, ProviderName = "Test", ProviderType = ProviderType.OpenAI, IsEnabled = true }
        });
        var key = new Mock<ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService>();
        key.Setup(k => k.GetVirtualKeyInfoForValidationAsync(1, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                if (BeforeKeyValidation != null) await BeforeKeyValidation();
                return new VirtualKey
                {
                    Id = 1, VirtualKeyGroupId = 1, IsEnabled = true,
                    VirtualKeyGroup = new VirtualKeyGroup { Id = 1, Balance = 100m }
                };
            });
        var cost = new Mock<ICostCalculationService>();
        cost.Setup(c => c.CalculateCostAsync(It.IsAny<string>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>())).ReturnsAsync(0.01m);
        services.AddSingleton(factory.Object);
        services.AddSingleton(mapping.Object);
        services.AddSingleton(key.Object);
        services.AddSingleton(cost.Object);
        if (Reservations != null) services.AddSingleton(Reservations);
        services.AddSingleton(Mock.Of<IMediaStorageService>());
        services.TryAddSingleton(Mock.Of<IWebhookNotificationService>());
        services.TryAddSingleton(Mock.Of<IHttpClientFactory>());
        services.AddSingleton(Mock.Of<IProviderErrorTrackingService>());
        services.AddSingleton(new MinimalParameterValidator(NullLogger<MinimalParameterValidator>.Instance));
        services.AddSingleton<MediaGenerationMetrics>();
        services.AddSingleton(Options.Create(new VideoGenerationRetryConfiguration()));
    }

    public async Task ResetAsync()
    {
        Provider.Reset(); Cache.Reset(); RecoveryStorage.Reset(); RecoveryClients.Reset(); RecoveryNotifications = 0;
        HandledImages = 0; BeforeKeyValidation = null; Reservations = null;
        ReceiverAdmission = null; WebhookNotifications.Reset();
        Provider.As<IVideoGenerationClient>().Setup(p => p.CreateVideoAsync(It.IsAny<VideoGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VideoGenerationResponse { Created = 1, Data = [] });
        Provider.Setup(p => p.CreateImageAsync(It.IsAny<ImageGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImageGenerationResponse { Created = 1, Data = [] });
        await SqlAsync("""
            TRUNCATE TABLE "AsyncTasks", "FundingReceipts", "GroupPostings", "VirtualKeyGroupTransactions",
                "WebhookDeliveries", "WebhookReplayAudits", "MediaRecords";
            UPDATE "VirtualKeyGroups" SET "Balance" = 100;
            """);
        // Every host/subprocess from the preceding case has stopped. Isolate the
        // disposable test database's transport queues from historical deliveries.
        await SqlAsync("""
            TRUNCATE TABLE wolverine_media_test.wolverine_incoming_envelopes, wolverine_media_test.wolverine_outgoing_envelopes;
            DO $$ DECLARE row record; BEGIN
            FOR row IN SELECT tablename FROM pg_tables WHERE schemaname = 'wolverine_queues' LOOP
              EXECUTE format('TRUNCATE TABLE wolverine_queues.%I CASCADE', row.tablename);
            END LOOP; END $$;
            """);
    }

    private sealed class RecoveryObserver(MediaDispatchFixture fixture) : IEventHandler<AsyncTaskUpdated>
    {
        public Task HandleAsync(AsyncTaskUpdated message, IEventContext context)
        {
            if (message.IsCompleted) Interlocked.Increment(ref fixture.RecoveryNotifications);
            return Task.CompletedTask;
        }
    }

    private sealed class RecoveryClientFactory(IHttpClientFactory original, IHttpClientFactory recovery) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => name == ConduitLLM.Core.Utilities.MediaRecoveryDestination.ClientName
            ? recovery.CreateClient(name) : original.CreateClient(name);
    }

    public async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<(Process Process, string Id)> StartPublisherAsync(string type)
    {
        var process = StartProbe(type);
        try
        {
            var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
            if (line?.StartsWith("ACCEPTED:", StringComparison.Ordinal) != true)
                throw new InvalidOperationException($"Publisher returned unexpected output: {line}");
            return (process, line[9..]);
        }
        catch (Exception failure)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            var error = await process.StandardError.ReadToEndAsync();
            process.Dispose();
            throw new InvalidOperationException($"Publisher failed: {error}", failure);
        }
    }

    public Process StartProbe(params string[] args)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Conduit.slnx"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Could not locate the media dispatch probe repository.");
        var configuration = AppContext.BaseDirectory.Contains("Release", StringComparison.Ordinal) ? "Release" : "Debug";
        var framework = new FrameworkName(typeof(MediaDispatchFixture).Assembly
            .GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName);
        var targetFramework = $"net{framework.Version.Major}.{framework.Version.Minor}";
        var dll = Path.Combine(root.FullName, "tools", "ConduitLLM.MediaDispatchProbe", "bin", configuration, targetFramework, "ConduitLLM.MediaDispatchProbe.dll");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(dll);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["CONDUIT_MEDIA_TEST_POSTGRES"] = $"{ConnectionString};Application Name=media-dispatch-probe";
        return Process.Start(start)!;
    }

    public static async Task EventuallyAsync(Func<Task<bool>> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (!await predicate()) await Task.Delay(100, timeout.Token);
    }

    private sealed class Factory(MediaDispatchFixture fixture) : IDbContextFactory<ConduitDbContext>
    {
        public ConduitDbContext CreateDbContext() => fixture.Db();
    }
    private sealed class ObservedImages(ImageGenerationOrchestrator inner, MediaDispatchFixture fixture) : IEventHandler<ImageGenerationRequested>
    {
        public async Task HandleAsync(ImageGenerationRequested request, IEventContext context)
        {
            await inner.HandleAsync(request, context);
            Interlocked.Increment(ref fixture.HandledImages);
        }
    }
    private sealed class DebitHandler(MediaDispatchFixture fixture) : IEventHandler<SpendUpdateRequested>
    {
        public async Task HandleAsync(SpendUpdateRequested request, IEventContext context)
        {
            var repository = new VirtualKeyGroupRepository(new Factory(fixture), NullLogger<VirtualKeyGroupRepository>.Instance);
            await repository.AdjustBalanceIdempotentAsync(1, -request.Amount, $"spend:{request.RequestId}",
                "Media dispatch integration test", "test", ReferenceType.VirtualKey, "1");
        }
    }
}
