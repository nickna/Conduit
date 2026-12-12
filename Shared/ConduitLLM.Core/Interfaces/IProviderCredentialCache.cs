namespace ConduitLLM.Core.Interfaces;

/// <summary>
/// Invalidates provider entries written by earlier Gateway versions during a rolling upgrade.
/// </summary>
public interface IProviderCache
{
    Task InvalidateProviderAsync(int providerId);
}
