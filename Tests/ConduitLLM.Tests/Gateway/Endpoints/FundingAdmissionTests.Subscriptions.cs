using System.Net;
using System.Net.Http.Headers;
using System.Text;

using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Persistence.Funding;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Tests.Core.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;

using StackExchange.Redis;
using StackExchange.Redis.KeyspaceIsolation;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed partial class FundingAdmissionTests
{
    private const string Policy = """
        {"schemaVersion":1,"environment":"launch","groupId":91,"bindingId":"binding",
         "bindingVersion":"9007199254740993","externalGroupId":"customer",
         "tier":"PRO","usageDiscountPct":10,"requestsPerMinute":300}
        """;

    private static readonly string PolicySecret = new('x', 32);
    private static FundingAdmission Bound => Healthy with
    {
        Environment = "launch", Binding = new FundingBinding("binding", 9007199254740993, "customer")
    };

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    public void SubscriptionPolicy_ActualHostRegistrations_RequireExplicitOrConfiguredIntegration(
        bool required, bool hasOrigin, bool hasKey, bool expected)
    {
        var builder = WebApplication.CreateBuilder();
        global::Program.ConfigureBasicSettings(builder);
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BillingAdmission:Mode"] = "Enforce",
            ["BillingAdmission:RequireSubscriptionPolicy"] = required.ToString(),
            ["CONDUIT_BILLING_POLICY_BASE_URL"] = hasOrigin ? "https://example.org" : null,
            ["CONDUIT_BILLING_POLICY_KEY"] = hasKey ? PolicySecret : null
        });
        builder.Services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
        builder.Services.AddGatewaySpendProcessing(builder.Configuration);
        builder.Services.AddConduitRateLimiting(builder.Configuration, "test-only");
        using var services = builder.Services.BuildServiceProvider();

        var options = services.GetRequiredService<IOptions<BillingAdmissionOptions>>().Value;
        Assert.Equal(BillingAdmissionMode.Enforce, options.Mode);
        Assert.Equal(expected, options.RequireSubscriptionPolicy);
        Assert.IsType<SubscriptionPolicyClient>(services.GetRequiredService<SubscriptionPolicyClient>());
        Assert.IsType<SlidingWindowRateLimiter>(services.GetRequiredService<ISlidingWindowRateLimiter>());
    }

    [Theory]
    [InlineData("FREE", 0, 60)]
    [InlineData("PRO", 10, 300)]
    [InlineData("ENTERPRISE", 25, 2000)]
    public async Task RequireBalance_ValidBinding_PinsTierAndChargesSharedMinuteOnce(string tier, int discount, int rpm)
    {
        var probe = SetupBound();
        probe.Reply = Policy.Replace("PRO", tier).Replace(":10,", $":{discount},").Replace(":300", $":{rpm}");
        Assert.Equal(200, await InvokeAsync(configure: probe.Register, inspect: http =>
        {
            Assert.Equal(new SubscriptionTierPolicy(tier, discount, rpm), http.Features.Get<SubscriptionTierPolicy>());
            Assert.Equal(rpm.ToString(), http.Response.Headers["X-RateLimit-Limit"].ToString());
        }));
        Assert.Equal(1, probe.Reads);
        var window = Assert.Single(probe.Windows);
        Assert.Equal(RedisKeys.RateLimit.SubscriptionRpm(91), window.Key);
        Assert.NotEqual(RedisKeys.RateLimit.GroupRpm(91), window.Key);
        Assert.Equal(rpm, window.Limit);
        Assert.Equal(60_000, window.WindowMs);
    }

    [SkippableFact]
    public async Task RequireBalance_RealRedis_EnforcesOneMinuteAcrossKeysAndPlanChanges()
    {
        var prefix = RedisTestServer.NewKeyPrefix("funding-tier");
        var db = RedisTestServer.Require().GetDatabase().WithKeyPrefix(prefix);
        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(c => c.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(db);
        var probe = SetupBound();
        var free = Policy.Replace("PRO", "FREE").Replace(":10,", ":0,").Replace(":300", ":60");

        void Configure(IServiceCollection services)
        {
            probe.Register(services);
            services.AddSingleton(new RedisPendingSpendReader(connection.Object));
            services.AddSingleton<ISlidingWindowRateLimiter>(new SlidingWindowRateLimiter(connection.Object, NullLogger.Instance));
        }

        try
        {
            probe.Reply = free;
            for (var i = 0; i < 60; i++)
                Assert.Equal(200, await InvokeAsync(configure: Configure, keyId: 7 + i % 2));
            Assert.Equal(429, await InvokeAsync(configure: Configure, keyId: 8));

            probe.Reply = Policy;
            Assert.Equal(200, await InvokeAsync(configure: Configure, keyId: 7));
            probe.Reply = free;
            Assert.Equal(429, await InvokeAsync(configure: Configure, keyId: 8));

            Assert.Equal(63, probe.Reads);
            Assert.Equal(61, await db.SortedSetLengthAsync(RedisKeys.RateLimit.SubscriptionRpm(91)));
            Assert.False(await db.KeyExistsAsync(RedisKeys.RateLimit.GroupRpm(91)));
        }
        finally
        {
            await RedisTestServer.CleanupAsync(prefix);
        }
    }

    [Fact]
    public async Task RequireBalance_GroupDowngradeAcrossKeys_RechecksPolicyAndKeepsTheSameWindow()
    {
        var probe = SetupBound();
        probe.Existing = 59;
        Assert.Equal(200, await InvokeAsync(configure: probe.Register, keyId: 7));
        probe.Reply = Policy.Replace("PRO", "FREE").Replace(":10,", ":0,").Replace(":300", ":60");
        Assert.Equal(429, await InvokeAsync(configure: probe.Register, keyId: 8, inspect: http =>
        {
            Assert.Null(http.Features.Get<SubscriptionTierPolicy>());
            Assert.Equal("subscription:rpm", http.Response.Headers["X-RateLimit-Scope"].ToString());
            Assert.True(int.Parse(http.Response.Headers.RetryAfter.ToString()) > 0);
        }));
        Assert.Equal(2, probe.Reads);
        Assert.Equal(2, probe.Windows.Count);
        Assert.Equal(probe.Windows[0].Key, probe.Windows[1].Key);
        Assert.Equal(300, probe.Windows[0].Limit);
        Assert.Equal(60, probe.Windows[1].Limit);
    }

    [Theory]
    [InlineData("launch", "Launch")]
    [InlineData("customer", "other")]
    [InlineData("91,", "92,")]
    [InlineData("\"binding\"", "\"stale\"")]
    [InlineData("9007199254740993", "9007199254740992")]
    [InlineData("\"9007199254740993\"", "9007199254740993")]
    [InlineData("PRO", "FREE")]
    [InlineData(":10,", ":11,")]
    [InlineData(":300", ":301")]
    [InlineData(":1,", ":2,")]
    [InlineData(":1,", ":1,\"schemaVersion\":1,")]
    [InlineData("{", "")]
    public async Task RequireBalance_InconsistentOrMalformedPolicy_DeniesBeforeRateWindow(string from, string to)
    {
        var probe = SetupBound();
        probe.Reply = Policy.Replace(from, to);
        Assert.NotEqual(Policy, probe.Reply);
        Assert.Equal(503, await InvokeAsync(configure: probe.Register));
        Assert.Equal(1, probe.Reads);
        Assert.Empty(probe.Windows);
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.OK, false)]
    public async Task RequireBalance_FailedOrCacheableResponse_BlocksNewWork(HttpStatusCode status, bool noStore)
    {
        var probe = SetupBound();
        probe.Status = status;
        probe.NoStore = noStore;
        Assert.Equal(503, await InvokeAsync(configure: probe.Register));
        Assert.Equal(1, probe.Reads);
        Assert.Empty(probe.Windows);
    }

    [Theory]
    [InlineData("http://example.org", true)]
    [InlineData("https://example.org/path", true)]
    [InlineData("https://user@example.org", true)]
    [InlineData("https://example.org", false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public async Task RequireBalance_MissingOrUnsafeSettings_FailsClosedWithoutSending(string? origin, bool setKey)
    {
        var probe = SetupBound();
        probe.Origin = origin;
        probe.Key = setKey ? PolicySecret : null;
        Assert.Equal(503, await InvokeAsync(configure: probe.Register));
        Assert.Equal(0, probe.Reads);
        Assert.Empty(probe.Windows);
    }

    [Fact]
    public async Task RequireBalance_LeaseExpiresWhilePolicyIsRead_DeniesAdmission()
    {
        var probe = SetupBound();
        _bindings.SetupSequence(x => x.ReadForKeyAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Bound).ReturnsAsync(Bound with { IsCurrent = false });
        Assert.Equal(503, await InvokeAsync(configure: probe.Register));
        Assert.Equal(1, probe.Reads);
        Assert.Empty(probe.Windows);
    }

    [Fact]
    public async Task RequireBalance_DegradedLimiter_DeniesAdmissionRegardlessOfFailureMode()
    {
        var probe = SetupBound();
        probe.Degraded = true;
        Assert.Equal(503, await InvokeAsync(configure: probe.Register,
            inspect: http => Assert.Null(http.Features.Get<SubscriptionTierPolicy>())));
        Assert.Single(probe.Windows);
    }

    [Fact]
    public async Task RequireBalance_PollCancelAndUnbound_SkipTierService()
    {
        var probe = SetupBound();
        Assert.Equal(200, await InvokeAsync("GET", configure: probe.Register));
        Assert.Equal(200, await InvokeAsync("DELETE", configure: probe.Register));
        _bindings.Setup(s => s.ReadForKeyAsync(7, It.IsAny<CancellationToken>())).Returns(Task.FromResult<FundingAdmission?>(null));
        Assert.Equal(200, await InvokeAsync(configure: probe.Register));
        Assert.Equal(0, probe.Reads);
        Assert.Empty(probe.Windows);
    }

    private PolicyProbe SetupBound()
    {
        _bindings.Setup(s => s.ReadForKeyAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Bound);
        _redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[5]));
        return new PolicyProbe();
    }

    private sealed class PolicyProbe
    {
        public string Reply { get; set; } = Policy;
        public int Reads { get; private set; }
        public int Existing { get; set; }
        public bool Degraded { get; set; }
        public List<RateLimitWindow> Windows { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool NoStore { get; set; } = true;
        public string? Key { get; set; } = PolicySecret;
        public string? Origin { get; set; } = "https://example.org";

        public void Register(IServiceCollection services)
        {
            IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONDUIT_BILLING_POLICY_KEY"] = Key,
                ["CONDUIT_BILLING_POLICY_BASE_URL"] = Origin
            }).Build();
            SubscriptionPolicyClient.Register(services, config);
            if (Key == null && Origin == null)
                services.Configure<BillingAdmissionOptions>(options => options.RequireSubscriptionPolicy = true);
            services.AddSingleton(_ => new SubscriptionPolicyClient(new HttpClient(new Handler(this)), config));
            var limiter = new Mock<ISlidingWindowRateLimiter>(MockBehavior.Strict);
            limiter.Setup(l => l.CheckAsync(It.IsAny<IReadOnlyList<RateLimitWindow>>(), It.IsAny<long>(), null))
                .ReturnsAsync((IReadOnlyList<RateLimitWindow> windows, long _, string? _) =>
                {
                    var window = Assert.Single(windows);
                    Windows.Add(window);
                    var admit = Existing < window.Limit;
                    if (admit) Existing++;
                    var state = new RateLimitWindowState
                    {
                        Scope = window.Scope, Current = Existing, Limit = window.Limit,
                        ResetsAt = DateTime.UtcNow.AddSeconds(30)
                    };
                    return new MultiWindowRateLimitResult
                    {
                        IsAllowed = admit, Degraded = Degraded, EntryId = admit ? "entry" : null,
                        Windows = [state], DeniedWindow = admit ? null : state
                    };
                });
            services.AddSingleton(limiter.Object);
        }

        private sealed class Handler(PolicyProbe probe) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                probe.Reads++;
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("https://example.org/api/internal/billing-policy/91", request.RequestUri!.AbsoluteUri);
                Assert.Equal("Bearer " + PolicySecret, request.Headers.Authorization?.ToString());
                Assert.True(request.Headers.CacheControl?.NoCache);
                return Task.FromResult(CreatePolicyResponse());
            }

            // As with any HttpMessageHandler, the caller owns and disposes the returned response.
            private HttpResponseMessage CreatePolicyResponse() => new(probe.Status)
            {
                Content = new StringContent(probe.Reply, Encoding.UTF8, "application/json"),
                Headers = { CacheControl = new CacheControlHeaderValue { NoStore = probe.NoStore } }
            };
        }
    }
}
