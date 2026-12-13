using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.Interfaces;

/// <summary>Persisted input to an Admin merge patch, captured before any fields are changed.</summary>
public sealed record ModelProviderMappingSnapshot(
    int Id, string ModelAlias, string ProviderModelId, int ProviderId, int ModelProviderTypeAssociationId,
    bool IsEnabled, int RoutingPriority, decimal RoutingWeight, string? ProviderOptions,
    DateTime CreatedAt, DateTime UpdatedAt)
{
    public static ModelProviderMappingSnapshot Capture(ModelProviderMapping mapping) =>
        new(mapping.Id, mapping.ModelAlias, mapping.ProviderModelId, mapping.ProviderId,
            mapping.ModelProviderTypeAssociationId, mapping.IsEnabled, mapping.RoutingPriority,
            mapping.RoutingWeight, mapping.ProviderOptions, mapping.CreatedAt, mapping.UpdatedAt);
}
