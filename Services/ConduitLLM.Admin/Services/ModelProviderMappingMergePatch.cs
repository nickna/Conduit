using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Functions.Utilities;

namespace ConduitLLM.Admin.Services;

internal static class ModelProviderMappingMergePatch
{
    private static Dictionary<string, System.Text.Json.JsonElement>? GetEffectiveProviderOptions(
        MergePatch<UpdateModelProviderMappingDto> patch,
        ModelProviderMapping mapping)
    {
        patch.TryGetPatchedProperty(
            nameof(UpdateModelProviderMappingDto.ProviderOptions),
            StructuredJson.ParseObject(mapping.ProviderOptions),
            out Dictionary<string, System.Text.Json.JsonElement>? providerOptions);
        return providerOptions;
    }

    public static void Apply(MergePatch<UpdateModelProviderMappingDto> patch, ModelProviderMapping mapping)
    {
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.ModelAlias),
                mapping.ModelAlias,
                out var modelAlias))
        {
            mapping.ModelAlias = RequireText(modelAlias, "modelAlias");
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.ProviderModelId),
                mapping.ProviderModelId,
                out var providerModelId))
        {
            mapping.ProviderModelId = RequireText(providerModelId, "providerModelId");
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.ProviderId),
                mapping.ProviderId,
                out var providerId))
        {
            mapping.ProviderId = providerId;
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.ModelProviderTypeAssociationId),
                mapping.ModelProviderTypeAssociationId,
                out var associationId))
        {
            mapping.ModelProviderTypeAssociationId = associationId;
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.IsEnabled),
                mapping.IsEnabled,
                out var isEnabled))
        {
            mapping.IsEnabled = isEnabled;
        }
        if (patch.IsDefined(nameof(UpdateModelProviderMappingDto.ProviderOptions)))
        {
            mapping.ProviderOptions = StructuredJson.SerializeObject(
                GetEffectiveProviderOptions(patch, mapping));
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.Priority),
                mapping.RoutingPriority,
                out var priority))
        {
            mapping.RoutingPriority = priority;
        }
        if (patch.TryGetPatchedProperty(
                nameof(UpdateModelProviderMappingDto.Weight),
                mapping.RoutingWeight,
                out var weight))
        {
            mapping.RoutingWeight = weight;
        }
        mapping.UpdatedAt = DateTime.UtcNow;
    }

    private static string RequireText(string? value, string propertyName) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{propertyName} cannot be null or empty.")
            : value;
}
