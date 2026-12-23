using ConduitLLM.Configuration.Options;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.RateLimiting;
using ConduitLLM.Persistence.Interfaces;

using AwesomeAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Gateway.RateLimiting;

/// <summary>
/// Per-model overrides: resolution of the rule that governs an alias, and its enforcement
/// alongside the key's own ceilings.
/// </summary>
[Trait("Category", "Unit")]
[Trait("Component", "ModelRateLimits")]
public class ModelRateLimitTests
{
    private const string KeyHash = "model-key-hash";

    private readonly Mock<ISlidingWindowRateLimiter> _limiter = new();
    private readonly Mock<IModelAliasKeyReader> _aliasKeys = new(MockBehavior.Strict);
    private readonly Mock<Func<Task<long>>> _estimate = new();
    private readonly TokenRateLimitService _service;

    private IReadOnlyList<RateLimitWindow>? _submitted;

    public ModelRateLimitTests()
    {
        _service = new TokenRateLimitService(
            _limiter.Object, new RateLimitOptions(), NullLogger<TokenRateLimitService>.Instance, _aliasKeys.Object);
    }

    // ---- rule resolution ------------------------------------------------

    [Fact]
    public async Task ResolveAsync_ExactAliasWinsOverAPrefixRule()
    {
        var rules = ModelRateLimitPolicy.Parse(
            """{"gpt-5*": {"rpm": 500}, "gpt-5-pro": {"rpm": 5}}""");

        (await ModelRateLimitPolicy.ResolveAsync(rules, "gpt-5-pro", _aliasKeys.Object))!.Rpm.Should().Be(5);
        (await ModelRateLimitPolicy.ResolveAsync(rules, "GPT-5-Pro", _aliasKeys.Object))!.Rpm.Should().Be(5);
        (await ModelRateLimitPolicy.ResolveAsync(rules, "gpt-5-mini", _aliasKeys.Object))!.Rpm.Should().Be(500);
    }

    [Fact]
    public async Task ResolveAsync_LongestPrefixWins_RegardlessOfDocumentOrder()
    {
        // Serialisation order must not decide which ceiling applies.
        var rules = ModelRateLimitPolicy.Parse(
            """{"gpt*": {"rpm": 1000}, "gpt-5-mini*": {"rpm": 10}, "gpt-5*": {"rpm": 100}}""");

        (await ModelRateLimitPolicy.ResolveAsync(rules, "GPT-5-mini-2026", _aliasKeys.Object))!.Rpm.Should().Be(10);
        (await ModelRateLimitPolicy.ResolveAsync(rules, "gpt-5-pro", _aliasKeys.Object))!.Rpm.Should().Be(100);
        (await ModelRateLimitPolicy.ResolveAsync(rules, "gpt-4o", _aliasKeys.Object))!.Rpm.Should().Be(1000);
    }

    [Fact]
    public async Task ResolveAsync_UnknownAlias_YieldsNoOverride()
    {
        // An unmapped model must fall through to the key and group ceilings, not error.
        var rules = ModelRateLimitPolicy.Parse("""{"gpt-5": {"rpm": 5}}""");

        (await ModelRateLimitPolicy.ResolveAsync(rules, "claude-opus-5", _aliasKeys.Object)).Should().BeNull();
        (await ModelRateLimitPolicy.ResolveAsync(rules, null, _aliasKeys.Object)).Should().BeNull();
        (await ModelRateLimitPolicy.ResolveAsync(rules, " gpt-5", _aliasKeys.Object)).Should().BeNull();
    }

    [Theory]
    [InlineData("""{"chat":{"rpm":9,"tpm":20},"CHAT":{"rpm":2,"tpm":50},"c*":{"rpm":1}}""")]
    [InlineData("""{"CHAT":{"rpm":2,"tpm":50},"chat":{"rpm":9,"tpm":20},"c*":{"rpm":1}}""")]
    [InlineData("""{"ch*":{"rpm":2},"CH*":{"tpm":20},"c*":{"rpm":1}}""")]
    [InlineData("""{"c*":{"rpm":1},"CH*":{"tpm":20},"ch*":{"rpm":2}}""")]
    public async Task ResolveAsync_LegacyCollisions_KeepTightestPositiveCeilingInEachDimension(string json)
    {
        var rules = ModelRateLimitPolicy.Parse(json);
        foreach (var alias in new[] { "CHAT", "Chat", "chat" })
        {
            var match = await ModelRateLimitPolicy.ResolveAsync(rules, alias, _aliasKeys.Object);
            Assert.Equal(new ModelRateLimitMatch("CHAT", 2, 20), match);
        }
    }

