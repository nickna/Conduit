using System.Text.Json;

using ConduitLLM.Configuration.DTOs.VirtualKey;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Describes structured JSON object dictionaries as open-ended objects for SDKs.</summary>
public sealed class StructuredJsonSchemaTransformer : IOpenApiSchemaTransformer
{
    public async Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.JsonTypeInfo.Type == typeof(Dictionary<string, JsonElement>) ||
            context.JsonPropertyInfo?.PropertyType == typeof(Dictionary<string, JsonElement>))
        {
            schema.Type = JsonSchemaType.Object;
            schema.AdditionalPropertiesAllowed = true;
            schema.AdditionalProperties = new OpenApiSchema();
        }

        // The alias-preserving JSON converter hides the dictionary's value type from OpenAPI.
        if (schema.Properties?.ContainsKey("modelRateLimits") == true &&
            context.JsonTypeInfo.Properties.Any(property => property.PropertyType == typeof(Dictionary<string, ModelRateLimitDto>)))
        {
            schema.Properties["modelRateLimits"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object | JsonSchemaType.Null,
                AdditionalProperties = await context.GetOrCreateSchemaAsync(typeof(ModelRateLimitDto), null, cancellationToken)
            };
        }
    }
}
