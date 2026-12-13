using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Core.OpenApi;

using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

internal static class ModelMappingsFeature
{
    // OpenAPI export registers only the HTTP handler. Runtime also supplies its backing service.
    internal static IServiceCollection AddModelMappingEndpoints(this IServiceCollection services) =>
        services.AddScoped<ModelProviderMappingEndpoints>();

    internal static IServiceCollection AddModelMappingServices(this IServiceCollection services) =>
        services.AddScoped<IAdminModelProviderMappingService, AdminModelProviderMappingService>();

    internal static IEndpointRouteBuilder MapModelMappings(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/model-provider-mappings")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("Model Provider Mappings");

        group.MapGet("/", ([FromServices] ModelProviderMappingEndpoints e) => e.GetAllMappings()).WithName("ModelProviderMapping_GetAll")
            .WithCollectionPagination()
            .WithSummary("Gets all model provider mappings").Produces<IEnumerable<ModelProviderMappingDto>>();
        group.MapGet("/{id}", ([FromServices] ModelProviderMappingEndpoints e, int id) => e.GetMappingById(id)).WithName("ModelProviderMapping_GetById")
            .WithSummary("Gets a specific model provider mapping by ID")
            .WithParameterDescription("id", "The ID of the mapping to retrieve").Produces<ModelProviderMappingDto>().Produces(StatusCodes.Status404NotFound);
        group.MapPost("/", ([FromServices] ModelProviderMappingEndpoints e, CreateModelProviderMappingDto dto) => e.CreateMapping(dto)).WithName("ModelProviderMapping_Create")
            .WithSummary("Creates a new model provider mapping").Produces<ModelProviderMappingDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status409Conflict);
        group.MapPatch("/{id}", ([FromServices] ModelProviderMappingEndpoints e, int id, ModelProviderMappingMergePatch patch) => e.UpdateMapping(id, patch.Value)).AcceptsJsonMergePatch<UpdateModelProviderMappingDto>().WithName("ModelProviderMapping_Update")
            .WithSummary("Updates an existing model provider mapping")
            .WithParameterDescription("id", "The ID of the mapping to update").Produces<ModelProviderMappingDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict);
        group.MapDelete("/{id}", ([FromServices] ModelProviderMappingEndpoints e, int id) => e.DeleteMapping(id)).WithName("ModelProviderMapping_Delete")
            .WithSummary("Deletes a model provider mapping")
            .WithParameterDescription("id", "The ID of the mapping to delete").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/providers", ([FromServices] ModelProviderMappingEndpoints e) => e.GetProviders()).WithName("ModelProviderMapping_GetProviders")
            .WithCollectionPagination()
            .WithSummary("Gets all available providers").Produces<IEnumerable<ProviderDto>>();
        group.MapPost("/bulk/preview", ([FromServices] ModelProviderMappingEndpoints e, BulkModelMappingPreviewRequest d) => e.PreviewBulkMappings(d)).WithName("ModelProviderMapping_PreviewBulk")
            .WithSummary("Resolves model associations and conflicts before bulk creation.").Produces<BulkModelMappingPreviewResponse>().Produces(StatusCodes.Status400BadRequest);
        group.MapPost("/bulk", ([FromServices] ModelProviderMappingEndpoints e, BulkModelMappingCreateRequest d) => e.CreateBulkMappings(d)).WithName("ModelProviderMapping_CreateBulk")
            .WithSummary("Resolve and create multiple model provider mappings")
            .WithDescription("Uses partial-success semantics. Equivalent existing mappings satisfy retries without creating duplicates.")
            .Produces<BulkModelMappingCreateResponse>().Produces(StatusCodes.Status400BadRequest);
        group.MapPost("/bulk/delete", ([FromServices] ModelProviderMappingEndpoints e, List<int> ids) => e.DeleteBulkMappings(ids)).WithName("ModelProviderMapping_DeleteBulk")
            .WithSummary("Deletes multiple model provider mappings in a single operation").Produces<BulkDeleteResult>().Produces(StatusCodes.Status400BadRequest);
        group.MapPost("/bulk/enable", ([FromServices] ModelProviderMappingEndpoints e, List<int> ids) => e.EnableBulkMappings(ids)).WithName("ModelProviderMapping_EnableBulk")
            .WithSummary("Enables multiple model provider mappings in a single operation").Produces<BulkUpdateResult>().Produces(StatusCodes.Status400BadRequest);
        group.MapPost("/bulk/disable", ([FromServices] ModelProviderMappingEndpoints e, List<int> ids) => e.DisableBulkMappings(ids)).WithName("ModelProviderMapping_DisableBulk")
            .WithSummary("Disables multiple model provider mappings in a single operation").Produces<BulkUpdateResult>().Produces(StatusCodes.Status400BadRequest);
        return app;
    }

    // Reuse the models group so these routes inherit its authorization, logging and OpenAPI tag.
    internal static void MapScopedModelMappings(this RouteGroupBuilder group)
    {
        group.MapGet("/{id:int}/provider-mappings", ([FromServices] ModelEndpoints endpoints, int id) => endpoints.GetModelProviderMappings(id))
            .WithName("Model_GetProviderMappings")
            .WithCollectionPagination()
            .WithSummary("Gets all provider mappings for a specific model")
            .WithParameterDescription("id", "The model ID").Produces<IEnumerable<ModelProviderMappingDto>>().Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{id:int}/provider-mappings", ([FromServices] ModelEndpoints endpoints, int id, ModelProviderMappingDto dto) => endpoints.CreateModelProviderMapping(id, dto))
            .WithName("Model_CreateProviderMapping")
            .WithSummary("Creates a new provider mapping for a specific model")
            .WithParameterDescription("id", "The model ID").Produces<ModelProviderMappingDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict);
        group.MapPatch("/{id:int}/provider-mappings/{mappingId:int}", ([FromServices] ModelEndpoints endpoints, int id, int mappingId, ModelProviderMappingMergePatch patch) => endpoints.UpdateModelProviderMapping(id, mappingId, patch.Value))
            .AcceptsJsonMergePatch<UpdateModelProviderMappingDto>()
            .WithName("Model_UpdateProviderMapping")
            .WithParameterDescription("mappingId", "Filter analytics by model-provider mapping identifier.")
            .WithSummary("Updates a provider mapping for a specific model")
            .WithParameterDescription("id", "The model ID")
            .WithParameterDescription("mappingId", "The mapping ID").Produces<ModelProviderMappingDto>()
            .Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict);
        group.MapDelete("/{id:int}/provider-mappings/{mappingId:int}", ([FromServices] ModelEndpoints endpoints, int id, int mappingId) => endpoints.DeleteModelProviderMapping(id, mappingId))
            .WithName("Model_DeleteProviderMapping")
            .WithParameterDescription("mappingId", "Filter analytics by model-provider mapping identifier.")
            .WithSummary("Deletes a provider mapping for a specific model")
            .WithParameterDescription("id", "The model ID")
            .WithParameterDescription("mappingId", "The mapping ID to delete").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
    }
}
