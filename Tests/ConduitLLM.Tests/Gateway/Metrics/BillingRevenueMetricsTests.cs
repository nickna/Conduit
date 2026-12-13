using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Middleware;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Gateway.Metrics;

public sealed class BillingRevenueMetricsTests
{
    [Theory]
    [InlineData(false, false, false, BillingAuditEventType.UsageTracked)]
    [InlineData(false, false, true, BillingAuditEventType.ToolUsageTracked)]
    [InlineData(true, false, false, BillingAuditEventType.UsageTracked)]
    [InlineData(true, false, true, BillingAuditEventType.ToolUsageTracked)]
    [InlineData(true, true, false, BillingAuditEventType.UsageEstimated)]
    [InlineData(true, true, true, BillingAuditEventType.ToolUsageTracked)]
    public void SuccessfulBilling_RecordsTheFullChargeOnce(
        bool streaming, bool estimated, bool hostedTools, BillingAuditEventType expectedEvent)
    {
        const string model = "billing-revenue-regression";
        const string provider = "OpenAI";
        const decimal total = 3m;
        decimal? toolCost = hostedTools ? 1m : null;
        var toolUsage = hostedTools ? """{"tools":[{"tool_name":"browser_search","count":1}]}""" : null;
        var context = new DefaultHttpContext();
        context.Items[HttpContextKeys.VirtualKeyId] = 42;
        var usage = new Usage { PromptTokens = 100, CompletionTokens = 25 };
        var events = new List<BillingAuditEvent>();
        var audit = new Mock<IBillingAuditService>();
        audit.Setup(service => service.LogBillingEvent(It.IsAny<BillingAuditEvent>()))
            .Callback<BillingAuditEvent>(events.Add);

        var revenue = UsageMetrics.BillingRevenue.WithLabels(model, provider);
        Prometheus.IHistogram distribution = UsageMetrics.BillingCostDistribution.WithLabels(model, provider);
        var priorRevenue = revenue.Value;
        var priorCount = distribution.Count;
        var priorSum = distribution.Sum;

        if (streaming)
            BillingPolicyHandler.LogStreamingBilling(context, model, usage, total, provider, estimated,
                audit.Object, NullLogger.Instance, toolUsage, toolCost);
        else
            BillingPolicyHandler.LogSuccessfulBilling(context, model, usage, total, provider,
                audit.Object, NullLogger.Instance, toolUsage, toolCost);

        Assert.Equal((double)total, revenue.Value - priorRevenue);
        Assert.Equal(priorCount + 1, distribution.Count);
        Assert.Equal((double)total, distribution.Sum - priorSum);
        var recorded = Assert.Single(events);
        Assert.Equal(expectedEvent, recorded.EventType);
        Assert.Equal(estimated, recorded.IsEstimated);
        Assert.Equal(total, recorded.CalculatedCost);
        Assert.Equal(toolCost, recorded.ToolUsageCost);
        Assert.Equal(toolUsage, recorded.ToolUsageJson);
    }
}
