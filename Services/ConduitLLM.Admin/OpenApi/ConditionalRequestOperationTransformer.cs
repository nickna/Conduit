using System.Globalization;
using ConduitLLM.Admin.Filters;
using ConduitLLM.Configuration.Utilities;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Documents ETag and If-Match semantics for versioned Admin resources.</summary>
public sealed class ConditionalRequestOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var description = context.Description;
        if (!description.ActionDescriptor.EndpointMetadata.OfType<VersionedResourceMetadata>().Any() ||
            operation.Parameters?.Any(parameter => parameter.In == ParameterLocation.Path &&
                parameter.Name == VersionedResourceMetadata.IdParameter) != true)
            return Task.CompletedTask;

        operation.Responses ??= new OpenApiResponses();
        foreach (var result in description.SupportedResponseTypes)
        {
            if (result.StatusCode is < 200 or >= 300 ||
                !typeof(IVersionedRepresentation).IsAssignableFrom(result.Type) ||
                !operation.Responses.TryGetValue(result.StatusCode.ToString(CultureInfo.InvariantCulture), out var success) ||
                success is not OpenApiResponse response)
                continue;

            response.Headers ??= new Dictionary<string, IOpenApiHeader>();
            response.Headers["ETag"] = new OpenApiHeader
            {
                Description = "Strong validator for conditional resource mutations.",
                Required = true,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            };
        }

        if (!VersionedResourceMetadata.RequiresPrecondition(description.HttpMethod))
            return Task.CompletedTask;

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "If-Match",
            In = ParameterLocation.Header,
            Required = true,
            Description = "ETag returned by the latest resource read. Use * only when any current version is acceptable.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        });
        operation.Responses.TryAdd("412", new OpenApiResponse { Description = "Precondition Failed" });
        operation.Responses.TryAdd("428", new OpenApiResponse { Description = "Precondition Required" });
        return Task.CompletedTask;
    }
}
