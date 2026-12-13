using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers;

using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Providers;

public sealed class ChatRouteSelectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"costWeight":"cheap"}""")]
    [InlineData("""{"costWeight":0.9,"cacheAffinityEnabled":1}""")]
    [InlineData("""{"costWeight":0.9,"affinityTtlSeconds":2147483648}""")]
    [InlineData("""{"speedWeight":1e100}""")]
    [InlineData("""{"qualityWeight":-0.01}""")]
    [InlineData("""{"costWeight":1.01}""")]
    [InlineData("""{"costWeight":0,"speedWeight":0,"qualityWeight":0}""")]
    [InlineData("""{"cacheAffinityEnabled":false,"affinityTtlSeconds":0}""")]
    [InlineData("""{"affinityTtlSeconds":86401}""")]
    [InlineData("""{"affinityTtlSeconds":60,"maxAffinityScorePenalty":1.01}""")]
    public async Task MissingOrInvalidDefaultsUseTheEntireBuiltInPolicy(string? json)
    {
        var policy = await SelectPolicyAsync(json);

        var expected = new ModelRoutePolicy();
        Assert.Equal(expected.CostWeight, policy.CostWeight);
        Assert.Equal(expected.SpeedWeight, policy.SpeedWeight);
        Assert.Equal(expected.QualityWeight, policy.QualityWeight);
        Assert.Equal(expected.CacheAffinityEnabled, policy.CacheAffinityEnabled);
        Assert.Equal(expected.AffinityTtlSeconds, policy.AffinityTtlSeconds);
        Assert.Equal(expected.MaxAffinityScorePenalty, policy.MaxAffinityScorePenalty);
    }

    [Fact]
    public async Task PartialDefaultsOverrideOnlySpecifiedScoringAndAffinitySettings()
    {
        var policy = await SelectPolicyAsync("""
            {"speedWeight":0.6,"qualityWeight":0,"cacheAffinityEnabled":false,
             "affinityTtlSeconds":86400,"maxAffinityScorePenalty":0.25}
            """);

        Assert.Equal(0.40m, policy.CostWeight);
        Assert.Equal(0.60m, policy.SpeedWeight);
        Assert.Equal(0m, policy.QualityWeight);
        Assert.False(policy.CacheAffinityEnabled);
        Assert.Equal(86400, policy.AffinityTtlSeconds);
        Assert.Equal(0.25m, policy.MaxAffinityScorePenalty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task OnlyEnabledAliasPoliciesOverrideTheLatestSnapshot(bool? enabled)
    {
        const string alias = "alias";
        var current = new RoutingDefaultsDto();
        var settings = new Mock<IGlobalSettingsCacheService>();
        settings.Setup(x => x.GetRoutingDefaults()).Returns(() => current);
        var reader = new Mock<IModelRoutePolicyReader>();
        reader.Setup(x => x.GetByAliasAsync(alias, default))
            .Callback(() => current = new RoutingDefaultsDto { ChatRoutingEnabled = false, SpeedWeight = 0.2m })
            .ReturnsAsync(enabled is null ? null : new ModelRoutePolicy { IsEnabled = enabled.Value, SpeedWeight = 0.8m });
        var selection = new ChatRouteSelection(Mock.Of<IModelProviderMappingService>(),
            () => settings.Object, reader.Object, null, NullLogger.Instance);

        var (routing, policy, _) = await selection.RankAsync(alias, [], default);

        Assert.False(routing);
        Assert.Equal(enabled == true ? 0.8m : 0.2m, policy.SpeedWeight);
        settings.Verify(x => x.GetRoutingDefaults(), Times.Once);
    }

    private static async Task<ModelRoutePolicy> SelectPolicyAsync(string? defaults)
    {
        const string alias = "chat-model";
        var settings = new Mock<IGlobalSettingsCacheService>();
        settings.Setup(x => x.GetRoutingDefaults()).Returns(RoutingDefaultsDto.Read(defaults, null, out _));
        var selection = new ChatRouteSelection(Mock.Of<IModelProviderMappingService>(),
            () => settings.Object, null, null, NullLogger.Instance);
        var mapping = new ModelProviderMapping
        {
            Id = 701, ModelAlias = alias, Provider = new Provider { IsEnabled = true },
            ModelProviderTypeAssociation = new ModelProviderTypeAssociation { IsEnabled = true }
        };

        var (enabled, policy, routes) = await selection.RankAsync(alias, [mapping], default);

        Assert.True(enabled);
        Assert.Equal(alias, policy.ModelAlias);
        Assert.Same(mapping, Assert.Single(routes).Mapping);
        return policy;
    }
}
