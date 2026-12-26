using System.Text.Json;
using System.Net;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Utilities;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers;
using ConduitLLM.Tests.TestInfrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public class ChatAgenticCostSummaryTests
{
    public static IEnumerable<object[]> Scenarios()
    {
        string[] bothTransports =
        [
            "success", "subscriber", "failed-function", "forced-final", "fallback", "tiered", "markup", "zero",
            "hosted-tools", "tool-pricing-failure", "pricing-failure", "partial-provider",
            "provider-failure-hosted-tools", "partial-hosted-tools", "missing-second", "missing-first",
            "all-missing", "failed-provider", "throw-provider", "fallback-missing", "forced-final-missing",
            "cancel-after-functions", "single-estimate", "route-unavailable", "failed-provider-route-unavailable",
            "provider-switch", "provider-switch-unavailable"
        ];
        string[] streamingOnly =
        [
            "repeated-stream-usage", "same-call-interrupted", "repeated-hosted-stream", "interrupted-hosted-stream"
        ];

        foreach (var path in new[] { "/v1/chat/completions", "/v1/conduit/chat/completions" })
        {
            foreach (var scenario in bothTransports)
            {
                yield return [path, scenario, false];
                yield return [path, scenario, true];
            }

            yield return [path, "fallback-limit-gap", false];
            foreach (var scenario in streamingOnly)
                yield return [path, scenario, true];
        }
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public Task Serialized_summary_matches_settlement_without_repricing(string path, string scenario, bool streaming) =>
        VerifySummaryAsync(path, scenario, streaming, runtime: false);

    [Theory]
    [InlineData("/v1/chat/completions", "success")]
    [InlineData("/v1/conduit/chat/completions", "success")]
    [InlineData("/v1/chat/completions", "hosted-tools")]
    [InlineData("/v1/conduit/chat/completions", "hosted-tools")]
    [InlineData("/v1/chat/completions", "tool-pricing-failure")]
    [InlineData("/v1/conduit/chat/completions", "tool-pricing-failure")]
    [InlineData("/v1/chat/completions", "pricing-failure")]
    [InlineData("/v1/conduit/chat/completions", "pricing-failure")]
    [InlineData("/v1/chat/completions", "partial-provider")]
    [InlineData("/v1/conduit/chat/completions", "partial-provider")]
    [InlineData("/v1/chat/completions", "partial-hosted-tools")]
    [InlineData("/v1/conduit/chat/completions", "partial-hosted-tools")]
    public Task Runtime_factory_summary_matches_settlement_without_repricing(string path, string scenario) =>
        VerifySummaryAsync(path, scenario, streaming: false, runtime: true);

    private const int PrimaryMappingId = 31_001;
    private const int BackupMappingId = 31_002;

    [Theory]
    [InlineData("/v1/chat/completions", false)]
    [InlineData("/v1/chat/completions", true)]
    [InlineData("/v1/conduit/chat/completions", false)]
    [InlineData("/v1/conduit/chat/completions", true)]
    public async Task Second_call_fails_over_without_repricing_the_first_call(string path, bool streaming)
    {
        try
        {
            // The first provider bills $0.01 × 2. The second charges $0.000150 by token count.
            await VerifySummaryAsync(path, "markup", streaming, runtime: true, failover: true);
        }
        finally
        {
            RouteCircuitRegistry.Success(PrimaryMappingId);
            RouteCircuitRegistry.Success(BackupMappingId);
        }
    }

    private static async Task VerifySummaryAsync(string path, string scenario, bool streaming, bool runtime, bool failover = false)
    {
        var missingCases = scenario is "missing-second" or "missing-first" or "all-missing" or "failed-provider" or
            "throw-provider" or "fallback-missing" or "forced-final-missing" or "fallback-limit-gap" or "failed-provider-route-unavailable" or
            "same-call-interrupted" or "interrupted-hosted-stream";
        var routeUnavailable = scenario is "route-unavailable" or "failed-provider-route-unavailable";
        var incompletePricing = missingCases || routeUnavailable;
        var singleCall = scenario is "single-estimate" or "repeated-stream-usage" or "same-call-interrupted" or "repeated-hosted-stream" or "interrupted-hosted-stream";
        var observerCase = missingCases || routeUnavailable || singleCall || scenario == "cancel-after-functions";
        var fallback = scenario.StartsWith("fallback", StringComparison.Ordinal);
        var pricingFailure = scenario is "pricing-failure" or "partial-provider" or "provider-failure-hosted-tools";
        var toolPricingFailure = scenario is "tool-pricing-failure" or "partial-hosted-tools";
        var switchesProvider = scenario is "provider-switch" or "provider-switch-unavailable";
        using var toolDatabase = switchesProvider || scenario is "hosted-tools" or "tool-pricing-failure" or "partial-hosted-tools" or "provider-failure-hosted-tools" or
            "repeated-hosted-stream" or "interrupted-hosted-stream"
            ? new SqliteTestDatabase() : null;
        IToolCostCalculationService toolPricing = Mock.Of<IToolCostCalculationService>();
        if (toolDatabase is not null)
        {
            if (scenario != "tool-pricing-failure")
            {
                await using var seed = toolDatabase.CreateContext();
                seed.ProviderTools.Add(new ProviderTool
                {
                    Provider = ProviderType.OpenAI, ToolName = "browser_search",
                    BillingUnit = "requests", CostPerUnit = 0.03m, IsActive = true
                });
                if (switchesProvider)
                    seed.ProviderTools.Add(new ProviderTool
                    {
                        Provider = ProviderType.OpenRouter, ToolName = "browser_search",
                        BillingUnit = "requests", CostPerUnit = 0.02m, IsActive = true
                    });
                await seed.SaveChangesAsync();
            }
            toolPricing = new ToolCostCalculationService(toolDatabase.CreateDbContextFactory(),
                NullLogger<ToolCostCalculationService>.Instance);
        }
        var functionCost = fallback || singleCall ? 0m : 0.05m;
        var firstUsage = new Usage { PromptTokens = 10, CompletionTokens = 5, TotalTokens = 15,
            ProviderReportedCostUsd = scenario is "markup" or "partial-provider" ? 0.01m : scenario == "zero" ? 0m : null };
        decimal? secondReport = failover ? 0.09m : scenario == "zero" ? 0m : null;
        var secondUsage = new Usage { PromptTokens = 20, CompletionTokens = 10, TotalTokens = 30,
            ProviderReportedCostUsd = secondReport };
        if (observerCase || switchesProvider)
        {
            firstUsage.ProviderReportedCostUsd = 0.01m;
            secondUsage.ProviderReportedCostUsd = 0.015m;
        }
        using var cancellation = new CancellationTokenSource();
        var client = new Mock<ILLMClient>();
        client.SetupSequence(service => service.CreateChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response(firstUsage, toolCall: true))
            .ReturnsAsync(Response(secondUsage, toolCall: false, hostedTool: toolDatabase is not null,
                partialHostedTool: scenario == "partial-hosted-tools"));
        if (observerCase)
        {
            var calls = 0;
            client.Setup(service => service.CreateChatCompletionAsync(
                    It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    calls++;
                    if (calls == 2 && scenario.StartsWith("failed-provider", StringComparison.Ordinal))
                        throw new LLMCommunicationException("later provider unavailable", HttpStatusCode.ServiceUnavailable, null);
                    if (calls == 2 && scenario == "throw-provider")
                        throw new InvalidOperationException("later provider exploded");
                    var missing = scenario switch
                    {
                        "all-missing" => true,
                        "missing-first" or "single-estimate" => calls == 1,
                        "missing-second" or "fallback-missing" or "forced-final-missing" => calls == 2,
                        "fallback-limit-gap" => calls == 3,
                        _ => false
                    };
                    return Response(missing ? null : calls == 1 ? firstUsage : secondUsage,
                        toolCall: scenario != "single-estimate" && (calls == 1 || scenario == "fallback-limit-gap" && calls == 2),
                        hostedTool: routeUnavailable && calls == 1);
                });
        }
        client.SetupSequence(service => service.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Returns(StreamingResponse(firstUsage, toolCall: true))
            .Returns(StreamingResponse(secondUsage, toolCall: false, hostedTool: toolDatabase is not null,
                partialHostedTool: scenario == "partial-hosted-tools"));
        if (observerCase && streaming)
        {
            var calls = 0;
            client.Setup(service => service.StreamChatCompletionAsync(
                    It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    calls++;
                    if (calls == 2 && scenario.StartsWith("failed-provider", StringComparison.Ordinal))
                        return InterruptedStreamingResponse(new LLMCommunicationException("later provider unavailable", HttpStatusCode.ServiceUnavailable, null));
                    if (calls == 2 && scenario == "throw-provider")
                        return InterruptedStreamingResponse(new InvalidOperationException("later provider exploded"));
                    if (scenario is "same-call-interrupted" or "interrupted-hosted-stream")
                        return InterruptedStreamingResponse(new InvalidOperationException("unmeasured tail"), firstUsage,
                            hosted: scenario == "interrupted-hosted-stream");
                    if (scenario is "repeated-stream-usage" or "repeated-hosted-stream")
                        return RevisedStreamingResponse(firstUsage, secondUsage, hosted: scenario == "repeated-hosted-stream");
                    var missing = scenario == "all-missing" || (calls == 1 && scenario is "missing-first" or "single-estimate") ||
                        (calls == 2 && scenario is "missing-second" or "fallback-missing" or "forced-final-missing");
                    return StreamingResponse(missing ? null : calls == 1 ? firstUsage : secondUsage,
                        toolCall: !singleCall && calls == 1, hostedTool: routeUnavailable && calls == 1);
                });
        }
        var factory = new Mock<ILLMClientFactory>();
        if (failover)
            ConfigureSecondCallFailover(factory, client, firstUsage, secondUsage);
        else
            factory.Setup(service => service.GetClientForChatAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ChatCompletionRequest, CancellationToken>((request, _) => request.SelectedMappingId = 23)
            .ReturnsAsync(client.Object);
        var discovery = new Mock<IFunctionDiscoveryService>();
        discovery.Setup(service => service.GetToolsForFunctionConfigurationsAsync(
            It.IsAny<List<int>>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        discovery.Setup(service => service.GetFunctionNameToIdMappingAsync(
            It.IsAny<List<int>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(fallback ? [] : new Dictionary<string, FunctionRoute> { ["lookup"] = new(1) });
        var executionId = Guid.NewGuid();
        var orchestration = new Mock<IAgenticOrchestrationService>();
        orchestration.Setup(service => service.ExecuteToolCallsAsync(
            It.IsAny<List<ToolCall>>(), 42, It.IsAny<Dictionary<string, FunctionRoute>>(),
            It.IsAny<string>(), It.IsAny<Guid>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgenticExecutionResult
            {
                AllSucceeded = scenario != "failed-function", TotalFunctionCost = functionCost,
                FunctionCallSummaries = [new FunctionCallSummary
                {
                    Iteration = 1, FunctionName = "lookup", ToolCallId = "call-1", Cost = functionCost,
                    Success = scenario != "failed-function", FunctionExecutionId = executionId,
                    ErrorMessage = scenario == "failed-function" ? "failed after incurring cost" : null
                }],
                ToolResultMessages = [new Message { Role = MessageRole.Tool, ToolCallId = "call-1", Content = "result" }]
            });
        if (scenario == "cancel-after-functions")
            orchestration.Setup(service => service.ExecuteToolCallsAsync(
                    It.IsAny<List<ToolCall>>(), 42, It.IsAny<Dictionary<string, FunctionRoute>>(),
                    It.IsAny<string>(), It.IsAny<Guid>(), 1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    cancellation.Cancel();
                    return new AgenticExecutionResult
                    {
                        AllSucceeded = true, TotalFunctionCost = functionCost,
                        FunctionCallSummaries = [new FunctionCallSummary { Iteration = 1, FunctionName = "lookup",
                            ToolCallId = "call-1", Cost = functionCost, Success = true, FunctionExecutionId = executionId }]
                    };
                });
        var provider = new Provider { ProviderType = ProviderType.OpenAI,
            TrustProviderReportedCosts = !failover && (observerCase || scenario is "markup" or "zero" or "partial-provider"),
            ProviderCostMarkupMultiplier = 2m };
        var mappings = new Mock<IModelProviderMappingReader>();
        mappings.Setup(service => service.GetMappingByModelAliasAsync("test-model"))
            .ReturnsAsync(new ModelProviderMapping { ProviderId = 1, Provider = provider,
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 17 } });
        mappings.Setup(service => service.GetMappingByIdAsync(23))
            .ReturnsAsync(new ModelProviderMapping { Id = 23, ProviderId = 1, Provider = provider,
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 23 } });
        if (routeUnavailable)
            mappings.Setup(service => service.GetMappingByIdAsync(23))
                .ThrowsAsync(new InvalidOperationException("selected mapping lookup is unavailable"));
        if (switchesProvider)
            ConfigureProviderSwitch(client, mappings, firstUsage, secondUsage, scenario == "provider-switch-unavailable");
        var modelCost = new ModelCost
        {
            Id = 23, IsActive = true, InputCostPerMillionTokens = 2.50m, OutputCostPerMillionTokens = 10m,
            PricingModel = scenario == "tiered" ? PricingModel.TieredTokens : PricingModel.Standard,
            PricingConfiguration = scenario == "tiered"
                ? "{\"tiers\":[{\"maxContext\":10,\"inputCost\":2.5,\"outputCost\":10},{\"maxContext\":20,\"inputCost\":5,\"outputCost\":20}]}"
                : null
        };
        var modelCosts = new Mock<IModelCostService>();
        var lookup = modelCosts.Setup(service => service.GetCostByIdAsync(23, It.IsAny<CancellationToken>()));
        if (pricingFailure) lookup.ThrowsAsync(new InvalidOperationException("pricing is unavailable"));
        else lookup.ReturnsAsync(modelCost);
        var pricing = new CostCalculationService(modelCosts.Object, NullLogger<CostCalculationService>.Instance);
        var reservations = new Mock<ISpendReservationService>();
        var factor = scenario == "subscriber" ? 0.90m : 1m;
        reservations.Setup(service => service.ReserveAsync(42, It.IsAny<string>(), 0.25m * factor))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, 0.25m * factor));
        reservations.Setup(service => service.MarkInvocationStartedAsync(42, It.IsAny<string>())).ReturnsAsync(true);
        decimal? settledCost = null;
        decimal? knownCost = null;
        reservations.Setup(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()))
            .Callback<int, string, decimal, DateTime?>((_, _, cost, _) => settledCost = cost)
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        reservations.Setup(service => service.RecordKnownIndeterminateSpendAsync(42, It.IsAny<string>(),
                It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<DateTime?>()))
            .Callback<int, string, decimal, string, DateTime?>((_, _, cost, _, _) => knownCost = cost)
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        using var services = new ServiceCollection().AddLogging()
            .ConfigureHttpJsonOptions(options => GatewayJsonOptions.Configure(options.SerializerOptions))
            .AddSingleton<ISpendReservationService>(reservations.Object)
            .AddSingleton(GatewayEndpointTestHost.FunctionEntitlements(42, "1")).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.RequestAborted = cancellation.Token;
        GatewayTestRoutes.SetRequest(context, path);
        if (scenario == "subscriber") context.Features.Set(new SubscriptionTierPolicy("PRO", 10, 300));
        context.Response.Body = new MemoryStream();
        context.Items["VirtualKeyId"] = 42;
        var maximumSpend = new Mock<IChatSpendEstimator>();
        maximumSpend.Setup(service => service.EstimateMaximumCostAsync(
            It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 0.25m, 10, 128, null));
        IReadOnlyList<FunctionConfiguration> configurations =
            [new FunctionConfiguration { Id = 1, ConfigurationName = "lookup", IsEnabled = true }];
        var configs = new Mock<IFunctionConfigurationRepository>(MockBehavior.Strict);
        configs.Setup(service => service.GetByIdsAsync(It.IsAny<List<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(configurations.ToList());
        var configurationStore = new Mock<IFunctionExecutionConfigurationStore>(MockBehavior.Strict);
        configurationStore.Setup(service => service.GetConfigurationsAsync(It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(configurations);
        var settings = new Mock<IGlobalSettingsCacheService>();
        settings.Setup(service => service.GetMinAgenticIterationsAsync()).ReturnsAsync(1);
        settings.Setup(service => service.GetMaxAgenticIterationsAsync()).ReturnsAsync(5);
        var estimation = new Mock<IUsageEstimationService>();
        estimation.Setup(service => service.EstimateUsageFromStreamingResponseAsync(
                It.IsAny<string>(), It.IsAny<List<Message>>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<Tool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Usage { PromptTokens = 10, CompletionTokens = 5, TotalTokens = 15 });
        var conduit = new Conduit(factory.Object, NullLogger<Conduit>.Instance,
            functionDiscoveryService: discovery.Object, agenticOrchestrationService: orchestration.Object);
        var billingOptions = Options.Create(new BillingAdmissionOptions { Mode = BillingAdmissionMode.Enforce });
        var accessor = new HttpContextAccessor { HttpContext = context };
        var endpoints = runtime
            ? ChatEndpoints.CreateWithRuntimePersistence(conduit,
                NullLogger<ChatEndpoints>.Instance, mappings.Object, GatewayJsonOptions.Create(), Mock.Of<IEventPublisher>(),
                settings.Object, estimation.Object, configurationStore.Object,
                chatSpendEstimator: maximumSpend.Object, spendReservationService: reservations.Object,
                billingAdmissionOptions: billingOptions, httpContextAccessor: accessor,
                costCalculationService: pricing, toolCostCalculationService: toolPricing)
            : new ChatEndpoints(conduit,
                NullLogger<ChatEndpoints>.Instance, mappings.Object, GatewayJsonOptions.Create(), Mock.Of<IEventPublisher>(),
                settings.Object, estimation.Object, configs.Object,
                chatSpendEstimator: maximumSpend.Object, spendReservationService: reservations.Object,
                billingAdmissionOptions: billingOptions, httpContextAccessor: accessor,
                costCalculationService: pricing, toolCostCalculationService: toolPricing);
        var logs = new List<LogRequestDto>();
        var writer = new Mock<IRequestLogRuntimeWriter>();
        writer.Setup(service => service.LogRequestAsync(It.IsAny<LogRequestDto>()))
            .Callback<LogRequestDto>(logs.Add).Returns(Task.CompletedTask);
        var audits = new List<BillingAuditEvent>();
        var audit = new Mock<IBillingAuditService>();
        audit.Setup(service => service.LogBillingEvent(It.IsAny<BillingAuditEvent>())).Callback<BillingAuditEvent>(audits.Add);
        var middleware = new UsageTrackingMiddleware(async ctx =>
        {
            var result = await endpoints.CreateChatCompletion(new ChatCompletionRequest
            {
                Model = "test-model", Stream = streaming, FunctionConfigurationIds = [1], EnableAgenticMode = true,
                MaxAgenticIterations = scenario is "forced-final" or "forced-final-missing" or "fallback-limit-gap" ? 1 : 5,
                Messages = [new Message { Role = MessageRole.User, Content = "hello" }]
            }, cancellation.Token);
            await result.ExecuteAsync(ctx);
            // Billing must reuse the response's immutable price even if rates subsequently change.
            if (!streaming && !observerCase)
            {
                modelCost.InputCostPerMillionTokens = 999m;
                modelCost.OutputCostPerMillionTokens = 999m;
            }
            if (!streaming && toolDatabase is not null && scenario != "tool-pricing-failure")
            {
                await using var changed = toolDatabase.CreateContext();
                var tool = changed.ProviderTools.Single(item => item.Provider == ProviderType.OpenAI);
                tool.CostPerUnit = 999m;
                await changed.SaveChangesAsync();
            }
        }, NullLogger<UsageTrackingMiddleware>.Instance);
        async Task Invoke() => await middleware.InvokeAsync(context, pricing, Mock.Of<IBatchSpendUpdateService>(), writer.Object,
            Mock.Of<IVirtualKeyRuntimeService>(), audit.Object, toolPricing);
        if (scenario == "throw-provider" && !streaming)
            Assert.Equal("later provider exploded", (await Assert.ThrowsAsync<InvalidOperationException>(Invoke)).Message);
        else if (scenario == "cancel-after-functions" && !streaming)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Invoke);
        else await Invoke();

        if (runtime)
        {
            configurationStore.Verify(service => service.GetConfigurationsAsync(
                It.Is<IReadOnlyList<int>>(ids => ids.SequenceEqual(new[] { 1 })), cancellation.Token), Times.Once());
            Assert.Empty(configs.Invocations);
        }
        else
        {
            configs.Verify(service => service.GetByIdsAsync(
                It.Is<List<int>>(ids => ids.SequenceEqual(new[] { 1 })), cancellation.Token), Times.Once());
            Assert.Empty(configurationStore.Invocations);
        }

        if (switchesProvider)
        {
            await AssertSwitchedProviderPricesAsync(context, streaming, scenario == "provider-switch-unavailable",
                modelCosts, reservations, Assert.Single(logs));
            return;
        }

        if (observerCase)
        {
            var snapshot = context.GetRequestAccountingSnapshot()!;
            var invocationCount = scenario == "fallback-limit-gap" ? 3 : singleCall || scenario == "cancel-after-functions" ? 1 : 2;
            Assert.Equal(Enumerable.Range(1, invocationCount), snapshot.ProviderInvocations);
            Assert.Equal(missingCases, snapshot.HasIncompleteProviderUsage);
            Assert.Equal(incompletePricing, snapshot.IsIndeterminate);
            Assert.Equal(functionCost, snapshot.FunctionExecutionCost);
            var providerCost = scenario switch
            {
                "all-missing" or "route-unavailable" or "failed-provider-route-unavailable" => 0m,
                "missing-first" => 0.03m, "fallback-limit-gap" => 0.05m,
                "single-estimate" => 0.000075m, "repeated-stream-usage" or "repeated-hosted-stream" => 0.03m, _ => 0.02m
            };
            Assert.Equal(providerCost, snapshot.ProviderPricing!.KnownCost);
            if (incompletePricing) Assert.Null(snapshot.ProviderPricing.Cost);
            else Assert.Equal(providerCost, snapshot.ProviderPricing.Cost);
            var hostedCost = scenario switch { "repeated-hosted-stream" => 0.06m, "interrupted-hosted-stream" => 0.03m, _ => 0m };
            Assert.Equal(providerCost + functionCost + hostedCost, incompletePricing ? knownCost : settledCost);
            Assert.Equal(!incompletePricing, snapshot.Reservation!.Closed);
            var log = Assert.Single(logs);
            Assert.Equal(providerCost + functionCost + hostedCost, log.Cost);
            Assert.Equal(23, log.ModelProviderMappingId);
            if (incompletePricing && functionCost > 0m)
            {
                var metadata = FunctionExecutionSerializer.DeserializeFunctionExecutionMetadata(JsonSerializer.Serialize(log.Metadata))!;
                Assert.Null(metadata.CostBreakdown!.LlmCost);
                Assert.Equal(providerCost, metadata.CostBreakdown.KnownLlmCost);
                if (routeUnavailable)
                {
                    Assert.Null(metadata.CostBreakdown.ProviderToolCost);
                    Assert.Single(metadata.ProviderToolUsage!.Tools);
                    Assert.NotNull(snapshot.ProviderToolPricing!.UsageJson);
                    using var hostedJson = JsonDocument.Parse(snapshot.ProviderToolPricing.UsageJson!);
                    Assert.Equal("browser_search", hostedJson.RootElement.GetProperty("tools")[0].GetProperty("tool_name").GetString());
                    Assert.False(context.Items.ContainsKey("ProviderId"));
                }
            }
            estimation.Verify(service => service.EstimateUsageFromStreamingResponseAsync(
                    It.IsAny<string>(), It.IsAny<List<Message>>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<Tool>>(), It.IsAny<CancellationToken>()),
                scenario == "single-estimate" ? Times.Once() : Times.Never());
            if (streaming)
            {
                Assert.Equal(Enumerable.Range(1, invocationCount), snapshot.StreamingProviderInvocations);
                Assert.Equal(missingCases && scenario is "failed-provider" or "throw-provider" or "failed-provider-route-unavailable"
                    ? new[] { 1 } : scenario is "same-call-interrupted" or "interrupted-hosted-stream" ? [] : Enumerable.Range(1, invocationCount),
                    snapshot.CompletedStreamingProviderInvocations);
                if (hostedCost > 0m)
                {
                    Assert.Equal(hostedCost, snapshot.ProviderToolPricing!.KnownCost);
                    Assert.Equal(scenario == "interrupted-hosted-stream", snapshot.HasIncompleteProviderToolUsage);
                    Assert.Equal(scenario == "interrupted-hosted-stream" ? null : (decimal?)hostedCost, snapshot.ProviderToolPricing.Cost);
                    Assert.Equal(scenario == "interrupted-hosted-stream" ? 1 : 2, Assert.Single(snapshot.ProviderToolUsage!.Tools).Count);
                }
                Assert.Equal(200, context.Response.StatusCode);
            }
            else if (scenario is not "throw-provider" and not "cancel-after-functions")
            {
                Assert.Equal(scenario.StartsWith("failed-provider", StringComparison.Ordinal) ? 503 : 200, context.Response.StatusCode);
                context.Response.Body.Position = 0;
                using var responseBody = await JsonDocument.ParseAsync(context.Response.Body);
                if (incompletePricing && !scenario.StartsWith("failed-provider", StringComparison.Ordinal))
                {
                    var summary = responseBody.RootElement.GetProperty("agentic_metrics");
                    Assert.False(summary.TryGetProperty("total_llm_cost", out _));
                    Assert.False(summary.TryGetProperty("total_cost", out _));
                }
            }
            return;
        }

        context.Response.Body.Position = 0;
        using var body = streaming ? null : await JsonDocument.ParseAsync(context.Response.Body);
        var metrics = body?.RootElement.GetProperty("agentic_metrics");
        if (scenario == "subscriber")
        {
            Assert.Equal(functionCost, context.GetRequestAccountingSnapshot()!.FunctionExecutionCost);
            if (streaming && path == "/v1/conduit/chat/completions")
            {
                using var reader = new StreamReader(context.Response.Body, leaveOpen: true);
                Assert.Contains("\"cost\":0.045", await reader.ReadToEndAsync());
            }
        }
        Assert.Equal(200, context.Response.StatusCode);
        if (metrics is { } serializedMetrics)
        {
            Assert.Equal(functionCost * factor, serializedMetrics.GetProperty("total_function_cost").GetDecimal());
            Assert.False(serializedMetrics.TryGetProperty("provider_calls", out _));
        }
        Assert.Equal(2, context.GetRequestAccountingSnapshot()!.ProviderCalls.Count);
        Assert.Null(firstUsage.ProviderCostPolicy);
        Assert.Null(secondUsage.ProviderCostPolicy);
        Assert.Equal(secondReport, secondUsage.ProviderReportedCostUsd);
        if (failover)
        {
            mappings.Verify(service => service.GetMappingByIdAsync(It.IsAny<int>()), Times.Never());
            modelCosts.Verify(service => service.GetCostByIdAsync(29, It.IsAny<CancellationToken>()), Times.Never());
            var log = Assert.Single(logs);
            Assert.Equal(BackupMappingId, log.ModelProviderMappingId);
            Assert.Equal(3, log.ProviderId);
            Assert.Equal(1, log.RoutingFailoverCount);
            Assert.Null(log.ProviderReportedCostUsd);
            var snapshot = context.GetRequestAccountingSnapshot()!;
            Assert.Equal(PrimaryMappingId, snapshot.RouteFor(1)!.MappingId);
            Assert.Equal(BackupMappingId, snapshot.RouteFor(2)!.MappingId);
            Assert.Equal(0.020150m, snapshot.ProviderPricing!.Cost);
        }
        client.Verify(service => service.CreateChatCompletionAsync(
            It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()), streaming ? Times.Never() : Times.Exactly(2));
        client.Verify(service => service.StreamChatCompletionAsync(
            It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()), streaming ? Times.Exactly(2) : Times.Never());
        modelCosts.Verify(service => service.GetCostByIdAsync(23, It.IsAny<CancellationToken>()),
            Times.Exactly(scenario == "zero" ? 0 : scenario is "markup" or "partial-provider" ? 1 : 2));
        modelCosts.Verify(service => service.GetCostByIdAsync(17, It.IsAny<CancellationToken>()), Times.Never);
        modelCosts.Verify(service => service.GetCostForModelAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        if (pricingFailure || toolPricingFailure)
        {
            if (metrics is { } failedMetrics)
            {
                Assert.Equal(toolPricingFailure, failedMetrics.TryGetProperty("total_llm_cost", out var knownLlmCost));
                if (toolPricingFailure) Assert.Equal(0.000225m, knownLlmCost.GetDecimal());
                Assert.False(failedMetrics.TryGetProperty("total_cost", out _));
            }
            Assert.Null(settledCost);
            var expectedKnown = scenario switch
            {
                "partial-provider" => 0.07m, "provider-failure-hosted-tools" => 0.11m,
                "partial-hosted-tools" => 0.110225m, "tool-pricing-failure" => 0.050225m, _ => 0.05m
            };
            Assert.Equal(expectedKnown, knownCost);
            Assert.Equal(knownCost, Assert.Single(logs).Cost);
            Assert.False(context.GetRequestAccountingSnapshot()!.Reservation!.Closed);
            Assert.True(context.GetRequestAccountingSnapshot()!.IsIndeterminate);
            var pricingEvidence = context.GetRequestAccountingSnapshot()!.ProviderPricing!;
            if (pricingFailure)
            {
                Assert.Null(pricingEvidence.Cost);
                Assert.Equal(scenario == "partial-provider" ? 0.02m : 0m, pricingEvidence.KnownCost);
            }
            else Assert.Equal(pricingEvidence.Cost, pricingEvidence.KnownCost);
            if (scenario == "partial-hosted-tools")
                Assert.Equal(0.06m, context.GetRequestAccountingSnapshot()!.ProviderToolPricing!.KnownCost);
            if (pricingFailure) Assert.Contains(audits, item => item.EventType == BillingAuditEventType.PricingCalculationFailed);
        }
        else
        {
            var expectedLlmCost = scenario switch { "tiered" => 0.000375m, "markup" => 0.020150m, "zero" => 0m, _ => 0.000225m };
            var summaryCost = (expectedLlmCost + functionCost + (scenario == "hosted-tools" ? 0.06m : 0m)) * factor;
            if (metrics is { } completeMetrics)
            {
                Assert.Equal(expectedLlmCost * factor, completeMetrics.GetProperty("total_llm_cost").GetDecimal());
                Assert.Equal(summaryCost, completeMetrics.GetProperty("total_cost").GetDecimal());
            }
            Assert.Equal(summaryCost, settledCost);
            var log = Assert.Single(logs);
            Assert.Equal(summaryCost, log.Cost);
            if (scenario == "markup")
            {
                // The other call used catalog pricing, so the reported quote covers only part of the charge.
                Assert.Null(log.ProviderReportedCostUsd);
                Assert.Null(log.ProviderCostMarkupMultiplier);
            }
            else if (scenario == "zero")
            {
                Assert.Equal(0m, log.ProviderReportedCostUsd);
                Assert.Equal(2m, log.ProviderCostMarkupMultiplier);
            }
            Assert.True(context.GetRequestAccountingSnapshot()!.Reservation!.Closed);
        }
        reservations.Verify(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()),
            pricingFailure || toolPricingFailure ? Times.Never() : Times.Once());
        if (!fallback && metrics is { } functionMetrics)
        {
            var function = Assert.Single(functionMetrics.GetProperty("function_calls").EnumerateArray());
            Assert.Equal(executionId, function.GetProperty("function_execution_id").GetGuid());
            if (scenario == "subscriber") Assert.Equal(0.045m, function.GetProperty("cost").GetDecimal());
            Assert.Equal(scenario != "failed-function", function.GetProperty("success").GetBoolean());
        }
    }

    private static void ConfigureSecondCallFailover(Mock<ILLMClientFactory> factory, Mock<ILLMClient> primary,
        Usage firstUsage, Usage secondUsage)
    {
        var first = new ModelProviderMapping
        {
            Id = PrimaryMappingId, ProviderId = 2,
            Provider = new Provider { Id = 2, ProviderType = ProviderType.OpenRouter,
                TrustProviderReportedCosts = true, ProviderCostMarkupMultiplier = 2m },
            ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 29 }
        };
        var second = new ModelProviderMapping
        {
            Id = BackupMappingId, ProviderId = 3,
            Provider = new Provider { Id = 3, ProviderType = ProviderType.Groq, TrustProviderReportedCosts = false },
            ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 23 }
        };
        var failure = new HttpRequestException("Primary unavailable on second invocation");
        primary.SetupSequence(c => c.CreateChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response(firstUsage, toolCall: true)).ThrowsAsync(failure);
        primary.SetupSequence(c => c.StreamChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Returns(StreamingResponse(firstUsage, toolCall: true)).Returns(InterruptedStreamingResponse(failure));
        var backup = new Mock<ILLMClient>();
        backup.Setup(c => c.CreateChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response(secondUsage, toolCall: false));
        backup.Setup(c => c.StreamChatCompletionAsync(It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Returns(StreamingResponse(secondUsage, toolCall: false));
        factory.Setup(service => service.GetClientForChatAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChatCompletionRequest request, CancellationToken _) => new RoutedChatClient(
                [(first, primary.Object), (second, backup.Object)], request, null, new ModelRoutePolicy()));
    }

    private static void ConfigureProviderSwitch(Mock<ILLMClient> client, Mock<IModelProviderMappingReader> mappings,
        Usage firstUsage, Usage secondUsage, bool secondUnavailable)
    {
        // The same routed client can bind a different upstream on the next agentic invocation.
        var calls = 0;
        bool FirstCall(ChatCompletionRequest request)
        {
            if (++calls == 1) return true;
            request.SelectedMappingId = 37;
            request.RoutingFailoverCount++;
            return false;
        }

        client.Setup(service => service.CreateChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChatCompletionRequest request, string? _, CancellationToken _) =>
                FirstCall(request) ? Response(firstUsage, true, hostedTool: true) : Response(secondUsage, false, hostedTool: true));
        client.Setup(service => service.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(), null, It.IsAny<CancellationToken>()))
            .Returns((ChatCompletionRequest request, string? _, CancellationToken _) =>
                FirstCall(request) ? StreamingResponse(firstUsage, true, hostedTool: true) : StreamingResponse(secondUsage, false, hostedTool: true));
        mappings.Setup(service => service.GetMappingByIdAsync(37))
            .ReturnsAsync(secondUnavailable ? null : new ModelProviderMapping
            {
                Id = 37, ProviderId = 2,
                Provider = new Provider { Id = 2, ProviderType = ProviderType.OpenRouter,
                    TrustProviderReportedCosts = true, ProviderCostMarkupMultiplier = 2m },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = null }
            });
    }

    private static async Task AssertSwitchedProviderPricesAsync(HttpContext context, bool streaming, bool secondUnavailable,
        Mock<IModelCostService> modelCosts, Mock<ISpendReservationService> reservations, LogRequestDto log)
    {
        // A ignores its reported .01 and uses its catalog price. Only B trusts its .015 report.
        // Both hosted two searches. A's tokens and tools must survive a missing B mapping.
        var llm = 0.000075m + (secondUnavailable ? 0m : 0.015m * 2m);
        var hosted = 2m * 0.03m + (secondUnavailable ? 0m : 2m * 0.02m);
        var total = llm + hosted + 0.05m;
        var snapshot = context.GetRequestAccountingSnapshot()!;
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(new[] { 1, 2 }, snapshot.ProviderInvocations);
        Assert.Equal(llm, snapshot.ProviderPricing!.KnownCost);
        Assert.Equal(hosted, snapshot.ProviderToolPricing!.KnownCost);
        Assert.Equal(secondUnavailable, snapshot.IsIndeterminate);
        Assert.Equal(!secondUnavailable, snapshot.Reservation!.Closed);
        Assert.Equal(37, log.ModelProviderMappingId);
        Assert.Equal(total, log.Cost);
        // The combined charge is not a single marked-up quote from the last provider.
        Assert.Null(log.ProviderReportedCostUsd);
        Assert.Null(log.ProviderCostMarkupMultiplier);
        modelCosts.Verify(service => service.GetCostByIdAsync(23, It.IsAny<CancellationToken>()), Times.Once);
        modelCosts.VerifyNoOtherCalls();

        if (secondUnavailable)
        {
            Assert.Null(snapshot.ProviderPricing.Cost);
            Assert.Null(snapshot.ProviderToolPricing.Cost);
            reservations.Verify(service => service.RecordKnownIndeterminateSpendAsync(42, snapshot.BillingRequestId,
                total, It.IsAny<string>(), It.IsAny<DateTime?>()), Times.Once);
            reservations.Verify(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(),
                It.IsAny<DateTime?>()), Times.Never);
        }
        else
        {
            Assert.Equal(llm, snapshot.ProviderPricing.Cost);
            Assert.Equal(hosted, snapshot.ProviderToolPricing.Cost);
            reservations.Verify(service => service.SettleAsync(42, snapshot.BillingRequestId, total,
                It.IsAny<DateTime?>()), Times.Once);
        }

        if (streaming) return;
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        var summary = body.RootElement.GetProperty("agentic_metrics");
        Assert.Equal(!secondUnavailable, summary.TryGetProperty("total_llm_cost", out var llmCost));
        Assert.Equal(!secondUnavailable, summary.TryGetProperty("total_cost", out var totalCost));
        if (!secondUnavailable)
        {
            Assert.Equal(llm, llmCost.GetDecimal());
            Assert.Equal(total, totalCost.GetDecimal());
        }
    }

    private static ChatCompletionResponse Response(Usage? usage, bool toolCall, bool hostedTool = false, bool partialHostedTool = false) => new()
    {
        Id = "response", Created = 0, Object = "chat.completion", Model = "test-model", Usage = usage,
        ProviderToolUsage = hostedTool ? HostedUsage(partialHostedTool) : null,
        Choices = [new Choice { Index = 0, FinishReason = toolCall ? FinishReason.ToolCalls : FinishReason.Stop,
            Message = new Message { Role = MessageRole.Assistant, Content = toolCall ? null : "done",
                ToolCalls = toolCall ? [new ToolCall { Id = "call-1", Type = "function",
                    Function = new FunctionCall { Name = "lookup", Arguments = "{}" } }] : null } }]
    };

    private static ProviderToolUsage HostedUsage(bool partial)
    {
        var usage = new ProviderToolUsage { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 2 }] };
        if (partial) usage.Tools.Add(new ProviderToolUsageItem { ToolName = "unconfigured", Count = 1 });
        return usage;
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> StreamingResponse(Usage? usage, bool toolCall,
        bool hostedTool = false, bool partialHostedTool = false)
    {
        await Task.Yield();
        yield return new ChatCompletionChunk
        {
            Id = "chunk", Created = 0, Model = "test-model", Usage = usage,
            ProviderToolUsage = hostedTool ? HostedUsage(partialHostedTool) : null,
            Choices = [new StreamingChoice { Index = 0, FinishReason = toolCall ? FinishReason.ToolCalls : FinishReason.Stop,
                Delta = new DeltaContent { Content = toolCall ? null : "done",
                    ToolCalls = toolCall ? [new ToolCallChunk { Index = 0, Id = "call-1", Type = "function",
                        Function = new FunctionCallChunk { Name = "lookup", Arguments = "{}" } }] : null } }]
        };
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> InterruptedStreamingResponse(Exception failure,
        Usage? usage = null, bool hosted = false)
    {
        if (usage is not null)
            await foreach (var chunk in StreamingResponse(usage, false))
            {
                if (hosted) chunk.ProviderToolUsage = new ProviderToolUsage
                    { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 1 }] };
                yield return chunk;
            }
        await Task.Yield();
        throw failure;
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> RevisedStreamingResponse(Usage first, Usage last, bool hosted)
    {
        foreach (var (usage, count) in new[] { (first, 1), (last, 2), (last, 2) })
            await foreach (var chunk in StreamingResponse(usage, false))
            {
                if (hosted) chunk.ProviderToolUsage = new ProviderToolUsage
                    { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = count }] };
                yield return chunk;
            }
    }
}
