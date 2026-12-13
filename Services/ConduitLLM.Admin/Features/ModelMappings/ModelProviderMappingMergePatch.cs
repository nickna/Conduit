using ConduitLLM.Admin.DTOs;
using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>Pass only typed field values and their presence to the mapping write service.</summary>
internal static class ModelProviderMappingMergePatch
{
    internal static ModelProviderMappingPatch ToMappingPatch(this MergePatch<UpdateModelProviderMappingDto> patch)
    {
        var request = patch.Value;
        PatchField<T> Field<T>(string name, T value) =>
            patch.IsDefined(name) ? new PatchField<T>(value) : default;

        return new ModelProviderMappingPatch
        {
            ModelAlias = Field(nameof(request.ModelAlias), request.ModelAlias),
            ProviderModelId = Field(nameof(request.ProviderModelId), request.ProviderModelId),
            ProviderId = Field(nameof(request.ProviderId), request.ProviderId),
            ModelProviderTypeAssociationId = Field(nameof(request.ModelProviderTypeAssociationId), request.ModelProviderTypeAssociationId),
            IsEnabled = Field(nameof(request.IsEnabled), request.IsEnabled),
            Priority = Field(nameof(request.Priority), request.Priority),
            Weight = Field(nameof(request.Weight), request.Weight),
            ProviderOptions = Field(nameof(request.ProviderOptions), request.ProviderOptions)
        };
    }
}
