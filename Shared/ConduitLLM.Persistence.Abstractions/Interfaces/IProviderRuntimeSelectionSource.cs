namespace ConduitLLM.Configuration.Interfaces;

/// <summary>
/// Lets a provider service offer a single snapshot when it covers both of its
/// normal reads. Services with separate credential policies can keep those reads.
/// </summary>
public interface IProviderRuntimeSelectionSource
{
    /// <summary>Returns null when callers must use the service's ordinary methods.</summary>
    IProviderRuntimeSelectionReader? SelectionReader { get; }
}
