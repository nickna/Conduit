using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Persistence;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Restore execution and accounting inputs without consulting live mappings, prices or routing switches.</summary>
internal sealed record BatchExecutionRoute(BatchProviderAccount Account, BatchRewriteTarget Target, BatchPricingSnapshot Pricing)
{
    public static BatchExecutionRoute FromJob(BatchJob job)
    {
        var account = BatchProviderAccount.FromJob(job);
        if (job.Endpoint != BatchProviderCapabilities.ChatEndpoint || job.MaximumOutputTokens is not int maximum ||
            job.DefaultOutputTokens is not int fallback || fallback <= 0 || fallback > maximum)
            throw new InvalidOperationException("The batch lacks a valid frozen route. Reconcile before dispatch.");
        var pricing = JsonSerializer.Deserialize(job.PricingJson, BatchAccountingJsonContext.Default.BatchPricingSnapshot)
            ?? throw new InvalidOperationException("The batch lacks its pricing snapshot.");
        var target = new BatchRewriteTarget(job.ProviderType, job.ModelAlias, job.ProviderModel, true,
            CompletionWindow: job.CompletionWindow) { FrozenLimits = new(maximum, fallback) };
        return new(account, target, pricing);
    }
}

internal sealed record PreparedBatch(BatchExecutionRoute Route, BatchFileSummary File)
{
    public BatchSubmission Submission(string upstreamFileId, IReadOnlyDictionary<string, string>? metadata = null) =>
        new(upstreamFileId, Route.Target.ProviderModel, true, File.Bytes, File.RequestCount,
            BatchProviderCapabilities.ChatEndpoint, Route.Target.CompletionWindow, metadata);
}
