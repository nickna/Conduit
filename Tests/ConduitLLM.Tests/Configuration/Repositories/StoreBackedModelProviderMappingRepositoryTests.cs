using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Moq;

namespace ConduitLLM.Tests.Configuration.Repositories;

public sealed class StoreBackedModelProviderMappingRepositoryTests
{
    private readonly Mock<IModelProviderMappingRuntimeStore> _store = new();
    private readonly StoreBackedModelProviderMappingRepository _repository;

    public StoreBackedModelProviderMappingRepositoryTests()
    {
        _repository = new StoreBackedModelProviderMappingRepository(_store.Object);
    }

    [Fact]
    public async Task AliasLookupRehydratesTheCompleteLegacyRoutingGraph()
    {
        var record = NewRecord();
        _store.Setup(store => store.GetByAliasAsync("route-model", It.IsAny<CancellationToken>()))
            .ReturnsAsync([record]);

        var mapping = Assert.Single(await _repository.GetAllByModelNameAsync("route-model"));

        Assert.Equal(record.Id, mapping.Id);
        Assert.Equal(record.ProviderOptions, mapping.ProviderOptions);
        Assert.Equal(ProviderType.OpenRouter, mapping.Provider.ProviderType);
        Assert.Equal("west", mapping.Provider.Settings!["region"]);
        Assert.Equal(ModelCapabilitySource.ProviderApi,
            mapping.ModelProviderTypeAssociation.CapabilitySource);
        Assert.Equal(TokenizerType.O200KBase,
            mapping.ModelProviderTypeAssociation.Model.TokenizerType);
        Assert.Equal("runtime series",
            mapping.ModelProviderTypeAssociation.Model.Series.Name);
        Assert.Equal(2.5m,
            mapping.ModelProviderTypeAssociation.ModelCost!.InputCostPerMillionTokens);
    }

    [Fact]
    public async Task EnabledAliasSkipsDisabledRoutesWhileCandidateLookupKeepsThem()
    {
        const string alias = "route-model";
        var candidates = new List<ModelProviderMappingRuntimeRecord>
        {
            NewRecord(1, mappingEnabled: false),
            NewRecord(2, providerEnabled: false),
            NewRecord(3, associationEnabled: false),
            NewRecord(4)
        };
        using var cancellation = new CancellationTokenSource();
        _store.Setup(store => store.GetByAliasAsync(alias, cancellation.Token)).ReturnsAsync(candidates);

        var selected = await _repository.GetEnabledByAliasAsync(alias, cancellation.Token);
        Assert.Equal(4, selected!.Id);
        Assert.Equal(new[] { 1, 2, 3, 4 },
            (await _repository.GetAllByModelNameAsync(alias, cancellation.Token)).Select(m => m.Id));

        candidates.RemoveAt(3);
        Assert.Null(await _repository.GetEnabledByAliasAsync(alias, cancellation.Token));
        Assert.Equal(3, (await _repository.GetAllByModelNameAsync(alias, cancellation.Token)).Count);
    }

    [Fact]
    public async Task PagesAndCanonicalLookupDelegateToFixedShapeStore()
    {
        var record = NewRecord();
        _store.Setup(store => store.GetByProviderPaginatedAsync(
                7, 2, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ModelProviderMappingRuntimePage([record], 11));
        _store.Setup(store => store.GetCanonicalModelIdForAssociationAsync(
                record.Association.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(record.Association.ModelId);

        var page = await _repository.GetByProviderPaginatedAsync(7, 2, 10);

        Assert.Equal(11, page.TotalCount);
        Assert.Equal(record.Id, Assert.Single(page.Items).Id);
        Assert.Equal(record.Association.ModelId,
            await _repository.GetCanonicalModelIdForAssociationAsync(record.Association.Id));
    }

    [Fact]
    public void ManagementWritesRemainOutsideNativeGateway()
    {
        Assert.IsAssignableFrom<IModelProviderMappingReadRepository>(_repository);
        Assert.False(typeof(IModelProviderMappingRepository).IsAssignableFrom(_repository.GetType()));
        Assert.False(typeof(IRepositoryBase<ModelProviderMapping, int>).IsAssignableFrom(_repository.GetType()));
    }

    private static ModelProviderMappingRuntimeRecord NewRecord(int id = 1, bool mappingEnabled = true,
        bool providerEnabled = true, bool associationEnabled = true)
    {
        var now = DateTime.UtcNow;
        return new ModelProviderMappingRuntimeRecord
        {
            Id = id,
            ModelAlias = "route-model",
            ProviderModelId = "provider/model",
            ProviderId = 7,
            IsEnabled = mappingEnabled,
            RoutingPriority = 10,
            RoutingWeight = 1.25m,
            ProviderOptions = "{\"route\":\"fallback\"}",
            CreatedAt = now,
            UpdatedAt = now,
            Provider = new Provider
            {
                Id = 7,
                ProviderType = ProviderType.OpenRouter,
                ProviderName = "runtime provider",
                Settings = new Dictionary<string, string> { ["region"] = "west" },
                IsEnabled = providerEnabled,
                TrustProviderReportedCosts = true,
                ProviderCostMarkupMultiplier = 1.125m,
                CreatedAt = now,
                UpdatedAt = now
            },
            Association = new ModelProviderTypeAssociationRuntimeRecord
            {
                Id = 8,
                ModelId = 9,
                IsEnabled = associationEnabled,
                Identifier = "provider/model",
                ProviderType = (int)ProviderType.OpenRouter,
                CapabilitySource = (int)ModelCapabilitySource.ProviderApi,
                ModelCostId = 10,
                IsPrimary = true,
                Model = new ModelRuntimeRecord
                {
                    Id = 9,
                    Name = "runtime model",
                    ModelSeriesId = 11,
                    SupportsChat = true,
                    SupportsStreaming = true,
                    SupportsFunctionCalling = true,
                    CapabilitySource = (int)ModelCapabilitySource.ProviderApi,
                    TokenizerType = (int)TokenizerType.O200KBase,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Series = new ModelSeriesRuntimeRecord
                    {
                        Id = 11,
                        AuthorId = 12,
                        Name = "runtime series",
                        TokenizerType = (int)TokenizerType.O200KBase,
                        Parameters = "{}"
                    }
                },
                ModelCost = new ModelCostRuntimeRecord
                {
                    Id = 10,
                    CostName = "runtime cost",
                    PricingModel = (int)PricingModel.Standard,
                    InputCostPerMillionTokens = 2.5m,
                    OutputCostPerMillionTokens = 10m,
                    CreatedAt = now,
                    UpdatedAt = now,
                    ModelType = "chat",
                    IsActive = true,
                    EffectiveDate = now
                }
            }
        };
    }
}
