namespace ConduitLLM.Persistence.Interfaces;

/// <summary>Computes routing keys in input order using the mapping index's Unicode casing.</summary>
public interface IModelAliasKeyReader
{
    Task<string[]> GetKeysAsync(string[] aliases, CancellationToken cancellationToken = default);
}
