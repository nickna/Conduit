using System.Text.Json;

using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.RateLimiting;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using StackExchange.Redis;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class ModelProviderMappingRuntimePersistenceParityTests
{
    [Fact]
    public async Task ReserveAsync_AdminRulesUseRoutingAliases_ExactAndPrefixRpmShareCaseVariants()
    {
        var schema = $"mapping_limits_{Guid.NewGuid():N}";
        var hash = Guid.NewGuid().ToString("N");
        await using var redis = await ConnectionMultiplexer.ConnectAsync(_fixture.RedisConnectionString);
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var factory = new TestDbContextFactory(source);
            await using var db = factory.CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            primary.ModelAlias = "Straße";
            var key = new VirtualKey
            {
                KeyName = "limits", KeyHash = hash, VirtualKeyGroup = new VirtualKeyGroup { GroupName = "limits" }
            };
            db.VirtualKeys.Add(key);
            await db.SaveChangesAsync();

            var mappings = new ModelProviderMappingRepository(factory, NullLogger<ModelProviderMappingRepository>.Instance);
            Assert.Equal(primary.Id, Assert.Single(await mappings.GetAllByModelNameAsync("STRASSE")).Id);
            Assert.Equal(ids.SecondaryMappingId, Assert.Single(await mappings.GetAllByModelNameAsync("ROUTE-MODEL")).Id);
            var keys = new VirtualKeyRepository(factory, NullLogger<VirtualKeyRepository>.Instance);
            var admin = new AdminVirtualKeyService(keys, Mock.Of<IVirtualKeySpendHistoryRepository>(),
                Mock.Of<IVirtualKeyGroupRepository>(), NullLogger<AdminVirtualKeyService>.Instance,
                Mock.Of<IModelCapabilityService>(), factory);
            await Assert.ThrowsAsync<ArgumentException>(() => admin.UpdateVirtualKeyAsync(key.Id, new()
            {
                ModelRateLimits = new() { ["Straße"] = new() { Rpm = 1 }, ["STRASSE"] = new() { Rpm = 2 } }
            }));
            Assert.True(await admin.UpdateVirtualKeyAsync(key.Id, new()
            {
                ModelRateLimits = new()
                {
                    ["STRASSE"] = new() { Rpm = 2 },
                    ["STRASS*"] = new() { Rpm = 10 },
                    ["Route-*"] = new() { Rpm = 2 }
                }
            }));

            using var document = JsonDocument.Parse("""{"modelRateLimits":{"Straße":{"rpm":1}}}""");
            var patch = MergePatch<UpdateVirtualKeyRequestDto>.Parse(document.RootElement, AdminJsonOptions.Create());
            var updated = await admin.PatchVirtualKeyAsync(key.Id, patch,
                new ResourcePrecondition(["*"]), CancellationToken.None);
            Assert.NotNull(updated);
            Assert.Equal(1, updated.Current.ModelRateLimits!["STRASSE"].Rpm);

            var limits = HttpRateLimitContext.From(Assert.IsType<VirtualKey>(await keys.GetByIdAsync(key.Id)));
            var limiter = new SlidingWindowRateLimiter(redis, NullLogger.Instance);
            var service = new TokenRateLimitService(limiter, new RateLimitOptions(),
                NullLogger<TokenRateLimitService>.Instance, new ModelAliasKeyReader(source));
            async Task<TokenRateLimitDecision> ReserveAsync(string alias)
            {
                var http = new DefaultHttpContext();
                http.Features.Set(limits);
                return Assert.IsType<TokenRateLimitDecision>(await service.ReserveAsync(http, alias,
                    () => throw new InvalidOperationException("RPM alone should not require token estimation.")));
            }

            var exact = await ReserveAsync("Straße");
            Assert.True(exact.IsAllowed);
            Assert.Equal(1, exact.Limit);
            Assert.False((await ReserveAsync("sTrAsSe")).IsAllowed);

            // An admission by the old Gateway under the lowercase alias must still count.
            var prior = await limiter.CheckAsync($"rate:vk:{hash}:model:route-model:rpm",
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 60_000, 2);
            Assert.True(prior.IsAllowed);
            Assert.True((await ReserveAsync("Route-Model")).IsAllowed);
            Assert.False((await ReserveAsync("ROUTE-model")).IsAllowed);
        }
        finally
        {
            await DropSchemaAsync(schema);
            await DeleteWindowsAsync(redis, RedisKeys.RateLimit.VirtualKeyModelRpm(hash, "STRASSE"),
                RedisKeys.RateLimit.VirtualKeyModelRpm(hash, "ROUTE-MODEL"));
        }
    }

    [Fact]
    public async Task ReserveAsync_UnicodePrefix_ReconcilesTpmPerAliasAndPreservesKeyAndGroupTotals()
    {
        await using var source = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(_fixture.RedisConnectionString);
        var limiter = new SlidingWindowRateLimiter(redis, NullLogger.Instance);
        var service = new TokenRateLimitService(limiter, new RateLimitOptions(),
            NullLogger<TokenRateLimitService>.Instance, new ModelAliasKeyReader(source));
        var hash = Guid.NewGuid().ToString("N");
        var groupId = Random.Shared.Next(int.MinValue, -1);
        var limits = new HttpRateLimitContext(hash)
        {
            Tpm = 100, GroupId = groupId, GroupTpm = 200, ModelRateLimits = """{"Straß*":{"tpm":10}}"""
        };
        async Task<TokenRateLimitDecision> ReserveAsync(DefaultHttpContext http, string alias, long estimate)
        {
            http.Features.Set(limits);
            return Assert.IsType<TokenRateLimitDecision>(
                await service.ReserveAsync(http, alias, () => Task.FromResult(estimate)));
        }

        try
        {
            var first = new DefaultHttpContext();
            Assert.True((await ReserveAsync(first, "Straße-A", 9)).IsAllowed);
            await service.ReconcileAsync(first, 3);
            var fill = await ReserveAsync(new(), "STRASSE-A", 7);
            Assert.True(fill.IsAllowed);
            Assert.Equal(0, fill.Remaining);
            var denied = await ReserveAsync(new(), "strasse-a", 1);
            Assert.False(denied.IsAllowed);
            Assert.Equal("model:strasse-a:tpm", denied.Scope);
            Assert.True((await ReserveAsync(new(), "STRASSE-B", 2)).IsAllowed);

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var window in new[] { RedisKeys.RateLimit.VirtualKeyTpm(hash), RedisKeys.RateLimit.GroupTpm(groupId) })
            {
                Assert.Equal(new RateLimitWindowUsage(3, 12), await limiter.ReadWindowAsync(window, now, 60_000));
            }
        }
        finally
        {
            await DeleteWindowsAsync(redis,
                RedisKeys.RateLimit.VirtualKeyTpm(hash), RedisKeys.RateLimit.GroupTpm(groupId),
                RedisKeys.RateLimit.VirtualKeyModelTpm(hash, "STRASSE-A"),
                RedisKeys.RateLimit.VirtualKeyModelTpm(hash, "STRASSE-B"));
        }
    }

    private static Task DeleteWindowsAsync(IConnectionMultiplexer redis, params string[] windows) =>
        redis.GetDatabase().KeyDeleteAsync(windows
            .SelectMany(key => new RedisKey[] { key, RedisKeys.RateLimit.WindowSum(key) }).ToArray());
}
