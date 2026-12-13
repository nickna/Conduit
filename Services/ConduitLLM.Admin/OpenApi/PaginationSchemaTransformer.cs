using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Keep the required members when a route moves from an inline page to a typed page.</summary>
public sealed class PaginationSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(PaginationMetadata))
            schema.Required = new HashSet<string> { "page", "pageSize", "totalItems", "totalPages" };
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PagedResult<>))
            schema.Required = new HashSet<string> { "data", "pagination" };
        return Task.CompletedTask;
    }
}
