using System.Text.Json;

using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Responses;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.UsageTracking;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class ChatSpendAdmissionTests
{
    private readonly DefaultHttpContext _context = new();
    private readonly Mock<IChatSpendEstimator> _estimator = new();
    private readonly Mock<ISpendReservationService> _reservations = new();
    private readonly Mock<ILLMClientFactory> _factory = new();
    private readonly Mock<ILLMClient> _client = new();
    private readonly Mock<IModelProviderMappingReader> _mappings = new();
    private readonly Mock<ILogger<ChatEndpoints>> _logger = new();
    private readonly string _requestId;

    [Fact]
    public void RoundsAtFinalLedgerPrecisionAndNeverUnderReserves()
    {
        var plan = new SubscriptionTierPolicy("ENTERPRISE", 25, 2000);
        Assert.Equal(0.00000002m, plan.Apply(0.00000002m)); // 1.5 units
        Assert.Equal(0.00000002m, plan.Apply(0.00000003m)); // 2.25 units
        Assert.Equal(0.00000003m, plan.Reserve(0.00000003m));
        Assert.Equal(0m, plan.Reserve(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.Apply(-1m));
    }

    public ChatSpendAdmissionTests()
    {
        _context.Items[HttpContextKeys.VirtualKeyId] = 42;
        _context.Response.Body = new MemoryStream();
        _requestId = _context.GetOrCreateRequestAccountingContext().BillingRequestId;
        _estimator.Setup(x => x.EstimateMaximumCostAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 0.25m, 10, 128, null));
        _reservations.Setup(x => x.ReserveAsync(42, _requestId, 0.25m))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, 0.25m));
        _reservations.Setup(x => x.MarkInvocationStartedAsync(42, _requestId)).ReturnsAsync(true);
        _factory.Setup(x => x.GetClientForChatAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_client.Object);
        _client.Setup(x => x.CreateChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatCompletionResponse
            {
                Id = "r", Object = "chat.completion", Created = 0, Model = "model", Usage = new Usage(),
                Choices = [new Choice { Index = 0, FinishReason = FinishReason.Stop,
                    Message = new Message { Role = MessageRole.Assistant, Content = "ok" } }]
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OffSkipsAdmissionAsync(bool responses)
    {
        await InvokeAsync(responses, BillingAdmissionMode.Off);

        _estimator.VerifyNoOtherCalls();
        _reservations.VerifyNoOtherCalls();
        Assert.Null(_context.GetRequestAccountingSnapshot().Reservation);
        Assert.Single(_client.Invocations);
    }

    [Theory]
    [InlineData(false, "FREE", 0, 60, 100)]
    [InlineData(true, "FREE", 0, 60, 100)]
    [InlineData(false, "PRO", 10, 300, 90)]
    [InlineData(true, "PRO", 10, 300, 90)]
    [InlineData(false, "ENTERPRISE", 25, 2000, 75)]
    [InlineData(true, "ENTERPRISE", 25, 2000, 75)]
    public async Task NewWorkReservesTheAdmittedCustomerPrice(
        bool responses, string tier, int discount, int rpm, int cents)
    {
        _context.Features.Set(new SubscriptionTierPolicy(tier, discount, rpm));
        _estimator.Setup(x => x.EstimateMaximumCostAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 1m, 10, 128, null));
        var expected = cents / 100m;
        _reservations.Setup(x => x.ReserveAsync(42, _requestId, expected))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, expected));

        await InvokeAsync(responses, BillingAdmissionMode.Enforce);

        _reservations.Verify(x => x.ReserveAsync(42, _requestId, expected), Times.Once);
        Assert.Single(_client.Invocations);
    }

    [Fact]
    public async Task ProvisionalLookupTimeoutStillEnforcesAdmissionWithoutLoggingRequestData()
    {
        _mappings.Setup(x => x.GetMappingByModelAliasAsync("model"))
            .ThrowsAsync(new TimeoutException("model\r\nprivate lookup details"));

        await InvokeAsync(false, BillingAdmissionMode.Enforce);

        _reservations.Verify(x => x.ReserveAsync(42, _requestId, 0.25m), Times.Once);
        Assert.Single(_client.Invocations);
        var warning = Assert.Single(_logger.Invocations, call =>
            call.Method.Name == nameof(ILogger.Log) && call.Arguments[0] is LogLevel.Warning);
        Assert.Null(warning.Arguments[3]);
        Assert.Equal("Provisional provider lookup failed (TimeoutException)", warning.Arguments[2].ToString());
    }

    [Theory]
    [InlineData(false, "missing", 503, "billing_unavailable")]
    [InlineData(true, "missing", 503, "billing_unavailable")]
    [InlineData(false, "pricing", 503, "pricing_unavailable")]
    [InlineData(true, "pricing", 503, "pricing_unavailable")]
    [InlineData(false, "balance", 402, "insufficient_balance")]
    [InlineData(true, "balance", 402, "insufficient_balance")]
    [InlineData(false, "storage", 503, "billing_unavailable")]
    [InlineData(true, "storage", 503, "billing_unavailable")]
    public async Task EnforcedAdmissionRejectsBeforeRoutingAsync(bool responses, string failure, int status, string code)
    {
        if (failure == "missing")
            _context.Items.Remove(HttpContextKeys.VirtualKeyId);
        else if (failure == "pricing")
            _estimator.Setup(x => x.EstimateMaximumCostAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("internal pricing failure"));
        else
            _reservations.Setup(x => x.ReserveAsync(42, _requestId, 0.25m)).ReturnsAsync(new SpendReservationResult(
                failure == "balance" ? SpendReservationOutcome.InsufficientBalance : SpendReservationOutcome.Unavailable, 0.25m));

        var result = await InvokeAsync(responses, BillingAdmissionMode.Enforce);

        AssertError(result, status, code);
        Assert.Null(_context.GetRequestAccountingSnapshot().Reservation);
        _factory.VerifyNoOtherCalls();
        _client.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(BillingAdmissionMode.Enforce)]
    [InlineData(BillingAdmissionMode.Shadow)]
    public async Task CancelledEstimatePropagatesBeforeReservationAsync(BillingAdmissionMode mode)
    {
        using var abort = new CancellationTokenSource();
        abort.Cancel();
        var admission = new ChatSpendAdmission(_estimator.Object, _reservations.Object,
            new BillingAdmissionOptions { Mode = mode }, NullLogger.Instance);
        _estimator.Setup(x => x.EstimateMaximumCostAsync(It.IsAny<ChatCompletionRequest>(), abort.Token))
            .Returns(Task.FromCanceled<ChatSpendEstimate>(abort.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => admission.ReserveAsync(
            new ChatCompletionRequest { Model = "model", Messages = [] }, 42,
            _context.GetOrCreateRequestAccountingContext(), abort.Token));

        _reservations.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ShadowDoesNotTreatUnexpectedStartFaultAsStorageOutageAsync()
    {
        var admission = new ChatSpendAdmission(_estimator.Object, _reservations.Object,
            new BillingAdmissionOptions { Mode = BillingAdmissionMode.Shadow }, NullLogger.Instance);
        var accounting = _context.GetOrCreateRequestAccountingContext();
        accounting.RecordReservation(0.25m);
        _reservations.Setup(x => x.MarkInvocationStartedAsync(42, _requestId))
            .ThrowsAsync(new InvalidOperationException("Missing runtime store"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => admission.MarkInvocationStartedAsync(42, accounting));

        Assert.Equal(new SpendReservationEvidence(0.25m, false, false), accounting.Snapshot().Reservation);
        Assert.False(accounting.Snapshot().IsIndeterminate);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EnforcedStartFailurePreservesEndpointTimingAndReturnsJsonBeforeStreamingAsync(bool responses, bool stream)
    {
        _reservations.Setup(x => x.MarkInvocationStartedAsync(42, _requestId)).ReturnsAsync(false);

        var result = await InvokeAsync(responses, BillingAdmissionMode.Enforce, stream);

        AssertError(result, 503, "billing_unavailable");
        Assert.Equal(0, _context.Response.Body.Length);
        Assert.Equal(new SpendReservationEvidence(0.25m, false, false), _context.GetRequestAccountingSnapshot().Reservation);
        // Chat marks start through the provider observer after routing. Responses marks before its executor.
        _factory.Verify(x => x.GetClientForChatAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()),
            responses ? Times.Never() : Times.Once());
        _client.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ShadowContinuesAndMarksOnlyUnconfirmedStartsIndeterminateAsync(bool responses, bool reserved)
    {
        if (!reserved)
            _reservations.Setup(x => x.ReserveAsync(42, _requestId, 0.25m))
                .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.InsufficientBalance, 0.25m));
        _reservations.Setup(x => x.MarkInvocationStartedAsync(42, _requestId)).ThrowsAsync(new TimeoutException());

        await InvokeAsync(responses, BillingAdmissionMode.Shadow);

        Assert.Single(_client.Invocations);
        var snapshot = _context.GetRequestAccountingSnapshot();
        Assert.Equal(reserved, snapshot.IsIndeterminate);
        Assert.Equal(reserved ? new SpendReservationEvidence(0.25m, true, false) : null, snapshot.Reservation);
        _reservations.Verify(x => x.MarkInvocationStartedAsync(42, _requestId), reserved ? Times.Once() : Times.Never());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectDuringProviderStreamRetainsStartedReservationAsync(bool responses)
    {
        using var abort = new CancellationTokenSource();
        _context.RequestAborted = abort.Token;
        _client.Setup(x => x.StreamChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Callback(() => abort.Cancel()).Throws(new OperationCanceledException(abort.Token));

        await InvokeAsync(responses, BillingAdmissionMode.Enforce, stream: true);

        var snapshot = _context.GetRequestAccountingSnapshot();
        Assert.Equal(StreamTransportOutcome.ClientDisconnected, snapshot.Transport.Outcome);
        Assert.True(snapshot.IsIndeterminate);
        Assert.Equal(new SpendReservationEvidence(0.25m, true, false), snapshot.Reservation);
        _reservations.Verify(x => x.ReserveAsync(42, _requestId, 0.25m), Times.Once);
        _reservations.Verify(x => x.MarkInvocationStartedAsync(42, _requestId), Times.Once);
        _reservations.VerifyNoOtherCalls();
    }

    private Task<IResult> InvokeAsync(bool responses, BillingAdmissionMode mode, bool stream = false)
    {
        var conduit = new Conduit(_factory.Object, NullLogger<Conduit>.Instance);
        var mappings = _mappings.Object;
        var usage = Mock.Of<IUsageEstimationService>();
        var accessor = new HttpContextAccessor { HttpContext = _context };
        var options = Options.Create(new BillingAdmissionOptions { Mode = mode });
        if (responses)
            return new ResponsesEndpoints(new ResponsesChatExecutor(conduit), mappings, usage, GatewayJsonOptions.Create(),
                accessor, NullLogger<ResponsesEndpoints>.Instance, _estimator.Object, _reservations.Object, options)
                .CreateResponse(new CreateResponseRequest
                {
                    Model = "model", Input = JsonSerializer.SerializeToElement("hello"), Stream = stream, Store = false
                }, _context.RequestAborted);

        return new ChatEndpoints(conduit, _logger.Object, mappings, GatewayJsonOptions.Create(),
            Mock.Of<IEventPublisher>(), Mock.Of<IGlobalSettingsCacheService>(), usage,
            chatSpendEstimator: _estimator.Object, spendReservationService: _reservations.Object,
            billingAdmissionOptions: options, httpContextAccessor: accessor)
            .CreateChatCompletion(new ChatCompletionRequest
            {
                Model = "model", Messages = [new Message { Role = MessageRole.User, Content = "hello" }], Stream = stream
            }, _context.RequestAborted);
    }

    private void AssertError(IResult result, int status, string code)
    {
        Assert.Equal(_requestId, _context.Response.Headers["x-request-id"].ToString());
        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var error = Assert.IsType<OpenAIErrorResponse>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value).Error;
        Assert.Equal("billing_error", error.Type);
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("internal pricing failure", error.Message);
    }
}
