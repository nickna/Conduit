using System.Reflection;
using System.Text.Json;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>Bind the published DTO and capture presence before discarding the HTTP document.</summary>
internal sealed record ModelProviderMappingMergePatch(ModelProviderMappingPatch Value)
{
    public static ValueTask<ModelProviderMappingMergePatch> BindAsync(HttpContext context, ParameterInfo parameter) =>
        JsonMergePatchBody.ReadAsync(context, Parse);

    internal static ModelProviderMappingMergePatch Parse(JsonElement document, JsonSerializerOptions options)
    {
        var fields = new JsonMergePatchBody(document, options);
        var request = fields.Deserialize<UpdateModelProviderMappingDto>();
        PatchField<T> Field<T>(string name, T value) =>
            fields.TryGetProperty(name, out _) ? new PatchField<T>(value) : default;

        return new(new ModelProviderMappingPatch
        {
            ModelAlias = Field(nameof(request.ModelAlias), request.ModelAlias),
            ProviderModelId = Field(nameof(request.ProviderModelId), request.ProviderModelId),
            ProviderId = Field(nameof(request.ProviderId), request.ProviderId),
            ModelProviderTypeAssociationId = Field(nameof(request.ModelProviderTypeAssociationId), request.ModelProviderTypeAssociationId),
            IsEnabled = Field(nameof(request.IsEnabled), request.IsEnabled),
            Priority = Field(nameof(request.Priority), request.Priority),
            Weight = Field(nameof(request.Weight), request.Weight),
            ProviderOptions = Field(nameof(request.ProviderOptions), request.ProviderOptions)
        });
    }
}
