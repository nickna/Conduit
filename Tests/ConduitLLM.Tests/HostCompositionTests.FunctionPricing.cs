using ConduitLLM.Core.Caching;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Models;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    [Fact]
    public Task AdminPriceChangesReachWarmGateways() => CheckFunctionPricesAsync(null);

    [SkippableFact]
    public Task RedisAdminPriceChangesReachWarmGateways()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrWhiteSpace(redis), "Set CONDUIT_CACHE_TEST_REDIS for real Redis host composition.");
        return CheckFunctionPricesAsync(redis);
    }

    private static async Task CheckFunctionPricesAsync(string redis)
    {
        using var environment = new CompositionEnvironment(redis ?? "127.0.0.1:6379,abortConnect=false");
        const int configurationId = 27;
        const int costId = 11;
        static FunctionCost Price(decimal amount) => new()
        {
            Id = costId, CostName = "Host pricing", PricingModel = FunctionPricingModel.FlatRate,
            CostPerExecution = amount, IsActive = true, EffectiveDate = DateTime.UtcNow.AddDays(-1)
        };

        var current = Price(0.01m);
        var costs = new Mock<IFunctionCostRepository>(MockBehavior.Strict);
        costs.Setup(repo => repo.GetByIdAsync(costId, It.IsAny<CancellationToken>())).ReturnsAsync(() => current);
        costs.Setup(repo => repo.UpdateAsync(It.IsAny<FunctionCost>(), It.IsAny<CancellationToken>()))
            .Callback<FunctionCost, CancellationToken>((value, _) => current = value).ReturnsAsync(true);
        var mappings = new Mock<IFunctionCostMappingRepository>(MockBehavior.Strict);
        mappings.Setup(repo => repo.GetByFunctionConfigurationIdAsync(configurationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FunctionCostMapping { FunctionConfigurationId = configurationId, FunctionCostId = costId, IsActive = true }]);
        var store = new Mock<IFunctionPricingRuntimeStore>(MockBehavior.Strict);
        store.Setup(s => s.FindEligibleCostAsync(configurationId, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => current);

        // In the server-free test share only the raw application store. Each host
        // keeps its own default distributed cache and its own process-local L1.
        static IDistributedCache MemoryStore() => new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var shared = redis is null ? MemoryStore() : null;
        ServiceProvider Host(bool gateway)
        {
            var services = ConfigureHost(gateway, "Production").Services;
            if (shared is not null)
            {
                services.AddKeyedSingleton(ApplicationCacheOptions.ServiceKey, shared);
                services.AddSingleton(MemoryStore());
            }
            services.AddSingleton(costs.Object);
            services.AddSingleton(mappings.Object);
            services.AddSingleton(store.Object);
            return services.BuildServiceProvider(validateScopes: true);
        }

        await using var admin = Host(false);
        await using var first = Host(true);
        await using var second = Host(true);
        await using var scope = admin.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<IFunctionCostService>();
        var storage = admin.GetRequiredKeyedService<IDistributedCache>(ApplicationCacheOptions.ServiceKey);
        var prefix = admin.GetRequiredService<ApplicationCacheOptions>().Prefix;
        var marker = prefix + "FunctionCost:Generation:v1";
        var payloads = new HashSet<string>();

        async Task AssertPricesAsync(decimal expected)
        {
            var requests = new[] { first, second }.Select(host => host.CreateAsyncScope());
            foreach (var request in requests)
            {
                await using (request)
                {
                    var calculator = request.ServiceProvider.GetRequiredService<IFunctionCostCalculationService>();
                    var estimate = await calculator.EstimateCostAsync(configurationId, new Dictionary<string, object>());
                    var generation = await storage.GetStringAsync(marker);
                    Assert.NotNull(generation);
                    var payload = $"{prefix}FunctionCost:v2:{generation}:Config:{configurationId}";
                    payloads.Add(payload);
                    Assert.NotNull(await storage.GetAsync(payload));
                    Assert.Equal(expected, estimate);
                    Assert.Equal(expected, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage()));
                }
            }
        }

        try
        {
            await AssertPricesAsync(0.01m);
            await writer.UpdateCostAsync(Price(0.02m));
            await AssertPricesAsync(0.02m);
            current = Price(0.03m);
            await AssertPricesAsync(0.02m); // Both readers are still warm.
            await writer.ClearCacheAsync();
            await AssertPricesAsync(0.03m);
            Assert.Equal(3, payloads.Count);
        }
        finally
        {
            // CompositionEnvironment creates a fresh, test-owned prefix.
            foreach (var key in payloads) await storage.RemoveAsync(key);
            await storage.RemoveAsync(marker);
        }
    }
}
