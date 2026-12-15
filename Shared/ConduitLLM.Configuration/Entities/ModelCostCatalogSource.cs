namespace ConduitLLM.Configuration.Entities;

/// <summary>
/// Records the last catalog price accepted for a specific provider identifier.
/// An absent row leaves all pre-existing or manually assigned prices under local control.
/// </summary>
public sealed class ModelCostCatalogSource
{
    public int AssociationId { get; set; }
    public int ModelCostId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Identifier { get; set; } = string.Empty;
    public string CatalogVersion { get; set; } = string.Empty;

    /// <summary>SHA-256 of the applied price, used to detect edits since the last import.</summary>
    public string Fingerprint { get; set; } = string.Empty;
}
