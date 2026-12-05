using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Core.Interfaces;

/// <summary>Resolve the exact account for a unit of work, including after a worker restart.</summary>
public interface IBatchProviderClientFactory
{
    Task<IBatchProviderClient> CreateAsync(BatchProviderAccount account, CancellationToken cancellationToken = default);
    /// <summary>Bind a persisted job and restore its original model alias in both result download paths.</summary>
    Task<IBatchProviderClient> CreateForJobAsync(BatchJob job, CancellationToken cancellationToken = default);
}

/// <summary>
/// A terminal file can contain valid billable results after a damaged row. Report each
/// skipped physical line for reconciliation. Transport errors still interrupt enumeration.
/// </summary>
public interface IRecoverableBatchResults
{
    IAsyncEnumerable<BatchProviderRow> ReadAvailableResultsAsync(string fileId, Action<int> invalidLine,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Provider operations for one account. IDs belong to the upstream service. The caller
/// owns input and destination streams and schedules retries using the reported failure kind.
/// </summary>
public interface IBatchProviderClient
{
    BatchProviderCapabilities Capabilities { get; }
    Task<BatchProviderFile> UploadAsync(Stream input, long bytes, CancellationToken cancellationToken = default);
    Task<BatchProviderJob> CreateAsync(BatchSubmission submission, CancellationToken cancellationToken = default);
    Task<BatchProviderJob> GetAsync(string jobId, CancellationToken cancellationToken = default);
    Task<BatchProviderJob> CancelAsync(string jobId, CancellationToken cancellationToken = default);
    Task DownloadFileAsync(string fileId, Stream destination, CancellationToken cancellationToken = default);
    IAsyncEnumerable<BatchProviderRow> ReadResultsAsync(string fileId, CancellationToken cancellationToken = default);
    Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default);
}
