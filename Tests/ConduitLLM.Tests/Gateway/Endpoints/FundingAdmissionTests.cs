using System.Security.Claims;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using StackExchange.Redis;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed partial class FundingAdmissionTests
{
    private readonly Mock<IFundingAdmissionReader> _bindings = new(MockBehavior.Strict);
    private readonly Mock<IDatabase> _redis = new(MockBehavior.Strict);
    private static readonly FundingAdmission Healthy = new(91, 10m, true);

    [Fact]
    public async Task ReadAsync_CombinesPendingAndReservedSpendOnce_IncludesSubCentUnits()
    {
        _redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(It.IsAny<string>(), It.Is<RedisKey[]>(keys => keys.SequenceEqual(new RedisKey[]
            {
                "pending_spend:group:91", "pending_spend_units:group:91", "reserved_spend:group:91",
                "pending_spend_window_total_units:group:91", "batch_job_reserved_units:group:91"
            })), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "1.25", "125000000", "0.75", "400000", "1" }));
        Assert.Equal(3.25400001m, await PendingReader().ReadAsync(91, CancellationToken.None));
    }

    [Fact]
    public async Task ReadAsync_MissingRedisOrMalformedAmounts_ReturnsUnavailable()
    {
        Assert.Null(await new RedisPendingSpendReader().ReadAsync(91, CancellationToken.None));
        _redis.SetupSequence(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[5]))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "bad", "1", "0", "0", "0" }))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "0", "0", "-1", "0", "0" }))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "0", "0", "0", "0.1", "0" }))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "0", "0", "0", "0", "9223372036854775808" }));
        var reader = PendingReader();
        Assert.Equal(0m, await reader.ReadAsync(91, CancellationToken.None));
        for (var i = 0; i < 4; i++)
            Assert.Null(await reader.ReadAsync(91, CancellationToken.None));
    }

    [Theory]
    [InlineData("POST", false)]
    [InlineData("GET", true)]
    [InlineData("DELETE", true)]
    public async Task RequireBalance_ExpiredLease_BlocksOnlyNewWork(string method, bool expected)
    {
        _bindings.Setup(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Healthy with { IsCurrent = false });
        Assert.Equal(expected ? 200 : 503, await InvokeAsync(method));
        _redis.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RequireBalance_CachedKeyHasMoved_RejectsAdmissionAgainstAnotherWallet()
    {
        _bindings.Setup(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Healthy with { GroupId = 99 });
        Assert.Equal(503, await InvokeAsync());
        _redis.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RequireBalance_UnboundGroup_KeepsExistingAdmissionPolicy()
    {
        _bindings.Setup(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>())).Returns(Task.FromResult<FundingAdmission?>(null));
        Assert.Equal(200, await InvokeAsync(mode: BillingAdmissionMode.Shadow));
        _redis.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RequireBalance_UnknownBindingOrPendingSpend_BlocksNewWork()
    {
        _bindings.SetupSequence(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException()).ReturnsAsync(Healthy);
        _redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ThrowsAsync(new RedisException("Unavailable"));
        Assert.Equal(503, await InvokeAsync());
        Assert.Equal(503, await InvokeAsync());
        _redis.Verify(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster), Times.Once);
    }

    [Fact]
    public async Task RequireBalance_BalanceChangesDuringRedisRead_RejectsInconsistentSample()
    {
        _bindings.SetupSequence(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Healthy).ReturnsAsync(Healthy with { Balance = 1m });
        _redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[5]));
        Assert.Equal(503, await InvokeAsync());
    }

    [Theory]
    [InlineData(BillingAdmissionMode.Shadow, "0", 503)]
    [InlineData(BillingAdmissionMode.Off, "0", 503)]
    [InlineData(BillingAdmissionMode.Enforce, "9.99999999", 200)]
    [InlineData(BillingAdmissionMode.Enforce, "10", 402)]
    public async Task RequireBalance_CurrentLease_RequiresEnforcementAndRemainingBalance(
        BillingAdmissionMode mode, string reserved, int expectedStatus)
    {
        _bindings.Setup(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(Healthy);
        _redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "0", "0", reserved, "0", "0" }));
        Assert.Equal(expectedStatus, await InvokeAsync(mode: mode));
    }

    private RedisPendingSpendReader PendingReader()
    {
        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(c => c.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(_redis.Object);
        return new RedisPendingSpendReader(connection.Object);
    }

    private async Task<int> InvokeAsync(string method = "POST", BillingAdmissionMode mode = BillingAdmissionMode.Enforce,
        Action<IServiceCollection>? configure = null, Action<HttpContext>? inspect = null, int keyId = 7)
    {
        var registrations = new ServiceCollection()
            .Configure<BillingAdmissionOptions>(o => o.Mode = mode)
            .AddSingleton(PendingReader());
        configure?.Invoke(registrations);
        using var services = registrations.BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("VirtualKey", "test")], "test")),
            RequestServices = services
        };
        http.Request.Method = method;
        http.Items["VirtualKey"] = "test";
        var keys = new Mock<IVirtualKeyRuntimeService>();
        keys.Setup(k => k.ValidateVirtualKeyAsync("test", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Success(new VirtualKey { Id = keyId, VirtualKeyGroupId = Healthy.GroupId, IsEnabled = true }));
        var filter = new RequireBalanceEndpointFilter(keys.Object,
            NullLogger<RequireBalanceEndpointFilter>.Instance, _bindings.Object);
        var result = await filter.InvokeAsync(EndpointFilterInvocationContext.Create(http, new object()),
            _ => ValueTask.FromResult<object?>(Results.Ok()));
        inspect?.Invoke(http);
        return Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode!.Value;
    }
}