    [Fact]
    public async Task ResolveAsync_UnicodeExpansion_UsesLongestCanonicalPrefix()
    {
        var rules = ModelRateLimitPolicy.Parse("""{"straß*":{"rpm":2},"stras*":{"rpm":20}}""");
        using var cts = new CancellationTokenSource();
        _aliasKeys.Setup(reader => reader.GetKeysAsync(new[] { "STRASSE", "straß*", "stras*" }, cts.Token))
            .ReturnsAsync(["STRASSE", "STRASS*", "STRAS*"]);

        var match = await ModelRateLimitPolicy.ResolveAsync(rules, "STRASSE", _aliasKeys.Object, cts.Token);

        Assert.Equal(new ModelRateLimitMatch("STRASSE", 2, null), match);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ not json")]
    [InlineData("{}")]
    public void Parse_AbsentOrMalformedDocument_YieldsNoRules(string? json)
    {
        // A bad document must not make every request to the key fail.
        ModelRateLimitPolicy.Parse(json).Should().BeNull();
    }

    [Fact]
    public async Task ResolveAsync_RuleWithNeitherCeiling_IsIgnored()
    {
        var rules = ModelRateLimitPolicy.Parse("""{"gpt-5": {}}""");

        (await ModelRateLimitPolicy.ResolveAsync(rules, "gpt-5", _aliasKeys.Object)).Should().BeNull();
    }

    // ---- enforcement ----------------------------------------------------

    [Fact]
    public async Task ReserveAsync_UnicodeLookupUnavailable_DoesNotGuessOrChargeOtherWindows()
    {
        var context = NewContext(200, """{"STRASSE":{"rpm":1}}""");
        _aliasKeys.Setup(reader => reader.GetKeysAsync(It.IsAny<string[]>(), context.RequestAborted))
            .ThrowsAsync(new TimeoutException());

        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            _service.ReserveAsync(context, "Straße", _estimate.Object));

        _estimate.VerifyNoOtherCalls();
        _limiter.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("""{"SORA-2":{"rpm":2,"tpm":5000}}""")]
    [InlineData("""{"SoRa-*":{"rpm":2,"tpm":5000}}""")]
    public async Task ReserveAsync_MixedCase_ReusesLowercaseWindowsAndReconcilesOriginalReservation(string rules)
    {
        SetupWindows(allowed: true, entryId: "request-1");
        var context = NewContext(null, rules);
        await _service.ReserveAsync(context, "Sora-2", () => Task.FromResult(200L));

        const string prefix = $"rate:vk:{KeyHash}:model:sora-2:";
        Assert.Equal([prefix + "rpm", prefix + "tpm"], _submitted!.Select(window => window.Key));
        Assert.Equal(["model:Sora-2:rpm", "model:Sora-2:tpm"], _submitted!.Select(window => window.Scope));

        await _service.ReconcileAsync(context, 123);
        await _service.ReconcileAsync(context, 123);
        _limiter.Verify(x => x.ReconcileAsync(prefix + "tpm", "request-1", 200, 123), Times.Once);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"other-model":{"tpm":1000}}""")]
    [InlineData("""{"sora-2":{"tpm":0,"rpm":0}}""")]
    public async Task ReserveAsync_WithoutAnApplicableModelRule_SkipsEstimationAndStorage(string modelLimits)
    {
        var context = NewContext(keyTpm: null, modelLimits);

        var decision = await _service.ReserveAsync(context, "sora-2", _estimate.Object);

        decision.Should().BeNull();
        _estimate.Verify(estimate => estimate(), Times.Never);
        _limiter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReserveAsync_KeyGroupAndModelWindows_ShareOneTokenEstimate()
    {
        SetupWindows(allowed: true);
        var context = NewContext(keyTpm: 100_000, modelLimits: """{"sora-2": {"rpm": 10, "tpm": 5000}}""",
            groupId: 5, groupTpm: 10_000);
        _estimate.Setup(estimate => estimate()).ReturnsAsync(900L);

        await _service.ReserveAsync(context, "sora-2", _estimate.Object);

        _estimate.Verify(estimate => estimate(), Times.Once);
        _submitted!.Select(w => w.Key).Should().Equal(
            RedisKeys.RateLimit.VirtualKeyTpm(KeyHash),
            RedisKeys.RateLimit.GroupTpm(5),
            RedisKeys.RateLimit.VirtualKeyModelRpm(KeyHash, "sora-2"),
            RedisKeys.RateLimit.VirtualKeyModelTpm(KeyHash, "sora-2"));

        var modelRpm = _submitted!.Single(w => w.Scope == "model:sora-2:rpm");
        modelRpm.Limit.Should().Be(10);
        modelRpm.Weight.Should().Be(1, "a per-model request ceiling counts requests, not tokens");
        modelRpm.UnitWeight.Should().BeTrue();

        var modelTpm = _submitted!.Single(w => w.Scope == "model:sora-2:tpm");
        modelTpm.Limit.Should().Be(5_000);
        modelTpm.UnitWeight.Should().BeFalse();
        _submitted!.Where(w => !w.UnitWeight).Select(w => w.Weight).Should().Equal(900L, 900L, 900L);
    }

    [Fact]
    public async Task ReserveAsync_ModelDeniesWhileTheKeyHasRoom_ReportsTheModelScope()
    {
        SetupWindows(allowed: false, deniedScope: "model:sora-2:rpm");
        var context = NewContext(keyTpm: 100_000, modelLimits: """{"sora-2": {"rpm": 10}}""");

        var decision = await _service.ReserveAsync(context, "sora-2", () => Task.FromResult(900L));

        decision!.IsAllowed.Should().BeFalse();
        decision.Scope.Should().Be("model:sora-2:rpm");
        decision.Limit.Should().Be(10);
    }

    [Fact]
    public async Task ReserveAsync_ModelWithOnlyARequestCeiling_NeedsNoTokenEstimate()
    {
        // The key has no token ceiling at all, so nothing weighted is submitted.
        SetupWindows(allowed: true);
        var context = NewContext(keyTpm: null, modelLimits: """{"sora-2": {"rpm": 10}}""");

        await _service.ReserveAsync(context, "sora-2", _estimate.Object);

        _estimate.Verify(estimate => estimate(), Times.Never);
        var window = _submitted.Should().ContainSingle().Subject;
        window.Scope.Should().Be("model:sora-2:rpm");
        context.Features.Get<TokenReservation>().Should().BeNull(
            "there is no weighted entry to reconcile");
    }

    [Fact]
    public async Task ReserveAsync_ModelNotCoveredByAnyRule_FallsBackToTheKeyCeilingAlone()
    {
        SetupWindows(allowed: true);
        var context = NewContext(keyTpm: 100_000, modelLimits: """{"sora-2": {"rpm": 10}}""");

        await _service.ReserveAsync(context, "gpt-5", () => Task.FromResult(900L));

        Assert.Single(_submitted!);
        _submitted!.Single().Scope.Should().Be("TPM");
    }

    [Fact]
    public async Task ReserveAsync_TightestTokenCeilingClampsTheReservation()
    {
        // The model ceiling is tighter than the key's, so it governs the clamp.
        SetupWindows(allowed: true);
        var context = NewContext(keyTpm: 100_000, modelLimits: """{"sora-2": {"tpm": 2000}}""");

        await _service.ReserveAsync(context, "sora-2", () => Task.FromResult(999_999L));

        _submitted!.Should().AllSatisfy(w => w.Weight.Should().Be(2_000));
    }

    [Fact]
    public async Task ReconcileAsync_CorrectsEveryWeightedWindowIncludingPerModel()
    {
        SetupWindows(allowed: true, entryId: "entry-9");
        var context = NewContext(keyTpm: 100_000, modelLimits: """{"sora-2": {"tpm": 50000}}""");
        await _service.ReserveAsync(context, "sora-2", () => Task.FromResult(4_000L));

        await _service.ReconcileAsync(context, 1_200);

        _limiter.Verify(x => x.ReconcileAsync(
            RedisKeys.RateLimit.VirtualKeyTpm(KeyHash), "entry-9", 4_000, 1_200), Times.Once);
        _limiter.Verify(x => x.ReconcileAsync(
            RedisKeys.RateLimit.VirtualKeyModelTpm(KeyHash, "sora-2"), "entry-9", 4_000, 1_200), Times.Once);
    }

    private static DefaultHttpContext NewContext(int? keyTpm, string? modelLimits, int? groupId = null, int? groupTpm = null)
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new HttpRateLimitContext(KeyHash)
        {
            Tpm = keyTpm, ModelRateLimits = modelLimits, GroupId = groupId, GroupTpm = groupTpm
        });
        return context;
    }

    private void SetupWindows(bool allowed, string? deniedScope = null, string entryId = "entry")
    {
        _limiter
            .Setup(x => x.CheckAsync(It.IsAny<IReadOnlyList<RateLimitWindow>>(), It.IsAny<long>(), It.IsAny<string?>()))
            .ReturnsAsync((IReadOnlyList<RateLimitWindow> windows, long _, string? _) =>
            {
                _submitted = windows;
                var states = windows
                    .Select(w => new RateLimitWindowState
                    {
                        Scope = w.Scope,
                        Current = w.Weight,
                        Limit = w.Limit,
                        ResetsAt = DateTime.UtcNow.AddSeconds(25)
                    })
                    .ToArray();

                return new MultiWindowRateLimitResult
                {
                    IsAllowed = allowed,
                    EntryId = allowed ? entryId : null,
                    Windows = states,
                    DeniedWindow = allowed ? null : states.First(s => s.Scope == deniedScope)
                };
            });

        _limiter
            .Setup(x => x.ReconcileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<long>()))
            .ReturnsAsync(true);
    }
}
