using ConduitLLM.Admin.Models.Models;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Core.Events;

namespace ConduitLLM.Admin.Services;

/// <summary>Provider-specific overrides and their cache notification, shared by manual edits and sync.</summary>
internal static class ModelIdentifierChanges
{
    public static void ApplyOverrides(ModelProviderTypeAssociation identifier, MergePatch<ModelIdentifierRequestDto> patch)
    {
        var dto = patch.Value;
        if (patch.IsDefined(nameof(dto.MaxInputTokens)))
            identifier.MaxInputTokens = dto.MaxInputTokens;
        if (patch.IsDefined(nameof(dto.MaxOutputTokens)))
            identifier.MaxOutputTokens = dto.MaxOutputTokens;
        if (patch.IsDefined(nameof(dto.SpeedScore)))
            identifier.SpeedScore = dto.SpeedScore;
        if (patch.IsDefined(nameof(dto.QualityScore)))
            identifier.QualityScore = dto.QualityScore;
        if (patch.IsDefined(nameof(dto.ProviderVariation)))
            identifier.ProviderVariation = dto.ProviderVariation;
        if (patch.IsDefined(nameof(dto.InputModalities)))
            identifier.InputModalitiesJson = ModelModalities.Serialize(dto.InputModalities);
        if (patch.IsDefined(nameof(dto.OutputModalities)))
            identifier.OutputModalitiesJson = ModelModalities.Serialize(dto.OutputModalities);
        if (patch.IsDefined(nameof(dto.CapabilitySource)))
            identifier.CapabilitySource = dto.CapabilitySource;
        if (patch.IsDefined(nameof(dto.CapabilitiesLastVerifiedAt)))
            identifier.CapabilitiesLastVerifiedAt = dto.CapabilitiesLastVerifiedAt;

        // Operational capabilities are a nested merge patch. Scalar fields and arrays replace their values.
        if (patch.TryGetPatchedProperty(nameof(dto.OperationalCapabilities),
                ModelCapabilityResolver.DeserializeOverrides(identifier.OperationalCapabilitiesJson),
                out ProviderOperationalCapabilities? capabilities))
            identifier.OperationalCapabilitiesJson = ModelCapabilityResolver.SerializeOverrides(capabilities);
    }

    public static ModelUpdated Changed(Model model, string changeType) =>
        new ModelUpdated
        {
            ModelId = model.Id,
            ModelName = model.Name,
            ModelSeriesId = model.ModelSeriesId,
            ChangeType = $"Identifier{changeType}",
            ChangedProperties =
            [
                "InputModalities",
                "OutputModalities",
                "OperationalCapabilities",
                "MaxInputTokens",
                "MaxOutputTokens"
            ]
        };
}
