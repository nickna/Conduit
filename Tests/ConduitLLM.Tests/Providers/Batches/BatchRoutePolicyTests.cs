using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers;
using ConduitLLM.Providers.Batches;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Providers.Batches;

public sealed class BatchRoutePolicyTests
{
    private const string Alias = "shared";
    private readonly Mock<IModelProviderMappingService> _mappings = new(MockBehavior.Strict);
    private readonly Mock<IGlobalSettingsCacheService> _settings = new();

    private BatchRoutePolicy Policy(IModelProviderMappingRuntimeStore? runtime = null) =>
        new(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance, _settings.Object,
            Mock.Of<IModelRoutePolicyReader>(MockBehavior.Strict), runtime);

    [Fact]
    public async Task ReturnsOnlyAdministrativelyConfiguredRoutesAndOrdersEnabledKeys()
    {
        var disabled = Mapping(2);
        disabled.IsEnabled = false;
        var providerOff = Mapping(3);
        providerOff.Provider.IsEnabled = false;
        var associationOff = Mapping(4);
        associationOff.ModelProviderTypeAssociation.IsEnabled = false;
        var enabled = Mapping(5);
        _mappings.Setup(x => x.GetMappingsByModelAliasAsync(Alias)).ReturnsAsync([disabled, providerOff, associationOff, enabled]);

        Assert.Same(enabled, Assert.Single(await Policy().GetMappingsAsync(Alias)));
        var keys = BatchRoutePolicy.EnabledCredentials([
            new() { Id = 4, IsEnabled = true, IsPrimary = true },
            new() { Id = 1, IsEnabled = false, IsPrimary = true },
            new() { Id = 3, IsEnabled = true },
            new() { Id = 2, IsEnabled = true }
        ]);
        Assert.Equal(new[] { 4, 2, 3 }, keys.Select(key => key.Id));
    }

    [Fact]
    public async Task BatchEstimatesReverseStandardRankingWithoutChangingChatOrAdmittingUnpricedRoutes()
    {
        var cheapChat = Mapping(11, 1);
        var cheapBatch = Mapping(12, 4);
        var unpriced = Mapping(13, 0);
        var policy = new BatchRoutePolicy(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance);
        var ordered = await policy.OrderAsync(Alias, [cheapChat, cheapBatch, unpriced],
            new Dictionary<int, decimal> { [11] = 0.8m, [12] = 0.5m });

        Assert.Equal(new[] { cheapBatch, cheapChat }, ordered);
        Assert.Same(cheapChat, BalancedRouteScorer.Score([cheapBatch, cheapChat], new ModelRoutePolicy())[0].Mapping);
    }

    [Theory]
    [InlineData(true, 21)]
    [InlineData(false, 22)]
    [InlineData(null, 22)]
    public async Task EnabledRuntimePolicyOverridesGlobalWeightsAndDisabledPolicyUsesDefaults(bool? enabled, int expected)
    {
        using var cancellation = new CancellationTokenSource();
        var runtime = new Mock<IModelProviderMappingRuntimeStore>(MockBehavior.Strict);
        runtime.Setup(x => x.GetRoutePolicyAsync(Alias, cancellation.Token))
            .ReturnsAsync(enabled.HasValue
                ? new ModelRoutePolicyRuntimeRecord
                {
                    ModelAlias = Alias, IsEnabled = enabled.Value, SpeedWeight = 1, AffinityTtlSeconds = 600
                }
                : null);
        _settings.Setup(x => x.GetRoutingDefaults())
            .Returns(new RoutingDefaultsDto { CostWeight = 1, SpeedWeight = 0, QualityWeight = 0 });
        var ordered = await RankFastAndCheapAsync(Policy(runtime.Object), cancellation.Token);

        Assert.Equal(expected, ordered[0].Id);
        _settings.Verify(x => x.GetRoutingDefaults(), Times.Once());
    }

