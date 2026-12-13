using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Moq;

namespace ConduitLLM.Tests.Core.Services;

/// <summary>
/// Tests for #1232: the capability service must not fabricate an exact "Cl100KBase" claim
/// for models it knows nothing about. Reporting null lets TokenizerEncodingMap.Resolve
/// apply the single documented default (approximate cl100k_base) with honest fidelity.
/// </summary>
public sealed class DatabaseModelCapabilityServiceTokenizerTests
{
    private readonly Mock<IModelProviderMappingReadRepository> _repository = new();

    [Fact]
    public async Task GetTokenizerTypeAsync_KnownModel_ReturnsEnumName()
    {
        _repository
            .Setup(repository => repository.GetEnabledByAliasAsync("gpt-4o", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ModelProviderMapping
            {
                ModelAlias = "gpt-4o",
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                {
                    Model = new Model { Name = "gpt-4o", TokenizerType = TokenizerType.O200KBase }
                }
            });

        var result = await CreateService().GetTokenizerTypeAsync("gpt-4o");

        Assert.Equal("O200KBase", result);
    }

    [Fact]
    public async Task GetTokenizerTypeAsync_ProviderModelFallbackUsesOnlyEnabledRoutesInPriorityOrder()
    {
        var candidates = new List<ModelProviderMapping>
        {
            Mapping(1, mappingEnabled: false),
            Mapping(2, providerEnabled: false),
            Mapping(3, associationEnabled: false)
        };
        _repository.Setup(repository => repository.GetEnabledByAliasAsync("PROVIDER-ID", default))
            .ReturnsAsync((ModelProviderMapping?)null);
        _repository.Setup(repository => repository.GetPaginatedAsync(1, 100, default))
            .ReturnsAsync(() => (candidates, candidates.Count));

        Assert.Null(await CreateService().GetTokenizerTypeAsync("PROVIDER-ID"));

        candidates.Add(Mapping(5));
        candidates.Add(Mapping(4, tokenizer: TokenizerType.O200KBase));
        Assert.Equal("O200KBase", await CreateService().GetTokenizerTypeAsync("PROVIDER-ID"));

        static ModelProviderMapping Mapping(int priority, bool mappingEnabled = true,
            bool providerEnabled = true, bool associationEnabled = true, TokenizerType tokenizer = TokenizerType.Cl100KBase) =>
            new()
            {
                ModelAlias = $"route-{priority}",
                ProviderModelId = "provider-id",
                IsEnabled = mappingEnabled,
                RoutingPriority = priority,
                Provider = new Provider { IsEnabled = providerEnabled },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                {
                    IsEnabled = associationEnabled,
                    Model = new Model { TokenizerType = tokenizer }
                }
            };
    }

    [Fact]
    public async Task GetTokenizerTypeAsync_UnknownModel_ReturnsNullNotFabricatedDefault()
    {
        _repository
            .Setup(repository => repository.GetEnabledByAliasAsync("unknown", It.IsAny<CancellationToken>()))
            .ReturnsAsync((ModelProviderMapping?)null);
        _repository
            .Setup(repository => repository.GetPaginatedAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<ModelProviderMapping>(), 0));

        var result = await CreateService().GetTokenizerTypeAsync("unknown");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetTokenizerTypeAsync_LookupFails_ReturnsNullNotFabricatedDefault()
    {
        _repository
            .Setup(repository => repository.GetEnabledByAliasAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database unavailable"));

        var result = await CreateService().GetTokenizerTypeAsync("gpt-4o");

        Assert.Null(result);
    }

    private DatabaseModelCapabilityService CreateService() => new(
        Mock.Of<ILogger<DatabaseModelCapabilityService>>(),
        _repository.Object,
        new MemoryCache(Options.Create(new MemoryCacheOptions())));
}
