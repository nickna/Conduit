using ConduitLLM.Core.OpenApi;
using System.Text.Json;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Utilities;

using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

public static class FunctionCostsEndpoints
{
    public static IEndpointRouteBuilder MapFunctionCostsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/function-costs")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("FunctionCosts");

        group.MapGet("/", List).WithName("FunctionCosts_List")
            .WithSummary("List function pricing records").ProducesInMemoryPage<FunctionCostDto>();
        group.MapGet("/{id:int}", GetById).WithName("FunctionCosts_GetById")
            .WithSummary("Get a function pricing record")
            .WithParameterDescription("id", "Identifier of the FunctionCosts resource.")
            .Produces<FunctionCostDto>().Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapGet("/configuration/{functionConfigurationId:int}", GetByConfiguration)
            .WithName("FunctionCosts_GetByConfiguration")
            .WithSummary("Get the currently effective price for a function configuration")
            .WithParameterDescription("functionConfigurationId", "Identifier of the function configuration.")
            .Produces<FunctionCostDto>().Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/", Create).WithName("FunctionCosts_Create")
            .WithSummary("Create a function pricing record")
            .Produces<FunctionCostDto>(StatusCodes.Status201Created)
            .Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapPatch("/{id:int}", Update).AcceptsJsonMergePatch<UpdateFunctionCostDto>().WithName("FunctionCosts_Update")
            .WithSummary("Update a function pricing record")
            .WithParameterDescription("id", "Identifier of the FunctionCosts resource.")
            .Produces<FunctionCostDto>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapDelete("/{id:int}", Delete).WithName("FunctionCosts_Delete")
            .WithSummary("Delete a function pricing record")
            .WithParameterDescription("id", "Identifier of the FunctionCosts resource.")
            .Produces(StatusCodes.Status204NoContent).Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/cache/clear", ClearCache).WithName("FunctionCosts_ClearCache")
            .WithSummary("Clear cached function prices")
            .Produces<FunctionCostCacheClearResultDto>();
        return app;
    }

    private static async Task<IResult> List([FromServices] IFunctionCostService service) =>
        Results.Ok((await service.ListCostsAsync()).Select(cost => cost.ToDto()).ToList());

    private static async Task<IResult> GetById(int id, [FromServices] IFunctionCostService service)
    {
        var dto = (await service.GetCostByIdAsync(id))?.ToDto();
        return dto is null ? AdminResults.NotFoundEntity("Function cost", id) : Results.Ok(dto);
    }

    private static async Task<IResult> GetByConfiguration(
        int functionConfigurationId,
        [FromServices] IFunctionCostService service)
    {
        // The Gateway can populate the shared runtime cache with just the scalar rate.
        var effective = await service.GetCostForConfigurationAsync(functionConfigurationId);
        var dto = effective is null ? null : (await service.GetCostByIdAsync(effective.Id))?.ToDto();
        return dto is null
            ? AdminResults.NotFoundEntity("Function cost for configuration", functionConfigurationId)
            : Results.Ok(dto);
    }

    internal static async Task<IResult> Create(
        [FromBody] CreateFunctionCostDto createDto,
        [FromServices] IFunctionCostService service,
        [FromServices] IFunctionConfigurationRepository configurations,
        HttpContext httpContext,
        ILoggerFactory loggerFactory)
    {
        var cost = MapToEntity(createDto);
        var error = await FunctionPrice.ValidateAndAssignAsync(cost, createDto.FunctionConfigurationIds, configurations);
        if (error is not null)
            return AdminResults.BadRequest(error);
        var id = await service.CreateCostAsync(cost);
        var dto = (await service.GetCostByIdAsync(id))?.ToDto();
        Audit(httpContext, loggerFactory, "Created", id, createDto.CostName);
        return Results.Created($"/v1/admin/function-costs/{id}", dto);
    }

    internal static async Task<IResult> Update(
        int id,
        JsonMergePatch<UpdateFunctionCostDto> patch,
        [FromServices] IFunctionCostService service,
        [FromServices] IFunctionCostRepository prices,
        [FromServices] IFunctionConfigurationRepository configurations,
        HttpContext httpContext,
        ILoggerFactory loggerFactory)
    {
        // Patch a detached copy so failed validation or persistence cannot change a cached price.
        var existing = await prices.GetByIdAsync(id);
        if (existing is null)
            return AdminResults.NotFoundEntity("Function cost", id);
        var changes = patch.Changes;
        if (changes.IsDefined(nameof(UpdateFunctionCostDto.FunctionConfigurationIds)) &&
            changes.Value.FunctionConfigurationIds is null)
            return AdminResults.BadRequest("Use an empty array to remove assignments.");

        var cost = MapToEntity(changes, existing);
        var error = await FunctionPrice.ValidateAndAssignAsync(cost, changes.Value.FunctionConfigurationIds, configurations);
        if (error is not null)
            return AdminResults.BadRequest(error);
        await service.UpdateCostAsync(cost);
        var updated = await service.GetCostByIdAsync(id);
        Audit(httpContext, loggerFactory, "Updated", id, patch.Changes.Value.CostName ?? existing.CostName);
        return Results.Ok(updated?.ToDto());
    }

    private static async Task<IResult> Delete(
        int id,
        [FromServices] IFunctionCostService service,
        HttpContext httpContext,
        ILoggerFactory loggerFactory)
    {
        var existing = await service.GetCostByIdAsync(id);
        await service.DeleteCostAsync(id);
        Audit(httpContext, loggerFactory, "Deleted", id, existing?.CostName);
        return Results.NoContent();
    }

    private static async Task<IResult> ClearCache(
        [FromServices] IFunctionCostService service,
        HttpContext httpContext,
        ILoggerFactory loggerFactory)
    {
        await service.ClearCacheAsync();
        AdminAudit.Log(httpContext, Logger(loggerFactory), "Cleared", "FunctionCostCache");
        return Results.Ok(new FunctionCostCacheClearResultDto
        {
            Message = "Function cost cache cleared successfully"
        });
    }

    private static void Audit(
        HttpContext context,
        ILoggerFactory loggerFactory,
        string operation,
        int id,
        string? costName) =>
        AdminAudit.Log(context, Logger(loggerFactory), operation, "FunctionCost", id,
            costName is null ? null : $"CostName: {LoggingSanitizer.S(costName)}");

    private static ILogger Logger(ILoggerFactory factory) =>
        factory.CreateLogger("ConduitLLM.Admin.Endpoints.FunctionCosts");

    private static FunctionCost MapToEntity(CreateFunctionCostDto dto) => new()
    {
        CostName = dto.CostName,
        ProviderType = dto.ProviderType,
        Purpose = dto.Purpose,
        Description = dto.Description,
        BaseCost = dto.BaseCost,
        PricingModel = dto.PricingModel,
        CostPerExecution = dto.CostPerExecution,
        CostPerResult = dto.CostPerResult,
        CostPerToken = dto.CostPerToken,
        CostPerMinute = dto.CostPerMinute,
        TieredPricing = StructuredJson.SerializeObject(dto.TieredPricing),
        PricingConfiguration = StructuredJson.SerializeObject(dto.PricingConfiguration),
        IsActive = dto.IsActive,
        Priority = dto.Priority,
        EffectiveDate = dto.EffectiveDate,
        ExpiryDate = dto.ExpiryDate,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    private static FunctionCost MapToEntity(MergePatch<UpdateFunctionCostDto> patch, FunctionCost existing)
    {
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.CostName), existing.CostName, out string? costName))
            existing.CostName = costName ?? throw new InvalidOperationException("costName cannot be null.");
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.Purpose), existing.Purpose, out FunctionPurpose? purpose))
            existing.Purpose = purpose;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.Description), existing.Description, out string? description))
            existing.Description = description;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.BaseCost), existing.BaseCost, out decimal? baseCost))
            existing.BaseCost = baseCost;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.PricingModel), existing.PricingModel, out FunctionPricingModel pricingModel)
            && pricingModel != existing.PricingModel)
        {
            // Changing models must not reactivate an old rate from a previous configuration.
            existing.PricingModel = pricingModel;
            existing.CostPerExecution = existing.CostPerResult = existing.CostPerToken = existing.CostPerMinute = null;
            existing.TieredPricing = existing.PricingConfiguration = null;
        }
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.CostPerExecution), existing.CostPerExecution, out decimal? perExecution))
            existing.CostPerExecution = perExecution;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.CostPerResult), existing.CostPerResult, out decimal? perResult))
            existing.CostPerResult = perResult;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.CostPerToken), existing.CostPerToken, out decimal? perToken))
            existing.CostPerToken = perToken;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.CostPerMinute), existing.CostPerMinute, out decimal? perMinute))
            existing.CostPerMinute = perMinute;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.TieredPricing),
                StructuredJson.ParseObject(existing.TieredPricing), out Dictionary<string, JsonElement>? tieredPricing))
            existing.TieredPricing = StructuredJson.SerializeObject(tieredPricing);
        if (patch.TryGetPatchedProperty(
                nameof(UpdateFunctionCostDto.PricingConfiguration),
                StructuredJson.ParseObject(existing.PricingConfiguration),
                out Dictionary<string, JsonElement>? pricingConfiguration))
        {
            existing.PricingConfiguration = StructuredJson.SerializeObject(pricingConfiguration);
        }
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.IsActive), existing.IsActive, out bool isActive))
            existing.IsActive = isActive;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.Priority), existing.Priority, out int priority))
            existing.Priority = priority;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.EffectiveDate), existing.EffectiveDate, out DateTime effectiveDate))
            existing.EffectiveDate = effectiveDate;
        if (patch.TryGetPatchedProperty(nameof(UpdateFunctionCostDto.ExpiryDate), existing.ExpiryDate, out DateTime? expiryDate))
            existing.ExpiryDate = expiryDate;
        existing.UpdatedAt = DateTime.UtcNow;
        return existing;
    }
}
