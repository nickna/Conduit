using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Security;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Persistence.Funding;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Moq;

using StackExchange.Redis;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class FundingEndpointsTests : IDisposable
{
    private const string Root = "/v1/admin/virtual-key-groups/42";
    private const string Operations = Root + "/funding-operations";
    private const string Token = "unit-test-only-funding-service-credential";
    private const string Purchase = """
        {
          "bindingId":"bound","bindingVersion":"1","externalGroupId":"owner",
          "operationId":"im:test:123","walletSequence":"1","currency":"USD",
          "amountUnits":"9007199254740993","reason":"purchase",
          "sourceReference":"payment","correlationId":"correlation"
        }
        """;
    private const string Health = """
        {
          "bindingId":"bound","bindingVersion":"1","externalGroupId":"owner",
          "walletSequence":"1","healthSequence":"2","admissionUntil":null
        }
        """;
    private static readonly FundingScope Scope = new(42, "wallet-worker", "test");
    private static readonly FundingBinding Binding = new("bound", 1, "owner");
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly Mock<IFundingStore> _store = new(MockBehavior.Strict);
    private readonly AdminEndpointTestHost _host;

    public FundingEndpointsTests() => _host = CreateHost(() => new RedisPendingSpendReader());

    private AdminEndpointTestHost CreateHost(Func<RedisPendingSpendReader> pending)
    {
        var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["CONDUIT_FUNDING_SERVICE_ID"] = Scope.ServiceId,
                    ["CONDUIT_FUNDING_ENVIRONMENT"] = Scope.Environment,
                    ["CONDUIT_FUNDING_SERVICE_KEY"] = Token
                }).Build());
            services.AddFundingAuthentication();
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(_store.Object);
            services.AddSingleton(_ => pending());
        }, FundingEndpoints.MapFundingEndpoints);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return host;
    }

    public void Dispose() => _host.Dispose();

    private static StringContent Json(string content) => new(content, Encoding.UTF8, "application/json");

    [Fact]
    public async Task PostOperation_ExactUnitsAndScopedLookup_ReturnIdenticalReceipt()
    {
        var operation = new FundingOperation(Binding, "im:test:123", 1, 90071992.54740993m,
            "purchase", "payment", "correlation");
        var receipt = new FundingReceipt(operation, 9007199254740997L, 2, 90071992.54740992m, Now);
        _store.Setup(s => s.PostAsync(Scope, operation, It.IsAny<CancellationToken>())).ReturnsAsync(receipt);
        _store.Setup(s => s.ReadReceiptAsync(Scope, operation.OperationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(receipt);

        using var posted = await _host.Client.PostAsync(Operations, Json(Purchase));
        using var lookup = await _host.Client.GetAsync($"{Operations}/{operation.OperationId}");

        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        Assert.True(posted.Headers.CacheControl?.NoStore);
        Assert.True(lookup.Headers.CacheControl?.NoStore);
        var body = await posted.Content.ReadAsStringAsync();
        Assert.Equal(body, await lookup.Content.ReadAsStringAsync());
        using var document = JsonDocument.Parse(body);
        var data = document.RootElement;
        Assert.Equal(42, data.GetProperty("groupId").GetInt32());
        Assert.Equal("9007199254740993", data.GetProperty("amountUnits").GetString());
        Assert.Equal("9007199254740997", data.GetProperty("transactionId").GetString());
        Assert.Equal("9007199254740992", data.GetProperty("balanceAfterUnits").GetString());
        Assert.Equal("1", data.GetProperty("walletSequence").GetString());
        Assert.Equal("2", data.GetProperty("postingSequence").GetString());
        _store.VerifyAll();
    }

    [Theory]
    [InlineData("purchase", "1")]
    [InlineData("reversal", "-1")]
    [InlineData("restoration", "1")]
    [InlineData("support", "-1")]
    [InlineData("support", "1")]
    public async Task PostOperation_ValidReasonAndSign_ForwardsSignedUnits(string reason, string units)
    {
        var amount = units == "1" ? 0.00000001m : -0.00000001m;
        var operation = new FundingOperation(Binding, "im:test:123", 1, amount, reason, "payment", "correlation");
        _store.Setup(s => s.PostAsync(Scope, operation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FundingReceipt(operation, 1, 1, amount, Now));
        using var response = await _host.Client.PostAsync(Operations,
            Json(Purchase.Replace("purchase", reason).Replace("9007199254740993", units)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _store.VerifyAll();
    }

    [Theory]
    [InlineData("9007199254740993", "0")]
    [InlineData("9007199254740993", "-1")]
    [InlineData("9007199254740993", "+1")]
    [InlineData("9007199254740993", "01")]
    [InlineData("9007199254740993", "0.01")]
    [InlineData("9007199254740993", "1e8")]
    [InlineData("9007199254740993", "10000000000000000000")]
    [InlineData("\"9007199254740993\"", "9007199254740993")]
    [InlineData("USD", "EUR")]
    [InlineData("purchase", "reversal")]
    [InlineData("purchase", "usage")]
    [InlineData("im:test:123", "bad/id")]
    [InlineData("payment", " ")]
    [InlineData("\"walletSequence\":\"1\"", "\"walletSequence\":\"0\"")]
    [InlineData("\"bindingVersion\":\"1\"", "\"bindingVersion\":\"01\"")]
    [InlineData("\"bindingId\":\"bound\",", "")]
    [InlineData("\"bindingId\":\"bound\"", "\"serviceId\":\"worker\",\"bindingId\":\"bound\"")]
    public async Task PostOperation_InvalidData_ReturnsBadRequestBeforeStore(string original, string replacement)
    {
        using var response = await _host.Client.PostAsync(Operations, Json(Purchase.Replace(original, replacement)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PostOperation_SequenceConflict_ReturnsConflictWithoutRetry()
    {
        _store.Setup(s => s.PostAsync(Scope, It.IsAny<FundingOperation>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FundingConflictException("Wrong sequence."));
        using var response = await _host.Client.PostAsync(Operations, Json(Purchase));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Single(_store.Invocations);
    }

    [Fact]
    public async Task GetReceipt_NotVisibleToService_ReturnsNotFound()
    {
        _store.Setup(s => s.ReadReceiptAsync(Scope, "im:test:123", It.IsAny<CancellationToken>()))
            .Returns(Task.FromResult<FundingReceipt?>(null));
        using var response = await _host.Client.GetAsync(Operations + "/im:test:123");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        _store.VerifyAll();
    }

    [Fact]
    public async Task GetPostings_BoundedPage_PreservesCursorAndCorrectionReference()
    {
        const long after = 9007199254740993L;
        var refund = new GroupPosting(after + 1, 42, 0.004m, 9.996m, "usageRefund", null, "refund",
            "9007199254740991", Now, Now, "correction", null, "operator", null);
        _store.Setup(s => s.ReadPostingsAsync(Scope, after, after + 2, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PostingPage(Binding, after + 2, after + 1, [refund]));

        using var response = await _host.Client.GetAsync($"{Root}/postings?after={after}&through={after + 2}&limit=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var page = document.RootElement;
        Assert.Equal("9007199254740995", page.GetProperty("through").GetString());
        Assert.Equal("9007199254740994", page.GetProperty("nextAfter").GetString());
        Assert.True(page.GetProperty("hasMore").GetBoolean());
        var item = Assert.Single(page.GetProperty("data").EnumerateArray());
        Assert.Equal("9007199254740991", item.GetProperty("originalTransactionId").GetString());
        Assert.Equal("400000", item.GetProperty("amountUnits").GetString());
        Assert.Equal("999600000", item.GetProperty("balanceAfterUnits").GetString());
        _store.VerifyAll();
    }

    [Theory]
    [InlineData("after=-1")]
    [InlineData("after=1&through=0")]
    [InlineData("through=9223372036854775808")]
    [InlineData("limit=101")]
    [InlineData("limit=0")]
    public async Task GetPostings_InvalidCursorOrLimit_RejectsBeforeStore(string query)
    {
        using var response = await _host.Client.GetAsync($"{Root}/postings?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetBalance_RedisUnavailable_ExposesDebtAndUnknownPendingSpend()
    {
        _store.Setup(s => s.ReadStateAsync(Scope, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FundingState(Binding, 1, 3, -0.00000001m, 0, 0, 2, null));
        using var response = await _host.Client.GetAsync($"{Root}/balance-snapshot");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var snapshot = document.RootElement;
        Assert.Equal("3", snapshot.GetProperty("postingSequence").GetString());
        Assert.Equal("-1", snapshot.GetProperty("balanceUnits").GetString());
        Assert.Equal("unavailable", snapshot.GetProperty("pendingStatus").GetString());
        Assert.Equal(JsonValueKind.Null, snapshot.GetProperty("pendingUnits").ValueKind);
    }

    [Theory]
    [InlineData(false, "observed", "400001")]
    [InlineData(true, "changed", null)]
    public async Task GetBalance_PostingDuringPendingRead_DoesNotDoubleCount(
        bool flush, string expectedStatus, string? expectedUnits)
    {
        var before = new FundingState(Binding, 1, 1, 10m, 0, 0, 2, null);
        var after = flush ? before with { PostingSequence = 2, Balance = 9.996m } : before;
        _store.SetupSequence(s => s.ReadStateAsync(Scope, It.IsAny<CancellationToken>()))
            .ReturnsAsync(before).ReturnsAsync(after);
        var redis = new Mock<IDatabase>();
        redis.Setup(db => db.ScriptEvaluateReadOnlyAsync(
            It.IsAny<string>(), It.IsAny<RedisKey[]>(), null, CommandFlags.DemandMaster))
            .ReturnsAsync(RedisResult.Create(new RedisValue[] { "0", "1", "0", "400000", "0" }));
        var connection = new Mock<IConnectionMultiplexer>();
        connection.Setup(c => c.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(redis.Object);
        using var host = CreateHost(() => new RedisPendingSpendReader(connection.Object));
        using var response = await host.Client.GetAsync($"{Root}/balance-snapshot");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedStatus, body.RootElement.GetProperty("pendingStatus").GetString());
        Assert.Equal(expectedUnits, body.RootElement.GetProperty("pendingUnits").GetString());
        Assert.Equal(flush ? "999600000" : "1000000000", body.RootElement.GetProperty("balanceUnits").GetString());
    }

    [Fact]
    public async Task GetBalance_FirstRedisConnectionFails_PreservesPostedBalance()
    {
        _store.Setup(s => s.ReadStateAsync(Scope, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FundingState(Binding, 1, 1, 1m, 0, 0, 2, null));
        using var host = CreateHost(() => throw new TimeoutException());
        using var response = await host.Client.GetAsync($"{Root}/balance-snapshot");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("unavailable", body.RootElement.GetProperty("pendingStatus").GetString());
        Assert.Equal("100000000", body.RootElement.GetProperty("balanceUnits").GetString());
    }

    [Fact]
    public async Task SetHealth_ExplicitPause_RequiresCurrentSequencesAndNullDeadline()
    {
        _store.Setup(s => s.SetHealthAsync(Scope, Binding, 1, 2, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FundingState(Binding, 1, 3, 0, 0, 0, 2, null));
        using var response = await _host.Client.PostAsync($"{Root}/funding-health", Json(Health));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("admissionUntil").ValueKind);
        Assert.Equal("2", body.RootElement.GetProperty("healthSequence").GetString());
        _store.VerifyAll();

        using var invalid = await _host.Client.PostAsync($"{Root}/funding-health",
            Json(Health.Replace(",\"admissionUntil\":null", "")));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Single(_store.Invocations);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetBalance_InvalidGroup_RejectsBeforeStore(int groupId)
    {
        using var response = await _host.Client.GetAsync($"/v1/admin/virtual-key-groups/{groupId}/balance-snapshot");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _store.VerifyNoOtherCalls();
    }
}
