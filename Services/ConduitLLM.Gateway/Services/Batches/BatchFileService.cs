using System.Buffers;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

internal sealed class BatchFileService(
    IBatchRuntimeStore store, IBatchObjectStore objects, BatchJsonlProcessor jsonl,
    IOptions<BatchFileOptions> options, IOptions<BatchAdmissionLimits> admission,
    ILogger<BatchFileService> logger, TimeProvider? clock = null) : IBatchFileService
{
    private readonly BatchFileOptions _options = options.Value;
    private readonly BatchAdmissionLimits _limits = admission.Value;

    public async Task<BatchFile> UploadAsync(int owner, string fileName, Stream input, CancellationToken ct)
    {
        RequireStorage();
        // Keep the original bytes on private temporary disk. The OS releases the file
        // on disconnect or process termination. Never use the supplied name as a path.
        var settings = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan
        };
        if (OperatingSystem.IsWindows())
            settings.Options |= FileOptions.DeleteOnClose;
        else
            settings.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var staged = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), settings);
        if (!OperatingSystem.IsWindows()) File.Delete(staged.Name); // Unlink now, even a crash closes the last handle.
        await StageAsync(input, staged, ct);
        staged.Position = 0;
        try
        {
            await jsonl.ValidateAsync(staged, _options.MaxLineBytes, ct);
        }
        catch (BatchInputException ex)
        {
            throw new BatchFileException(ex.TooLarge ? 413 : 400, ex.Message, "file");
        }

        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var file = new BatchFile
        {
            Id = $"file-{Guid.NewGuid():N}", ObjectKey = Guid.NewGuid().ToString("N"),
            VirtualKeyId = owner, Purpose = BatchFilePurpose.Input, FileName = fileName,
            SizeBytes = staged.Length, CreatedAt = now, ExpiresAt = now.AddDays(_options.RetentionDays)
        };
        staged.Position = 0;
        try
        {
            await objects.PutAsync(file.ObjectKey, staged, ct);
        }
        catch (Exception ex)
        {
            // No metadata write was attempted. Even a lost PUT acknowledgement is safe to clean up.
            await PurgeAsync(file.ObjectKey);
            if (ct.IsCancellationRequested) throw;
            throw StorageUnavailable(ex);
        }

        // A DB timeout or disconnect can hide a committed admission. Only the fenced
        // sweeper can safely remove the object after an unknown commit outcome.
        if (await store.TryCreateFileAsync(file, _limits.MaxStoredBytesPerKey, _limits.MaxFilesPerKey, ct))
            return file;

        await PurgeAsync(file.ObjectKey);
        throw new BatchFileException(429, "The virtual key has reached its batch file or storage limit.", "file");
    }

    private async Task StageAsync(Stream input, Stream output, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long remaining = _options.MaxFileBytes;
            while (true)
            {
                int count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining + 1)), ct);
                if (count == 0) return;
                if (count > remaining)
                    throw new BatchFileException(413, "The upload exceeds the batch file size limit.", "file");
                remaining -= count;
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    public Task<BatchFile?> GetAsync(int owner, string id, CancellationToken ct) => store.GetFileAsync(owner, id, ct);

    public async Task<IReadOnlyList<BatchFile>> ListAsync(int owner, string? after, int limit, bool ascending,
        bool? inputs, CancellationToken ct)
    {
        BatchCursor? cursor = null;
        if (after != null)
        {
            var file = await GetAsync(owner, after, ct) ?? throw new BatchFileException(404, "File not found.", "after");
            cursor = new BatchCursor(file.CreatedAt, file.Id);
        }
        return await store.ListFilesAsync(owner, cursor, limit, ascending, inputs, ct);
    }

    public async Task<Stream?> OpenAsync(int owner, string id, CancellationToken ct)
    {
        var file = await GetAsync(owner, id, ct);
        if (file == null) return null;
        RequireStorage();
        try
        {
            return await objects.OpenAsync(file.ObjectKey, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (await GetAsync(owner, id, ct) == null) return null;
            throw StorageUnavailable(ex);
        }
    }

    public async Task<bool> DeleteAsync(int owner, string id, CancellationToken ct)
    {
        var file = await GetAsync(owner, id, ct);
        if (file == null) return false;
        RequireStorage();
        if (!await store.TryDeleteFileAsync(owner, id, ct))
        {
            if (await GetAsync(owner, id, ct) == null) return false;
            throw new BatchFileException(409, "An active batch still references this file.", "file_id");
        }
        await PurgeAsync(file.ObjectKey);
        return true;
    }

    private void RequireStorage()
    {
        if (!objects.IsConfigured)
            throw new BatchFileException(503, "Private batch storage is not configured.");
    }

    private BatchFileException StorageUnavailable(Exception ex)
    {
        logger.LogWarning("Private batch storage failed ({FailureType})", ex.GetType().Name);
        return new BatchFileException(503, "Private batch storage is temporarily unavailable.");
    }

    private async Task PurgeAsync(string key)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await objects.DeleteAsync(key, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Batch object deletion deferred to cleanup ({FailureType})", ex.GetType().Name);
        }
    }
}
