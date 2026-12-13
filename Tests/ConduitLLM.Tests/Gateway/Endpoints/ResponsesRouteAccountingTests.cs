using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Responses;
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

public sealed class ResponsesRouteAccountingTests
{
    public enum SelectedPrice
    {
        TokenPrice,
        TrustedReport,
        TrustedZero,
        MissingMapping,
        MappingLookupThrows,
        UntrustedReport,
        UnpricedWithoutReport,
        MissingReport,
        NegativeReport,
        MissingCostRow
    }

    public static IEnumerable<object[]> Cases()
    {
        foreach (var price in Enum.GetValues<SelectedPrice>())
        {
            yield return [price, false, false];
            yield return [price, true, false];
            if (price is SelectedPrice.TokenPrice or SelectedPrice.TrustedReport
                or SelectedPrice.MissingMapping or SelectedPrice.MappingLookupThrows)
                yield return [price, true, true];
        }
    }

    private static Mock<IModelProviderMappingReader> CreateMappings(SelectedPrice price)
    {
        var mappings = new Mock<IModelProviderMappingReader>();
        mappings.Setup(service => service.GetMappingByModelAliasAsync("alias"))
            .ReturnsAsync(new ModelProviderMapping
            {
                Id = 17, ProviderId = 1,
                Provider = new Provider { Id = 1, ProviderType = ProviderType.OpenAI,
                    TrustProviderReportedCosts = true, ProviderCostMarkupMultiplier = 7m },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation { ModelCostId = 117 }
            });
        var selected = mappings.Setup(service => service.GetMappingByIdAsync(23));
        if (price == SelectedPrice.MappingLookupThrows)
            selected.ThrowsAsync(new TimeoutException("mapping lookup failed after provider response"));
        else
            selected.ReturnsAsync(price == SelectedPrice.MissingMapping ? null : new ModelProviderMapping
            {
                Id = 23, ProviderId = 2,
                Provider = new Provider { Id = 2, ProviderType = ProviderType.OpenRouter,
                    TrustProviderReportedCosts = price is SelectedPrice.TrustedReport or SelectedPrice.TrustedZero
                        or SelectedPrice.MissingReport or SelectedPrice.NegativeReport,
                    ProviderCostMarkupMultiplier = 2m },
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                {
                    ModelCostId = price switch
                    {
                        SelectedPrice.TokenPrice => 123,
                        SelectedPrice.MissingCostRow => 124,
                        _ => null
                    }
                }
            });
        return mappings;
    }

    private static IResponsesChatExecutor CreateExecutor(SelectedPrice price, bool interrupt)
    {
        var hasPriceId = price is SelectedPrice.TokenPrice or SelectedPrice.MissingCostRow;
        var usage = new Usage
        {
            PromptTokens = 10, CompletionTokens = 5, TotalTokens = 15,
            // An unpriced selection must not use alias pricing for cache reads or writes either.
            CachedInputTokens = hasPriceId ? null : 1,
            CachedWriteTokens = hasPriceId ? null : 2,
            ProviderReportedCostUsd = price switch
            {
                SelectedPrice.MissingReport or SelectedPrice.UnpricedWithoutReport => null,
                SelectedPrice.NegativeReport => -1m,
                SelectedPrice.TrustedZero => 0m,
                _ => 0.01m
            }
        };
        var executor = new Mock<IResponsesChatExecutor>();
        executor.Setup(service => service.CreateAsync(It.IsAny<ChatCompletionRequest>(), 42, It.IsAny<CancellationToken>()))
            .Callback<ChatCompletionRequest, int?, CancellationToken>((request, _, _) => SelectRoute(request))
            .ReturnsAsync(new ChatCompletionResponse
            {
                Id = "response", Object = "chat.completion", Created = 1, Model = "upstream", Usage = usage,
                Choices = [new Choice { Index = 0, FinishReason = FinishReason.Stop,
                    Message = new Message { Role = MessageRole.Assistant, Content = "done" } }]
            });
        executor.Setup(service => service.StreamAsync(It.IsAny<ChatCompletionRequest>(), 42, It.IsAny<CancellationToken>()))
            .Returns((ChatCompletionRequest request, int? _, CancellationToken _) => StreamAsync(request, usage, interrupt));
        return executor.Object;
    }

