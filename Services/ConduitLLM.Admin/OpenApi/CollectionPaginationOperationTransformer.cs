using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

namespace ConduitLLM.Admin.OpenApi;

/// <summary>Publishes one envelope and query-parameter convention for collection reads.</summary>
public sealed class CollectionPaginationOperationTransformer : IOpenApiOperationTransformer
{
    public async Task TransformAsync(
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
            return;
        }

        var collection = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<AdminCollectionMetadata>().LastOrDefault();
        if (mediaType.Schema is OpenApiSchema { Type: JsonSchemaType.Array } array)
        {
            if (collection is null)
                throw new InvalidOperationException(
                    $"Declare pagination or a bounded collection for GET {context.Description.RelativePath}.");
            if (collection.IsPaged)
            {
                var pagination = await context.GetOrCreateSchemaAsync(typeof(PaginationMetadata), null, cancellationToken);
                var responseMedia = ConduitLLM.Core.OpenApi.OpenApiMediaTypeNormalizer.CopyForMutation(mediaType);
                response.Content["application/json"] = responseMedia;
                responseMedia.Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["data"] = array,
                        ["pagination"] = pagination
                    },
                    Required = new HashSet<string> { "data", "pagination" }
                };
            }
        }

        if (collection?.IsPaged == true)
        {
            AddQueryParameter(operation, "page", "1-based page number.", 1);
            AddQueryParameter(operation, "pageSize",
                $"Items per page (maximum {Pagination.DefaultMaxPageSize}).", Pagination.DefaultPageSize);
        }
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
