using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Publishes one envelope and query-parameter convention for collection reads.</summary>
public sealed class CollectionPaginationOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.HttpMethod != "GET" ||
            operation.Responses is null ||
            !operation.Responses.TryGetValue("200", out var success) ||
            success is not OpenApiResponse response ||
            response.Content is null ||
            !response.Content.TryGetValue("application/json", out var mediaType))
        {
            return Task.CompletedTask;
        }

        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.Contains(AdminCollectionResponse.FixedArray))
            return Task.CompletedTask;

        if (mediaType.Schema?.Type == JsonSchemaType.Array)
            throw new InvalidOperationException($"Declare a page or a fixed array for {operation.OperationId}.");

        var inline = metadata.Contains(AdminCollectionResponse.InlinePage);
        if (!inline && !metadata.Contains(AdminCollectionResponse.NamedPage))
            return Task.CompletedTask;

        AddQueryParameter(operation, "page", "1-based page number.", 1);
        AddQueryParameter(operation, "pageSize", $"Items per page (maximum {Pagination.DefaultMaxPageSize}).", Pagination.DefaultPageSize);
        if (!inline)
            return Task.CompletedTask;

        // Keep the original required properties without changing named PagedResult schemas
        // shared by endpoints with typed query parameters (including /models/paged).
        if (mediaType.Schema?.Properties is not { } properties ||
            !properties.TryGetValue("data", out var array) ||
            !properties.TryGetValue("pagination", out var pagination) ||
            pagination.Properties is null)
            throw new InvalidOperationException($"Missing page properties for {operation.OperationId}.");

        var responseMedia = ConduitLLM.Core.OpenApi.OpenApiMediaTypeNormalizer.CopyForMutation(mediaType);
        response.Content["application/json"] = responseMedia;
        responseMedia.Schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["data"] = array,
                ["pagination"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = pagination.Properties,
                    Required = new HashSet<string> { "page", "pageSize", "totalItems", "totalPages" }
                }
            },
            Required = new HashSet<string> { "data", "pagination" }
        };

        return Task.CompletedTask;
    }

    private static void AddQueryParameter(OpenApiOperation operation, string name, string description, int defaultValue)
    {
        operation.Parameters ??= [];
        if (operation.Parameters.OfType<OpenApiParameter>().Any(parameter => parameter.Name == name))
            return;

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Query,
            Required = false,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Format = "int32",
                Default = JsonValue.Create(defaultValue)
            }
        });
    }
}