    private static Mock<ISpendReservationService> CreateReservations()
    {
        var reservations = new Mock<ISpendReservationService>();
        reservations.Setup(service => service.ReserveAsync(42, It.IsAny<string>(), 0.25m))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, 0.25m));
        reservations.Setup(service => service.MarkInvocationStartedAsync(42, It.IsAny<string>())).ReturnsAsync(true);
        reservations.Setup(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()))
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        reservations.Setup(service => service.RecordKnownIndeterminateSpendAsync(42, It.IsAny<string>(),
                It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<DateTime?>()))
            .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, 0m));
        return reservations;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Failover_UsesOnlySelectedRouteForPricingAndLogging(SelectedPrice price, bool streaming, bool interrupt)
    {
        var costs = new Mock<IModelCostService>();
        costs.Setup(service => service.GetCostByIdAsync(123, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ModelCost { Id = 123, IsActive = true,
                InputCostPerMillionTokens = 50m, OutputCostPerMillionTokens = 100m });
        var pricing = new CostCalculationService(costs.Object, NullLogger<CostCalculationService>.Instance);
        var estimator = new Mock<IChatSpendEstimator>();
        estimator.Setup(service => service.EstimateMaximumCostAsync(It.IsAny<ChatCompletionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 0.25m, 10, 128, null));
        var reservations = CreateReservations();
        using var services = new ServiceCollection().AddLogging()
            .ConfigureHttpJsonOptions(options => GatewayJsonOptions.Configure(options.SerializerOptions))
            .AddSingleton(reservations.Object).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        GatewayTestRoutes.SetRequest(context, "/v1/responses");
        context.Items[HttpContextKeys.VirtualKeyId] = 42;
        using var body = new MemoryStream();
        context.Response.Body = body;
        var mappings = CreateMappings(price);
        var endpoint = new ResponsesEndpoints(CreateExecutor(price, interrupt), mappings.Object, Mock.Of<IUsageEstimationService>(),
            GatewayJsonOptions.Create(), new HttpContextAccessor { HttpContext = context },
            NullLogger<ResponsesEndpoints>.Instance, estimator.Object, reservations.Object,
            Options.Create(new BillingAdmissionOptions { Mode = BillingAdmissionMode.Enforce }));
        var logs = new List<LogRequestDto>();
        var writer = new Mock<IRequestLogRuntimeWriter>();
        writer.Setup(service => service.LogRequestAsync(It.IsAny<LogRequestDto>()))
            .Callback<LogRequestDto>(logs.Add).Returns(Task.CompletedTask);
        var audit = new Mock<IBillingAuditService>();
        var middleware = new UsageTrackingMiddleware(async ctx =>
        {
            var result = await endpoint.CreateResponse(new CreateResponseRequest
            {
                Model = "alias", Input = JsonSerializer.SerializeToElement("hello"), Store = false, Stream = streaming
            });
            await result.ExecuteAsync(ctx);
        }, NullLogger<UsageTrackingMiddleware>.Instance);
        var batch = new Mock<IBatchSpendUpdateService>();
        var virtualKeys = new Mock<IVirtualKeyRuntimeService>();
        await middleware.InvokeAsync(context, pricing, batch.Object, writer.Object,
            virtualKeys.Object, audit.Object, Mock.Of<IToolCostCalculationService>());

        Assert.Equal(200, context.Response.StatusCode);
        mappings.Verify(service => service.GetMappingByModelAliasAsync("alias"), Times.Once());
        mappings.Verify(service => service.GetMappingByIdAsync(23), Times.Once());
        batch.VerifyNoOtherCalls();
        virtualKeys.VerifyNoOtherCalls();
        var snapshot = context.GetRequestAccountingSnapshot()!;
        Assert.True(snapshot.Reservation!.InvocationStarted);
        reservations.Verify(service => service.ReleaseAsync(It.IsAny<int>(), It.IsAny<string>()), Times.Never());
        if (streaming)
        {
            Assert.Equal(interrupt ? StreamTransportOutcome.ProviderFailed : StreamTransportOutcome.Completed,
                snapshot.Transport!.Outcome);
            if (!interrupt) AssertCompletedUsage(body);
        }
        var log = Assert.Single(logs);
        var missing = price is SelectedPrice.MissingMapping or SelectedPrice.MappingLookupThrows;
        Assert.Equal(23, log.ModelProviderMappingId);
        Assert.Equal("upstream", log.ModelName);
        Assert.Equal(missing ? (int?)null : 2, log.ProviderId);
        Assert.Equal(missing ? null : "OpenRouter", log.ProviderType);
        Assert.Equal(1, log.RoutingFailoverCount);
        Assert.Equal("failover", log.RoutingDecisionReason);
        Assert.True(log.RoutingAffinityUsed);
        Assert.Equal(10, log.InputTokens);
        Assert.Equal(5, log.OutputTokens);
        var hasPriceId = price is SelectedPrice.TokenPrice or SelectedPrice.MissingCostRow;
        Assert.Equal(hasPriceId ? (int?)null : 1, log.CachedInputTokens);
        Assert.Equal(hasPriceId ? (int?)null : 2, log.CachedWriteTokens);
        Assert.Null(snapshot.ProviderUsage.Usage.ProviderCostPolicy);
        if (!hasPriceId)
            Assert.False(context.Items.ContainsKey(HttpContextKeys.ModelCostId));
        if (price is not (SelectedPrice.TrustedReport or SelectedPrice.TrustedZero
            or SelectedPrice.MissingReport or SelectedPrice.NegativeReport))
            Assert.False(context.Items.ContainsKey(HttpContextKeys.ProviderBillingPolicy));
        costs.Verify(service => service.GetCostByIdAsync(123, It.IsAny<CancellationToken>()),
            price == SelectedPrice.TokenPrice ? Times.Once() : Times.Never());
        costs.Verify(service => service.GetCostByIdAsync(124, It.IsAny<CancellationToken>()),
            price == SelectedPrice.MissingCostRow ? Times.Once() : Times.Never());
        // In particular, never look up alias price 117 or retry by upstream model name.
        costs.VerifyNoOtherCalls();
        decimal? expected = price switch
        {
            SelectedPrice.TokenPrice => 0.001m,
            SelectedPrice.TrustedReport => 0.02m,
            SelectedPrice.TrustedZero => 0m,
            _ => null
        };
        Assert.Equal(expected, snapshot.ProviderPricing!.Cost);
        Assert.Equal(expected ?? 0m, log.Cost);
        Assert.Equal(!expected.HasValue, snapshot.IsIndeterminate);
        Assert.Equal(expected.HasValue, snapshot.Reservation.Closed);
        var trusted = price is SelectedPrice.TrustedReport or SelectedPrice.TrustedZero;
        Assert.Equal(trusted ? RequestBillingMethod.ProviderReportedCost : RequestBillingMethod.ModelCost, log.BillingMethod);
        Assert.Equal(trusted ? snapshot.ProviderUsage.Usage.ProviderReportedCostUsd : null, log.ProviderReportedCostUsd);
        Assert.Equal(trusted ? 2m : (decimal?)null, log.ProviderCostMarkupMultiplier);
        if (expected is decimal settledCost)
        {
            reservations.Verify(service => service.SettleAsync(42, snapshot.BillingRequestId, settledCost,
                It.IsAny<DateTime?>()), Times.Once());
        }
        else
        {
            Assert.Null(log.BilledAtUtc);
            reservations.Verify(service => service.SettleAsync(42, It.IsAny<string>(), It.IsAny<decimal>(),
                It.IsAny<DateTime?>()), Times.Never());
            reservations.Verify(service => service.RecordKnownIndeterminateSpendAsync(42, snapshot.BillingRequestId,
                0m, It.IsAny<string>(), It.IsAny<DateTime?>()), Times.Once());
            reservations.Verify(service => service.MarkIndeterminateAsync(42, snapshot.BillingRequestId,
                It.IsAny<string>()), Times.Once());
            audit.Verify(service => service.LogBillingEvent(It.Is<BillingAuditEvent>(
                item => item.EventType == BillingAuditEventType.PricingCalculationFailed)), Times.Once());
        }
    }

    private static void SelectRoute(ChatCompletionRequest request)
    {
        request.SelectedMappingId = 23;
        request.RoutingAffinityUsed = true;
        request.RoutingDecisionReason = "failover";
        request.RoutingFailoverCount = 1;
    }

    private static void AssertCompletedUsage(MemoryStream body)
    {
        var frame = Encoding.UTF8.GetString(body.ToArray()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Single(item => item.StartsWith("event: response.completed\n", StringComparison.Ordinal));
        using var document = JsonDocument.Parse(frame.Split('\n')[1]["data: ".Length..]);
        var usage = document.RootElement.GetProperty("response").GetProperty("usage");
        Assert.Equal(10, usage.GetProperty("input_tokens").GetInt32());
        Assert.Equal(5, usage.GetProperty("output_tokens").GetInt32());
        Assert.Equal(15, usage.GetProperty("total_tokens").GetInt32());
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> StreamAsync(
        ChatCompletionRequest request, Usage usage, bool interrupt)
    {
        await Task.Yield();
        SelectRoute(request);
        // The provider sends partial snapshots. The final event revises completion tokens
        // and can explicitly zero an earlier quote, but omits prompt and cache counts.
        yield return new ChatCompletionChunk
        {
            Model = "upstream",
            Usage = new Usage
            {
                PromptTokens = usage.PromptTokens, CompletionTokens = 1,
                CachedInputTokens = usage.CachedInputTokens, CachedWriteTokens = usage.CachedWriteTokens,
                ProviderReportedCostUsd = usage.ProviderReportedCostUsd == 0m ? 0.01m : usage.ProviderReportedCostUsd
            },
            Choices = [new StreamingChoice { Index = 0, FinishReason = interrupt ? null : FinishReason.Stop,
                Delta = new DeltaContent { Content = "done" } }]
        };
        yield return new ChatCompletionChunk
        {
            Usage = new Usage
            {
                CompletionTokens = usage.CompletionTokens, TotalTokens = usage.TotalTokens,
                ProviderReportedCostUsd = usage.ProviderReportedCostUsd == 0m ? 0m : null
            }
        };
        if (interrupt) throw new IOException("Provider failed after sending usage");
    }
}
