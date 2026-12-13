using System.Runtime.CompilerServices;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Configuration;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public class ChatContextRoutingTests
{
    public static IEnumerable<object[]> BillingCases()
    {
        foreach (var path in new[] { "/v1/chat/completions", "/v1/conduit/chat/completions" })
        foreach (var streaming in new[] { false, true })
        foreach (var replacement in new[] { "built-in", "custom" })
            yield return [path, streaming, replacement];
    }

    [Theory]
    [MemberData(nameof(BillingCases))]
    public async Task ReplacedRequest_BillsAndLogsSelectedRoute(string path, bool streaming, string replacement)
    {
        var request = Request(streaming);
        var usage = new Usage { PromptTokens = 10, CompletionTokens = 5, TotalTokens = 15 };
        var (context, log, modelCosts, reservations) = await RunBilledChatAsync(path, request, usage, Mappings(), replacement);

        Assert.Equal(0.001m, log.Cost);
        reservations.Verify(service => service.SettleAsync(42, It.IsAny<string>(), log.Cost, It.IsAny<DateTime?>()), Times.Once);
        Assert.Equal(2, log.ProviderId);
        Assert.Equal(23, context.Items[HttpContextKeys.ModelCostId]);
        Assert.True(request.RoutingAffinityUsed);
        Assert.Equal("selected-route", request.RoutingDecisionReason);
        Assert.Equal(2, request.RoutingFailoverCount);
        modelCosts.Verify(service => service.GetCostByIdAsync(23, It.IsAny<CancellationToken>()), Times.Once);
    }

    public static IEnumerable<object[]> FailoverCases()
    {
        foreach (var path in new[] { "/v1/chat/completions", "/v1/conduit/chat/completions" })
        foreach (var streaming in new[] { false, true })
        foreach (var scenario in new[] { "missing-mapping", "lookup-error", "untrusted", "missing-report", "trusted-report" })
            yield return [path, streaming, scenario];
    }

    [Theory]
    [MemberData(nameof(FailoverCases))]
    public async Task FailoverWithoutSelectedPrice_NeverBillsAliasOrInheritsItsTrust(
        string path, bool streaming, string scenario)
    {
        var mappings = Mappings(trustAlias: true);
        var trusted = scenario is "missing-report" or "trusted-report";
        var selected = mappings.Setup(service => service.GetMappingByIdAsync(23));
        if (scenario == "lookup-error")
            selected.ThrowsAsync(new InvalidOperationException("Selected route unavailable"));
        else
            selected.ReturnsAsync(scenario == "missing-mapping" ? null : new ModelProviderMapping
            {
                Id = 23, ProviderId = 2,
                Provider = new Provider { Id = 2, ProviderType = ProviderType.OpenRouter,
                    TrustProviderReportedCosts = trusted, ProviderCostMarkupMultiplier = 2m },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = null }
            });

        var usage = new Usage { PromptTokens = 10, CompletionTokens = 5, TotalTokens = 15,
            ProviderReportedCostUsd = scenario == "missing-report" ? null : 0.01m };
        var (context, log, modelCosts, reservations) = await RunBilledChatAsync(
            path, Request(streaming), usage, mappings, "custom", failover: true);

        var snapshot = context.GetRequestAccountingSnapshot()!;
        Assert.True(snapshot.Reservation!.InvocationStarted);
        Assert.False(context.Items.ContainsKey(HttpContextKeys.ModelCostId));
        modelCosts.VerifyNoOtherCalls();
        if (scenario is "missing-mapping" or "lookup-error")
        {
            Assert.Null(log.ProviderId);
            Assert.Null(log.ProviderType);
        }
        else
        {
            Assert.Equal(2, log.ProviderId);
            Assert.Equal("OpenRouter", log.ProviderType);
        }
        if (!trusted)
            Assert.False(context.Items.ContainsKey(HttpContextKeys.ProviderBillingPolicy));

        if (scenario == "trusted-report")
        {
            Assert.False(snapshot.IsIndeterminate);
            Assert.True(snapshot.Reservation.Closed);
            Assert.Equal(RequestBillingMethod.ProviderReportedCost, log.BillingMethod);
            Assert.Equal(2m, log.ProviderCostMarkupMultiplier);
            Assert.Equal(0.02m, log.Cost);
            reservations.Verify(service => service.SettleAsync(42, snapshot.BillingRequestId, 0.02m, It.IsAny<DateTime?>()), Times.Once);
            return;
        }

        Assert.True(snapshot.IsIndeterminate);
        Assert.False(snapshot.Reservation.Closed);
        Assert.Null(snapshot.ProviderPricing!.Cost);
        Assert.Equal(0m, log.Cost);
        Assert.Null(log.BilledAtUtc);
        Assert.Null(log.ProviderReportedCostUsd);
        Assert.Null(log.ProviderCostMarkupMultiplier);
        reservations.Verify(service => service.RecordKnownIndeterminateSpendAsync(
            42, snapshot.BillingRequestId, 0m, It.IsAny<string>(), It.IsAny<DateTime?>()), Times.Once);
        reservations.Verify(service => service.MarkIndeterminateAsync(
            42, snapshot.BillingRequestId, It.IsAny<string>()), Times.Once);
        reservations.Verify(service => service.SettleAsync(
            It.IsAny<int>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()), Times.Never);
        reservations.Verify(service => service.ReleaseAsync(It.IsAny<int>(), It.IsAny<string>()), Times.Never);
    }

    private static async Task<(HttpContext Context, LogRequestDto Log, Mock<IModelCostService> Costs,
        Mock<ISpendReservationService> Reservations)> RunBilledChatAsync(string path, ChatCompletionRequest request,
        Usage usage, Mock<IModelProviderMappingReader> mappings, string replacement, bool failover = false)
    {
        // The router can change the selected mapping after the invocation has already started.
        void OnInvocation(ChatCompletionRequest active, string? apiKey, CancellationToken token)
        {
            if (!failover) return;
            Assert.Equal(17, active.SelectedMappingId);
            active.SelectedMappingId = 23;
            active.RoutingFailoverCount++;
        }

        var client = new Mock<ILLMClient>();
        client.Setup(service => service.CreateChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Callback<ChatCompletionRequest, string?, CancellationToken>(OnInvocation)
            .ReturnsAsync(new ChatCompletionResponse
            {
                Id = "response", Created = 0, Object = "chat.completion", Model = "routed-model", Usage = usage,
                Choices = [new Choice { Index = 0, FinishReason = FinishReason.Stop,
                    Message = new Message { Role = MessageRole.Assistant, Content = "done" } }]
            });
        client.Setup(service => service.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Callback<ChatCompletionRequest, string?, CancellationToken>(OnInvocation)
            .Returns(Chunks(usage));
        var factory = Factory(client.Object, request, failover ? 17 : 23);
        var conduit = new Conduit(factory.Object, NullLogger<Conduit>.Instance, Manager(replacement),
            mappings.Object, Options.Create(new ContextManagementOptions()));
        var modelCosts = new Mock<IModelCostService>();
        modelCosts.Setup(service => service.GetCostByIdAsync(17, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ModelCost { Id = 17, IsActive = true,
                InputCostPerMillionTokens = 2.5m, OutputCostPerMillionTokens = 10m });
        modelCosts.Setup(service => service.GetCostByIdAsync(23, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ModelCost { Id = 23, IsActive = true,
                InputCostPerMillionTokens = 50m, OutputCostPerMillionTokens = 100m });
        var pricing = new CostCalculationService(modelCosts.Object, NullLogger<CostCalculationService>.Instance);
        var reservations = new Mock<ISpendReservationService>();
        reservations.Setup(service => service.ReserveAsync(42, It.IsAny<string>(), 0.25m))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, 0.25m));
        reservations.Setup(service => service.MarkInvocationStartedAsync(42, It.IsAny<string>())).ReturnsAsync(true);
        reservations.Setup(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()))
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        reservations.Setup(service => service.RecordKnownIndeterminateSpendAsync(
                42, It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<DateTime?>()))
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        using var services = new ServiceCollection().AddLogging()
            .ConfigureHttpJsonOptions(options => GatewayJsonOptions.Configure(options.SerializerOptions))
            .AddSingleton<ISpendReservationService>(reservations.Object).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        GatewayTestRoutes.SetRequest(context, path);
        context.Items[HttpContextKeys.VirtualKeyId] = 42;
        context.Response.Body = new MemoryStream();
        var maximumSpend = new Mock<IChatSpendEstimator>();
        maximumSpend.Setup(service => service.EstimateMaximumCostAsync(
                It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 0.25m, 10, 128, null));
        var endpoint = new ChatEndpoints(conduit, NullLogger<ChatEndpoints>.Instance, mappings.Object,
            GatewayJsonOptions.Create(), Mock.Of<IEventPublisher>(), Mock.Of<IGlobalSettingsCacheService>(),
            Mock.Of<IUsageEstimationService>(), chatSpendEstimator: maximumSpend.Object,
            spendReservationService: reservations.Object,
            billingAdmissionOptions: Options.Create(new BillingAdmissionOptions { Mode = BillingAdmissionMode.Enforce }),
            httpContextAccessor: new HttpContextAccessor { HttpContext = context }, costCalculationService: pricing);
        var logs = new List<LogRequestDto>();
        var writer = new Mock<IRequestLogRuntimeWriter>();
        writer.Setup(service => service.LogRequestAsync(It.IsAny<LogRequestDto>()))
            .Callback<LogRequestDto>(logs.Add).Returns(Task.CompletedTask);
        var middleware = new UsageTrackingMiddleware(async ctx =>
        {
            var result = await endpoint.CreateChatCompletion(request);
            await result.ExecuteAsync(ctx);
        }, NullLogger<UsageTrackingMiddleware>.Instance);

        var batchSpend = new Mock<IBatchSpendUpdateService>();
        var virtualKeys = new Mock<IVirtualKeyRuntimeService>();
        await middleware.InvokeAsync(context, pricing, batchSpend.Object, writer.Object,
            virtualKeys.Object, Mock.Of<IBillingAuditService>(), Mock.Of<IToolCostCalculationService>());

        Assert.Equal(200, context.Response.StatusCode);
        var log = Assert.Single(logs);
        Assert.Equal(usage.PromptTokens, log.InputTokens);
        Assert.Equal(usage.CompletionTokens, log.OutputTokens);
        Assert.Equal(23, log.ModelProviderMappingId);
        Assert.Equal(23, request.SelectedMappingId);
        Assert.Equal(2, request.Messages.Count);
        Assert.Equal(new[] { 1 }, context.GetRequestAccountingSnapshot()!.ProviderInvocations);
        Assert.Same(usage, Assert.Single(context.GetRequestAccountingSnapshot()!.ProviderCalls).Usage);
        Assert.Null(request.ProviderInvocationStarting);
        Assert.Null(request.ProviderRouteSelected);
        Assert.Null(request.ProviderInvocationCompleted);
        Assert.Null(request.FunctionExecutionCompleted);
        Assert.Null(request.ProviderStreamUsageObserved);
        Assert.Null(request.ProviderStreamCompleted);
        if (request.Stream == true)
            Assert.Equal(new[] { 1 }, context.GetRequestAccountingSnapshot()!.CompletedStreamingProviderInvocations);
        modelCosts.Verify(service => service.GetCostByIdAsync(17, It.IsAny<CancellationToken>()), Times.Never);
        batchSpend.VerifyNoOtherCalls();
        virtualKeys.VerifyNoOtherCalls();
        return (context, log, modelCosts, reservations);
    }

    [Fact]
    public async Task BuiltInTrimming_PreservesRuntimeInputsForDirectContextManagerCall()
    {
        var request = Request(false);
        request.ProviderInvocationStarting = (_, _) => Task.CompletedTask;
        request.ProviderRouteSelected = _ => { };
        request.ProviderInvocationCompleted = (_, _, _) => { };
        request.FunctionExecutionCompleted = _ => { };
        request.ProviderStreamUsageObserved = (_, _, _) => { };
        request.ProviderStreamCompleted = _ => { };
        var managed = await Manager("built-in").ManageContextAsync(request, 100);

        Assert.NotSame(request, managed);
        Assert.Single(managed.Messages);
        AssertRuntimeInputs(request, managed);
        Assert.Equal(2, request.Messages.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Replacement_CopiesRoutingBackAfterProviderFailureOrCancellation(bool streaming, bool cancelled)
    {
        var request = Request(streaming);
        using var cancellation = new CancellationTokenSource();
        if (cancelled) cancellation.Cancel();
        var failure = cancelled ? (Exception)new OperationCanceledException(cancellation.Token)
            : new LLMCommunicationException("provider failed before output");
        var client = new Mock<ILLMClient>();
        client.Setup(service => service.CreateChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        client.Setup(service => service.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>())).Returns(FailedChunks(failure));
        var conduit = new Conduit(Factory(client.Object, request).Object, NullLogger<Conduit>.Instance,
            Manager("custom"), Mappings().Object, Options.Create(new ContextManagementOptions()));

        async Task Execute()
        {
            if (streaming)
                await foreach (var _ in conduit.StreamChatCompletionAsync(request, cancellationToken: cancellation.Token)) { }
            else
                await conduit.CreateChatCompletionAsync(request, cancellationToken: cancellation.Token);
        }
        var actualFailure = await Assert.ThrowsAnyAsync<Exception>(Execute);
        if (cancelled)
        {
            Assert.IsAssignableFrom<OperationCanceledException>(actualFailure);
            client.Verify(service => service.CreateChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()), Times.Never());
            if (streaming)
                client.Verify(service => service.StreamChatCompletionAsync(
                    It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()), Times.Never());
        }
        else Assert.Same(failure, actualFailure);
        Assert.Equal(23, request.SelectedMappingId);
        Assert.True(request.RoutingAffinityUsed);
        Assert.Equal("selected-route", request.RoutingDecisionReason);
        Assert.Equal(2, request.RoutingFailoverCount);
        Assert.Equal(2, request.Messages.Count);
    }

    [Fact]
    public async Task StreamDisposal_CopiesProviderFinalRoutingStateBackToOriginal()
    {
        var request = Request(true);
        var client = new Mock<ILLMClient>();
        client.Setup(service => service.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Returns((ChatCompletionRequest active, string? _, CancellationToken token) => DisposeChunks(active, token));
        var conduit = new Conduit(Factory(client.Object, request).Object, NullLogger<Conduit>.Instance,
            Manager("custom"), Mappings().Object, Options.Create(new ContextManagementOptions()));
        var enumerator = conduit.StreamChatCompletionAsync(request).GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(23, request.SelectedMappingId);
        Assert.Equal(2, request.RoutingFailoverCount);

        await enumerator.DisposeAsync();

        Assert.Equal("disposed", request.RoutingDecisionReason);
        Assert.Equal(3, request.RoutingFailoverCount);
        Assert.Equal(2, request.Messages.Count);
    }

    private static ChatCompletionRequest Request(bool streaming) => new()
    {
        Model = "routed-model", Stream = streaming,
        Messages = [new Message { Role = MessageRole.User, Content = "old" },
            new Message { Role = MessageRole.User, Content = "current" }],
        PromptCachingIntent = new PromptCachingIntent { Strategy = PromptCachingStrategy.Automatic,
            PromptCacheKey = "resolved-key" },
        RoutingAffinityKey = "opaque-affinity", SelectedMappingId = 9,
        RoutingDecisionReason = "initial", RoutingFailoverCount = 1
    };

    private static void AssertRuntimeInputs(ChatCompletionRequest original, ChatCompletionRequest active)
    {
        Assert.Same(original.PromptCachingIntent, active.PromptCachingIntent);
        Assert.Equal(original.RoutingAffinityKey, active.RoutingAffinityKey);
        Assert.Equal(original.SelectedMappingId, active.SelectedMappingId);
        Assert.Equal(original.RoutingAffinityUsed, active.RoutingAffinityUsed);
        Assert.Equal(original.RoutingDecisionReason, active.RoutingDecisionReason);
        Assert.Equal(original.RoutingFailoverCount, active.RoutingFailoverCount);
        Assert.Same(original.ProviderInvocationStarting, active.ProviderInvocationStarting);
        Assert.Same(original.ProviderRouteSelected, active.ProviderRouteSelected);
        Assert.Same(original.ProviderInvocationCompleted, active.ProviderInvocationCompleted);
        Assert.Same(original.FunctionExecutionCompleted, active.FunctionExecutionCompleted);
        Assert.Same(original.ProviderStreamUsageObserved, active.ProviderStreamUsageObserved);
        Assert.Same(original.ProviderStreamCompleted, active.ProviderStreamCompleted);
    }

    private static Mock<ILLMClientFactory> Factory(ILLMClient client, ChatCompletionRequest original, int initialMappingId = 23)
    {
        var factory = new Mock<ILLMClientFactory>();
        factory.Setup(service => service.GetClientForChatAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ChatCompletionRequest, CancellationToken>((active, _) =>
            {
                Assert.NotSame(original, active);
                Assert.Single(active.Messages);
                AssertRuntimeInputs(original, active);
                active.SelectedMappingId = initialMappingId;
                active.RoutingAffinityUsed = true;
                active.RoutingDecisionReason = "selected-route";
                active.RoutingFailoverCount = 2;
            }).ReturnsAsync(client);
        return factory;
    }

    private static Mock<IModelProviderMappingReader> Mappings(bool trustAlias = false)
    {
        var mappings = new Mock<IModelProviderMappingReader>();
        mappings.Setup(service => service.GetMappingByModelAliasAsync("routed-model"))
            .ReturnsAsync(new ModelProviderMapping { Id = 17, ProviderId = 1,
                Provider = new Provider { Id = 1, ProviderType = ProviderType.OpenAI,
                    TrustProviderReportedCosts = trustAlias, ProviderCostMarkupMultiplier = 7m },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 17, MaxInputTokens = 100 } });
        mappings.Setup(service => service.GetMappingByIdAsync(23))
            .ReturnsAsync(new ModelProviderMapping { Id = 23, ProviderId = 2,
                Provider = new Provider { Id = 2, ProviderType = ProviderType.OpenAI },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 23 } });
        return mappings;
    }

    private static IContextManager Manager(string replacement)
    {
        if (replacement == "built-in")
        {
            var counter = new Mock<ITokenCounter>();
            counter.Setup(service => service.EstimateTokenCountAsync("routed-model", It.IsAny<List<Message>>(), null))
                .ReturnsAsync((string _, List<Message> messages, IReadOnlyList<Tool>? _) =>
                    new TokenCount(messages.Count * 100, TokenCountFidelity.Exact));
            return new ContextManager(counter.Object, NullLogger<ContextManager>.Instance);
        }
        var manager = new Mock<IContextManager>();
        manager.Setup(service => service.ManageContextAsync(It.IsAny<ChatCompletionRequest>(), 100))
            .ReturnsAsync((ChatCompletionRequest request, int? _) => new ChatCompletionRequest
            { Model = request.Model, Messages = request.Messages.TakeLast(1).ToList(), Stream = request.Stream });
        return manager.Object;
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> Chunks(Usage usage)
    {
        await Task.Yield();
        yield return new ChatCompletionChunk { Id = "chunk", Created = 0, Model = "routed-model", Usage = usage,
            Choices = [new StreamingChoice { Index = 0, FinishReason = FinishReason.Stop,
                Delta = new DeltaContent { Content = "done" } }] };
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> FailedChunks(Exception failure)
    {
        await Task.Yield();
        throw failure;
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> DisposeChunks(ChatCompletionRequest request,
        [EnumeratorCancellation] CancellationToken token)
    {
        try
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return new ChatCompletionChunk { Id = "chunk", Created = 0, Model = request.Model, Choices = [] };
        }
        finally
        {
            request.RoutingDecisionReason = "disposed";
            request.RoutingFailoverCount = 3;
        }
    }
}
