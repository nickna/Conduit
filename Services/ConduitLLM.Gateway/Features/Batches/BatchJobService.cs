using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

internal interface IBatchJobService
{
    Task<BatchJob?> FindReplayAsync(int owner, string inputFileId, string endpoint, string completionWindow,
        IReadOnlyDictionary<string, string>? metadata, string idempotencyKey, CancellationToken ct);
    Task<BatchJob> CreateAsync(int owner, string inputFileId, string endpoint, string completionWindow,
        IReadOnlyDictionary<string, string>? metadata, string? idempotencyKey, CancellationToken ct);
    Task<BatchJob?> GetAsync(int owner, string id, CancellationToken ct);
    Task<BatchJob?> CancelAsync(int owner, string id, CancellationToken ct);
    Task<IReadOnlyList<BatchJob>> ListAsync(int owner, string? after, int limit, CancellationToken ct);
}

internal sealed record BatchAdmission(string? KeyHash, string? PayloadHash, string? MetadataJson)
{
    public static BatchAdmission From(string file, string endpoint, string window,
        IReadOnlyDictionary<string, string>? metadata, string? key)
    {
        var sorted = metadata?.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary();
        var json = sorted == null ? null : JsonSerializer.Serialize(sorted, BatchWorkerJsonContext.Default.DictionaryStringString);
        if (key == null) return new(null, null, json);
        if (key.Length is < 1 or > 255 || key.Any(c => c < '!' || c > '~'))
            throw new BatchRoutingException(400, "Invalid Idempotency-Key.", "Idempotency-Key");

        // Length prefixes distinguish boundaries even for arbitrary metadata values.
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(file);
            writer.Write(endpoint);
            writer.Write(window);
            writer.Write(json ?? "");
        }
        return new(Hash(Encoding.UTF8.GetBytes(key)), Hash(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)), json);
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public async Task<BatchJob?> ReplayAsync(IBatchRuntimeStore store, int owner, CancellationToken ct)
    {
        if (KeyHash == null) return null;
        var job = await store.GetByIdempotencyKeyAsync(owner, KeyHash, ct);
        if (job != null && job.PayloadHash != PayloadHash)
            throw new BatchRoutingException(409, "This Idempotency-Key was used for a different batch request.", "Idempotency-Key");
        return job;
    }
}

internal sealed class BatchJobService(IBatchRuntimeStore store, BatchRoutingService routing, IBatchBilling? billing = null)
    : IBatchJobService
{
    public Task<BatchJob?> FindReplayAsync(int owner, string inputFileId, string endpoint, string completionWindow,
        IReadOnlyDictionary<string, string>? metadata, string idempotencyKey, CancellationToken ct) =>
        BatchAdmission.From(inputFileId, endpoint, completionWindow, metadata, idempotencyKey).ReplayAsync(store, owner, ct);

    public async Task<BatchJob> CreateAsync(int owner, string inputFileId, string endpoint, string completionWindow,
        IReadOnlyDictionary<string, string>? metadata, string? idempotencyKey, CancellationToken ct)
    {
        var admission = BatchAdmission.From(inputFileId, endpoint, completionWindow, metadata, idempotencyKey);
        if (await admission.ReplayAsync(store, owner, ct) is { } previous) return previous;
        if (billing == null)
            throw new BatchRoutingException(503, "Batch submission is unavailable until batch reservation and settlement are configured.");
        try
        {
            return await routing.AdmitAsync(owner, inputFileId, endpoint, completionWindow, ct, admission,
                (group, maximum, token) => billing.CheckAvailableAsync(owner, group, maximum, token));
        }
        catch (Exception) when (admission.KeyHash != null && !ct.IsCancellationRequested)
        {
            // A concurrent request may have committed while this one validated the file,
            // hit the quota, or lost the response to its own admission transaction.
            if (await admission.ReplayAsync(store, owner, ct) is { } winner) return winner;
            throw;
        }
    }

    public Task<BatchJob?> GetAsync(int owner, string id, CancellationToken ct) => store.GetJobAsync(owner, id, ct);

    public async Task<BatchJob?> CancelAsync(int owner, string id, CancellationToken ct)
    {
        await store.RequestCancellationAsync(owner, id, ct);
        return await store.GetJobAsync(owner, id, ct);
    }

    public async Task<IReadOnlyList<BatchJob>> ListAsync(int owner, string? after, int limit, CancellationToken ct)
    {
        BatchCursor? cursor = null;
        if (after != null)
        {
            var previous = await store.GetJobAsync(owner, after, ct)
                ?? throw new BatchRoutingException(404, "Batch not found.", "after");
            cursor = new(previous.CreatedAt, previous.Id);
        }
        return await store.ListJobsAsync(owner, cursor, limit, ct);
    }
}
