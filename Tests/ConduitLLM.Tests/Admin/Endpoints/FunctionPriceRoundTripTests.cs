using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Models;
using ConduitLLM.Functions.Services;
using ConduitLLM.Functions.Utilities;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Tests.Admin.Endpoints;

[Collection("Function cost cache")]
public sealed class FunctionPriceRoundTripTests : RepositoryTestBase
{
    [Fact]
    public async Task Save_AssignedFlatRate_UpdatesWarmReaderAndPreservesProviderOverride()
    {
        var factory = CreateDbContextFactory();
        var prices = new FunctionCostRepository(factory, NullLogger<FunctionCostRepository>.Instance);
        var configurations = new FunctionConfigurationRepository(factory, NullLogger<FunctionConfigurationRepository>.Instance);
        var mappings = new FunctionCostMappingRepository(factory, NullLogger<FunctionCostMappingRepository>.Instance);
        using var adminMemory = new MemoryCache(new MemoryCacheOptions());
        using var gatewayMemory = new MemoryCache(new MemoryCacheOptions());
        var shared = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var service = new FunctionCostService(prices, mappings, adminMemory, NullLogger<FunctionCostService>.Instance, shared);
#if CONDUIT_NATIVE_AOT
        // The native runtime store requires PostgreSQL. Use a separate repository-backed
        // reader for this SQLite test. FunctionPricingPersistenceParityTests covers both stores.
        var reader = new FunctionCostService(prices, mappings, gatewayMemory, NullLogger<FunctionCostService>.Instance, shared);
#else
        var reader = new StoreBackedFunctionCostService(new EfFunctionPricingRuntimeStore(factory), gatewayMemory,
            NullLogger<StoreBackedFunctionCostService>.Instance, shared);
#endif
        var calculator = new FunctionCostCalculationService(reader, NullLogger<FunctionCostCalculationService>.Instance);
        var configurationId = await configurations.CreateAsync(new FunctionConfiguration
        {
            ConfigurationName = "Search", ProviderType = FunctionProviderType.Exa, Purpose = FunctionPurpose.Search
        });
        var context = new DefaultHttpContext();
        var result = await FunctionCostsEndpoints.Create(new CreateFunctionCostDto
        {
            CostName = "Search price", ProviderType = FunctionProviderType.Exa, Purpose = FunctionPurpose.Search,
            PricingModel = FunctionPricingModel.FlatRate, CostPerExecution = 0.01234567m,
            FunctionConfigurationIds = [configurationId]
        }, service, configurations, context, NullLoggerFactory.Instance);
        var price = Assert.IsType<FunctionCostDto>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal(configurationId, Assert.Single(price.FunctionConfigurationIds));
        Assert.Equal(0.01234567m, await calculator.EstimateCostAsync(configurationId, []));
        Assert.Equal(0.01234567m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage()));
        Assert.Equal(0.09m, await calculator.CalculateCostAsync(configurationId,
            new FunctionExecutionUsage { ProviderReportedCost = 0.09m }));

        Task<IResult> PatchAsync(UpdateFunctionCostDto update) =>
            FunctionCostsEndpoints.Update(price.Id, new JsonMergePatch<UpdateFunctionCostDto>(
                MergePatch<UpdateFunctionCostDto>.FromValue(update)),
                service, prices, configurations, context, NullLoggerFactory.Instance);

        await PatchAsync(new() { CostName = "Renamed" });
        Assert.Equal(0.01234567m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage()));
        await PatchAsync(new() { CostPerExecution = 0m });
        Assert.Equal(0m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage()));
        await PatchAsync(new() { FunctionConfigurationIds = [] });
        Assert.Null(await reader.GetCostForConfigurationAsync(configurationId));
        await PatchAsync(new() { FunctionConfigurationIds = [configurationId], CostPerExecution = 0.08m });
        Assert.Equal(0.08m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage()));
        Assert.Single(await mappings.GetByFunctionConfigurationIdAsync(configurationId));

        var rejected = await PatchAsync(new() { PricingModel = FunctionPricingModel.PerResult });
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(rejected).StatusCode);
        rejected = await PatchAsync(new() { Purpose = FunctionPurpose.Answer, CostPerExecution = 0.21m });
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(rejected).StatusCode);
        Assert.Equal(0.08m, (await service.GetCostByIdAsync(price.Id))?.CostPerExecution);
        Assert.Equal(0.08m, (await prices.GetByIdAsync(price.Id))?.CostPerExecution);

        await PatchAsync(new()
        {
            PricingModel = FunctionPricingModel.Tiered,
            TieredPricing = StructuredJson.ParseObject("""
                {"billingUnit":"result","tiers":[
                    {"minThreshold":1,"maxThreshold":2,"costPerUnit":0.01},
                    {"minThreshold":3,"costPerUnit":0.005}
                ]}
                """)
        });
        Assert.Equal(0.025m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage { ResultCount = 3 }));
        Assert.Null((await prices.GetByIdAsync(price.Id))?.CostPerExecution);

        var invalid = await PatchAsync(new()
        {
            PricingModel = FunctionPricingModel.Hybrid,
            PricingConfiguration = StructuredJson.ParseObject("""{"costPerCredit":1}""")
        });
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(invalid).StatusCode);
        await PatchAsync(new()
        {
            PricingModel = FunctionPricingModel.Hybrid,
            PricingConfiguration = StructuredJson.ParseObject("""
                {"searchCosts":{"neural":{"tier1":{"maxResults":25,"cost":0.01},"tier2":{"cost":0.04}},
                   "keyword":{"cost":0.02}},"contentExtractionCosts":{"text":0.001,"highlights":0,"summary":0}}
                """)
        });
        Assert.Equal(0.041m, await calculator.CalculateCostAsync(configurationId, new FunctionExecutionUsage
        {
            SearchType = "neural", ResultCount = 30, TextPagesExtracted = 1
        }));
        Assert.Null((await prices.GetByIdAsync(price.Id))?.TieredPricing);
    }
}
