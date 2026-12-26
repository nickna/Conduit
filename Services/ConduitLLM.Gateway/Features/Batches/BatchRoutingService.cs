using System.Buffers;
using System.Text.Json;

using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

internal sealed class BatchRoutingException(int statusCode, string message, string? param = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string? Param { get; } = param;
}

/// <summary>Admits a whole file without invoking inference. Workers only consume the persisted selection.</summary>
internal sealed class BatchRoutingService(
    IBatchRuntimeStore store, IBatchObjectStore objects, IVirtualKeyRuntimeService keys,
    BatchRouteResolver routes, BatchJsonlProcessor jsonl, ITokenCounter counter,
    IOptions<BatchFileOptions> files, IOptions<BatchAdmissionLimits> admission,
    ILogger<BatchRoutingService> logger, TimeProvider? clock = null, IHttpContextAccessor? http = null)
{
    public async Task<BatchJob> AdmitAsync(int owner, string inputFileId,
        string endpoint = BatchProviderCapabilities.ChatEndpoint,
        string completionWindow = BatchProviderCapabilities.DefaultCompletionWindow, CancellationToken ct = default,
        BatchAdmission? submission = null, Func<int, decimal, CancellationToken, Task>? checkBudget = null)
    {
        if (endpoint != BatchProviderCapabilities.ChatEndpoint)
            throw new BatchRoutingException(400, "Only chat completions are supported for batches.", "endpoint");
        var file = await store.GetFileAsync(owner, inputFileId, ct);
        if (file == null) throw new BatchRoutingException(404, "File not found.", "input_file_id");
        if (file.Purpose != BatchFilePurpose.Input)
            throw new BatchRoutingException(400, "A batch input file is required.", "input_file_id");

        var id = $"batch_{Guid.NewGuid():N}";
        var items = new List<BatchItem>();
        var buffer = new ArrayBufferWriter<byte>();
        List<BatchCandidate>? candidates = null;
        var estimators = new Dictionary<TokenizerType, MessageTokenEstimator>();
        int group = 0;
        await using var input = await objects.OpenAsync(file.ObjectKey, ct);
        await foreach (var row in jsonl.ReadAsync(input, files.Value.MaxLineBytes, ct))
        {
            if (candidates == null)
            {
                var alias = row.Request.Model;
                group = await AuthorizeAsync(owner, alias, ct);
                candidates = await routes.CandidatesAsync(alias, endpoint, completionWindow, ct);
                if (candidates.Count == 0) throw NoRoute();
                // Freeze the admitted rate in PricingJson before both the first estimate and worker retries.
                if (http?.HttpContext?.Features.Get<SubscriptionTierPolicy>() is { } policy)
                {
                    for (var index = 0; index < candidates.Count; index++)
                    {
                        var candidate = candidates[index];
                        candidates[index] = candidate with
                        {
                            Pricing = candidate.Pricing with { SubscriptionDiscountPctV1 = policy.UsageDiscountPct }
                        };
                    }
                }
            }

            await FilterAndPriceAsync(candidates, row, estimators, buffer);
            items.Add(new BatchItem { JobId = id, CustomId = row.CustomId, LineNumber = row.Number });
        }

        // The validated reader rejects empty inputs. Select exactly once after all rows qualify.
        var model = candidates![0].Target.ModelAlias;
        var selected = await routes.SelectAsync(model, candidates, ct) ?? throw NoRoute();
        if (await AuthorizeAsync(owner, model, ct) != group)
            throw new BatchRoutingException(409, "The virtual key group changed during admission. Submit again.");
        if (checkBudget != null) await checkBudget(group, selected.MaximumCharge, ct);

        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var account = selected.Account;
        var limits = selected.Target.FrozenLimits!;
        var job = new BatchJob
        {
            Id = id, BillingRequestId = $"bill-{id}", InputFileId = inputFileId,
            IdempotencyKeyHash = submission?.KeyHash, PayloadHash = submission?.PayloadHash, MetadataJson = submission?.MetadataJson,
            VirtualKeyId = owner, VirtualKeyGroupId = group, ModelAlias = model,
            MappingId = selected.Mapping.Id, ProviderId = account.ProviderId, ProviderType = account.ProviderType,
            ProviderAccountGroup = account.ProviderAccountGroup, ProviderKeyCredentialId = account.ProviderKeyCredentialId,
            AccountFingerprint = account.AccountFingerprint, ProviderModel = selected.Target.ProviderModel,
            Endpoint = endpoint, CompletionWindow = completionWindow,
            MaximumOutputTokens = limits.Maximum, DefaultOutputTokens = limits.Default,
            PricingJson = JsonSerializer.Serialize(selected.Pricing, BatchAccountingJsonContext.Default.BatchPricingSnapshot),
            TotalCount = items.Count, CreatedAt = now, UpdatedAt = now, NextActionAt = now
        };
        if (!await store.TryCreateJobAsync(job, items, admission.Value.MaxOutstandingJobsPerKey, ct))
            throw new BatchRoutingException(429, "The virtual key has reached its outstanding batch limit.");
        return job;
    }

    private async Task<int> AuthorizeAsync(int owner, string alias, CancellationToken ct)
    {
        var key = await keys.GetVirtualKeyInfoForValidationAsync(owner, ct);
        if (key == null || key.Id != owner || owner <= 0 || key.VirtualKeyGroupId <= 0)
            throw new BatchRoutingException(401, "A valid virtual key is required.");
        var validation = await VirtualKeyValidationHelper.ValidateVirtualKeyAsync(key, alias, false, null, logger);
        if (!validation.IsValid)
            throw new BatchRoutingException(validation.HttpStatusCode, validation.Reason ?? "Model access denied.");
        return key.VirtualKeyGroupId;
    }

    private async Task FilterAndPriceAsync(List<BatchCandidate> candidates, BatchInputRow row,
        Dictionary<TokenizerType, MessageTokenEstimator> estimators, ArrayBufferWriter<byte> buffer)
    {
        var prompts = new Dictionary<TokenizerType, int>();
        // A candidate excluded on any line stays excluded. No provider sees a partial file.
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            var candidate = candidates[i];
            try
            {
                CheckCapabilities(row, candidate.Capabilities);
                var projected = jsonl.Measure(row, candidate.Target, buffer, ref candidate.Bytes);
                var rates = candidate.Pricing;
                candidate.MaximumCharge += ChatSpendEstimator.EstimateBatchMaximum(projected, rates);
                if (candidate.MaximumCharge > BatchAmountLimits.MaxTotal)
                    throw new BatchInputException(row.Number, "The batch exceeds the supported monetary range.");

                var tokenizer = candidate.Mapping.ModelProviderTypeAssociation.Model.TokenizerType;
                if (!prompts.TryGetValue(tokenizer, out var promptTokens))
                {
                    if (!estimators.TryGetValue(tokenizer, out var estimate))
                        estimators[tokenizer] = estimate = counter.BindMessages(row.Request.Model, tokenizer);
                    var prompt = await estimate(row.Request.Messages, row.Request.Tools);
                    if (prompt.Tokens < 0) throw new BatchInputException(row.Number, "Unable to estimate prompt tokens.");
                    prompts[tokenizer] = promptTokens = prompt.Tokens;
                }
                // Ranking assumes uncached prompts and bounded output. Reservation and settlement
                // consume the frozen rates independently and never debit this estimate.
                candidate.EstimatedCost += (promptTokens * rates.InputPerMillion + projected.MaximumOutputTokens * rates.OutputPerMillion)
                    * rates.Multiplier / 1_000_000m;
            }
            catch (BatchInputException) when (candidates.Count > 1)
            {
                candidates.RemoveAt(i);
            }
        }
    }

    private static void CheckCapabilities(BatchInputRow row, ModelCapabilitiesDto capabilities)
    {
        if (!capabilities.SupportsFunctionCalling && (row.Request.Tools?.Count > 0 || row.Request.Functions?.Count > 0))
            throw new BatchInputException(row.Number, "The selected model does not support function calling.");
        // Older model records may have no modality metadata. Honor explicit restrictions.
        if (capabilities.InputModalities is null) return;
        foreach (var message in row.Request.Messages)
        {
            if (message.Content is not JsonElement { ValueKind: JsonValueKind.Array } parts) continue;
            foreach (var part in parts.EnumerateArray())
            {
                var supported = part.GetProperty("type").GetString() switch
                {
                    "image_url" => capabilities.SupportsImageInput,
                    "input_audio" => capabilities.SupportsAudioInput,
                    "file" => capabilities.SupportsFileInput,
                    "video_url" => capabilities.SupportsVideoInput,
                    _ => true
                };
                if (!supported)
                    throw new BatchInputException(row.Number, "The selected model does not support this input modality.");
            }
        }
    }

    private static BatchRoutingException NoRoute() => new(400,
        "No eligible batch route is available for this model and completion window. Check batch enablement, credentials, health and pricing.");

    /// <summary>Rebuild the worker's private staging file from a live claim, including after public expiry.</summary>
    public async Task<PreparedBatch> RewriteForWorkerAsync(BatchJob job, BatchLease lease, Stream destination,
        Func<BatchRewriteItem, BatchPricingSnapshot, CancellationToken, ValueTask>? observe = null,
        CancellationToken ct = default)
    {
        if (lease.JobId != job.Id) throw new InvalidOperationException("The claim belongs to a different batch.");
        var file = await store.GetLeasedFileAsync(lease, job.InputFileId, ct);
        if (file == null || file.VirtualKeyId != job.VirtualKeyId || file.Purpose != BatchFilePurpose.Input)
            throw new InvalidOperationException("The claimed batch input is unavailable.");
        var route = BatchExecutionRoute.FromJob(job);
        await using var input = await objects.OpenAsync(file.ObjectKey, ct);
        var summary = await jsonl.RewriteAsync(input, destination, files.Value.MaxLineBytes, route.Target, ct,
            observe == null ? null : (item, token) => observe(item, route.Pricing, token));
        if (summary.RequestCount != job.TotalCount)
            throw new InvalidOperationException("The rewritten file does not match the admitted request count.");
        return new(route, summary);
    }
}
