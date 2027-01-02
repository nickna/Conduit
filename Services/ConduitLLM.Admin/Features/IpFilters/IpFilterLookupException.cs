namespace ConduitLLM.Admin.Services;

/// <summary>
/// Signals that the IP filter policy could not be read from the repository. It is not an
/// <see cref="InvalidOperationException"/>, so the shared exception mapper returns 500 rather than 400.
/// </summary>
internal sealed class IpFilterLookupException : Exception
{
    public IpFilterLookupException(Exception innerException)
        : base("The IP filter policy could not be read", innerException)
    {
    }
}