    [Theory]
    [InlineData("true", """{"chatRoutingEnabled":false,"speedWeight":1,"costWeight":0,"qualityWeight":0}""", 21, 2)]
    [InlineData("false", """{"chatRoutingEnabled":true,"costWeight":1,"speedWeight":0,"qualityWeight":0}""", 21, 1)]
    [InlineData(null, """{"chatRoutingEnabled":false}""", 22, 2)]
    [InlineData(null, """{"speedWeight":1,"costWeight":0,"qualityWeight":0,"affinityTtlSeconds":"bad"}""", 22, 2)]
    public async Task BatchRankingUsesTheEmergencySwitchAndFallsBackOnMalformedDefaults(
        string? switchValue, string defaults, int expectedFirst, int expectedCount)
    {
        _settings.Setup(x => x.GetRoutingDefaults()).Returns(RoutingDefaultsDto.Read(defaults, switchValue, out _));
        var policy = new BatchRoutePolicy(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance, _settings.Object);
        var ordered = await RankFastAndCheapAsync(policy);

        Assert.Equal(expectedCount, ordered.Count);
        Assert.Equal(expectedFirst, ordered[0].Id);
    }

    [Fact]
    public async Task DisabledSwitchUsesOnlyLowestEligibleIdAndCannotBypassItsOpenCircuit()
    {
        _settings.Setup(x => x.GetRoutingDefaults()).Returns(new RoutingDefaultsDto { ChatRoutingEnabled = false });
        var policy = new BatchRoutePolicy(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance, _settings.Object);
        var first = Mapping(Random.Shared.Next(40_000_000, 50_000_000));
        var preferred = Mapping(first.Id + 1);
        preferred.RoutingPriority = -1;
        var costs = new Dictionary<int, decimal> { [first.Id] = 10, [preferred.Id] = 1 };
        Assert.Same(first, Assert.Single(await policy.OrderAsync(Alias, [preferred, first], costs)));
        try
        {
            for (int i = 0; i < 5; i++) RouteCircuitRegistry.Failure(first.Id);
            Assert.Empty(await policy.OrderAsync(Alias, [preferred, first], costs));
            _settings.Setup(x => x.GetRoutingDefaults()).Returns(new RoutingDefaultsDto { ChatRoutingEnabled = true });
            Assert.Same(preferred, Assert.Single(await policy.OrderAsync(Alias, [preferred, first], costs)));
        }
        finally { RouteCircuitRegistry.Success(first.Id); }
    }

    [Fact]
    public async Task RankingUsesPriorityForTiesAndDoesNotClaimRecoveryProbes()
    {
        var policy = new BatchRoutePolicy(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance);
        var other = Mapping(Random.Shared.Next(50_000_000, 60_000_000));
        var recovering = Mapping(other.Id + 1);
        recovering.RoutingPriority = other.RoutingPriority - 1;
        var costs = new Dictionary<int, decimal> { [other.Id] = 1, [recovering.Id] = 1 };
        try
        {
            var failedAt = DateTime.UtcNow.AddSeconds(-31);
            for (int i = 0; i < 5; i++) RouteCircuitRegistry.Failure(recovering.Id, failedAt);
            Assert.Same(recovering, (await policy.OrderAsync(Alias, [other, recovering], costs))[0]);
            Assert.True(RouteCircuitRegistry.TryBeginAttempt(recovering.Id, out var probe));
            Assert.NotNull(probe);
            Assert.Same(other, Assert.Single(await policy.OrderAsync(Alias, [other, recovering], costs)));
        }
        finally { RouteCircuitRegistry.Success(recovering.Id); }
    }

    private static Task<IReadOnlyList<ModelProviderMapping>> RankFastAndCheapAsync(
        BatchRoutePolicy policy, CancellationToken cancellationToken = default)
    {
        var fast = Mapping(21);
        fast.ModelProviderTypeAssociation.SpeedScore = 1;
        var cheap = Mapping(22);
        cheap.ModelProviderTypeAssociation.SpeedScore = 0;
        return policy.OrderAsync(Alias, [cheap, fast],
            new Dictionary<int, decimal> { [fast.Id] = 9, [cheap.Id] = 1 }, cancellationToken);
    }

    private static ModelProviderMapping Mapping(int id, decimal price = 1) => new()
    {
        Id = id, ModelAlias = Alias, ProviderModelId = "upstream", ProviderId = id, IsEnabled = true,
        Provider = new Provider { Id = id, IsEnabled = true },
        ModelProviderTypeAssociationId = id,
        ModelProviderTypeAssociation = new ModelProviderTypeAssociation
        {
            Id = id, IsEnabled = true, ModelCost = new ModelCost { InputCostPerMillionTokens = price }
        }
    };
}
