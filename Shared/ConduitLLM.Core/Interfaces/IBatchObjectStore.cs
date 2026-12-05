namespace ConduitLLM.Core.Interfaces;

/// <summary>Private objects only. Keys are generated internally and never served as URLs.</summary>
public interface IBatchObjectStore
{
    bool IsConfigured { get; }
    Task PutAsync(string key, Stream input, CancellationToken ct);
    /// <exception cref="FileNotFoundException">The private object is no longer available.</exception>
    /// <exception cref="IOException">The storage service could not open the object.</exception>
    Task<Stream> OpenAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
    IAsyncEnumerable<string> ListOlderThanAsync(DateTime cutoff, CancellationToken ct);
}
