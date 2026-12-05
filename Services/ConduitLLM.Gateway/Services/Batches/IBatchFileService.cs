using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Gateway.Services.Batches;

public sealed class BatchFileOptions
{
    public long MaxFileBytes { get; set; } = 200_000_000;
    public long MaxRequestBytes => MaxFileBytes + 1024 * 1024;
    public int MaxLineBytes { get; set; } = 4 * 1024 * 1024;
    public int RetentionDays { get; set; } = 30;
    public int CleanupIntervalMinutes { get; set; } = 60;
    public int OrphanGraceMinutes { get; set; } = 120;
}

public sealed class BatchFileException(int statusCode, string message, string? param = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string? Param { get; } = param;
}

public interface IBatchFileService
{
    Task<BatchFile> UploadAsync(int owner, string fileName, Stream input, CancellationToken ct);
    Task<BatchFile?> GetAsync(int owner, string id, CancellationToken ct);
    Task<IReadOnlyList<BatchFile>> ListAsync(int owner, string? after, int limit, bool ascending, bool? inputs, CancellationToken ct);
    Task<Stream?> OpenAsync(int owner, string id, CancellationToken ct);
    Task<bool> DeleteAsync(int owner, string id, CancellationToken ct);
}
