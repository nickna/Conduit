using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Persistence.Interfaces;
using Prometheus;

namespace ConduitLLM.Gateway.Services.Batches;

internal static class BatchWorkerMetrics
{
    internal static readonly Counter Failures = Prometheus.Metrics.CreateCounter("conduit_batch_provider_failures_total",
        "Batch provider operation failures and failed terminal provider jobs observed by this process.", ["provider", "kind"]);
    internal static readonly Counter Outcomes = Prometheus.Metrics.CreateCounter("conduit_batch_item_outcomes_total",
        "Newly recorded batch item outcomes acknowledged to this process.", ["provider", "outcome"]);

    // Establish zero baselines before the first event for Prometheus increase().
    internal static void Initialize()
    {
        foreach (var provider in new[] { "openai", "groq", "deepinfra", "other" })
        {
            foreach (var kind in new[] { "rejected", "retryable", "invalid_response", "ambiguous_submission", "failed_job", "other" })
                Failures.WithLabels(provider, kind).Publish();
            foreach (var outcome in new[] { "succeeded", "failed", "cancelled", "expired" })
                Outcomes.WithLabels(provider, outcome).Publish();
        }
    }

    private static string Provider(ProviderType type) => type switch
    {
        ProviderType.OpenAI => "openai", ProviderType.Groq => "groq", ProviderType.DeepInfra => "deepinfra", _ => "other"
    };

    internal static void FailedJob(ProviderType type) => Failures.WithLabels(Provider(type), "failed_job").Inc();

    internal static void FailedOperation(ProviderType type, BatchFailureKind kind) =>
        Failures.WithLabels(Provider(type), kind switch
        {
            BatchFailureKind.Rejected => "rejected", BatchFailureKind.Retryable => "retryable",
            BatchFailureKind.InvalidResponse => "invalid_response", BatchFailureKind.AmbiguousSubmission => "ambiguous_submission",
            _ => "other"
        }).Inc();

    internal static void Item(ProviderType type, BatchItemOutcome outcome, BatchWriteResult write)
    {
        if (write != BatchWriteResult.Applied) return;
        var label = outcome switch
        {
            BatchItemOutcome.Succeeded => "succeeded", BatchItemOutcome.Failed => "failed",
            BatchItemOutcome.Cancelled => "cancelled", BatchItemOutcome.Expired => "expired", _ => null
        };
        if (label != null) Outcomes.WithLabels(Provider(type), label).Inc();
    }
}
