using ConduitLLM.Core.OpenApi;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence;
using ConduitLLM.Core.Extensions;

using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

public static class FunctionExecutionsEndpoints
{
    public static IEndpointRouteBuilder MapFunctionExecutionsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/function-executions")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("FunctionExecutions");

        group.MapGet("/{id:guid}", GetById).WithName("FunctionExecutions_GetById")
            .WithSummary("Get a function execution")
            .WithParameterDescription("id", "Identifier of the FunctionExecutions resource.")
            .Produces<AdminFunctionExecutionDto>().Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapGet("/virtual-keys/{virtualKeyId:int}", GetByVirtualKey)
            .WithName("FunctionExecutions_GetByVirtualKey")
            .WithSummary("List function executions for a virtual key")
            .WithParameterDescription("virtualKeyId", "Identifier of the virtual key.").ProducesAdminPage<AdminFunctionExecutionDto>();
        group.MapGet("/configuration/{functionConfigurationId:int}", GetByConfiguration)
            .WithName("FunctionExecutions_GetByConfiguration")
            .WithSummary("List function executions for a configuration")
            .WithParameterDescription("functionConfigurationId", "Identifier of the function configuration.").ProducesAdminPage<AdminFunctionExecutionDto>();
        group.MapGet("/state/{state}", GetByState).WithName("FunctionExecutions_GetByState")
            .WithSummary("List function executions in a given state")
            .WithParameterDescription("state", "Execution or task state to filter by.")
            .ProducesAdminPage<AdminFunctionExecutionDto>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapGet("/expired-leases", GetExpiredLeases).WithName("FunctionExecutions_GetExpiredLeases")
            .WithSummary("List function executions with expired leases")
            .ProducesAdminPage<AdminFunctionExecutionDto>();
        group.MapGet("/ready-for-retry", GetReadyForRetry).WithName("FunctionExecutions_GetReadyForRetry")
            .WithSummary("List function executions ready for retry")
            .ProducesAdminPage<AdminFunctionExecutionDto>();
        group.MapGet("/cleanup", PreviewCleanup).WithName("FunctionExecutions_PreviewCleanup")
            .WithSummary("Count old terminal executions eligible for cleanup within the selected scope.")
            .WithParameterDescription("olderThanDays", "Minimum record age in days for cleanup.")
            .WithParameterDescription("functionConfigurationId", "Limit cleanup to this configuration.")
            .WithParameterDescription("state", "Limit cleanup to this execution state.")
            .Produces<FunctionExecutionCleanupPreviewDto>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapDelete("/cleanup", Cleanup).WithName("FunctionExecutions_Cleanup")
            .WithSummary("Delete old terminal executions without a lease or scheduled retry.")
            .WithParameterDescription("olderThanDays", "Minimum record age in days for cleanup.")
            .WithParameterDescription("functionConfigurationId", "Limit cleanup to this configuration.")
            .WithParameterDescription("state", "Limit cleanup to this execution state.")
            .WithParameterDescription("cutoff", "Exact UTC cutoff returned by the preview.")
            .WithParameterDescription("expectedCount", "Roll back if the affected count differs from the preview.")
            .Produces<AdminProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")
            .Produces<FunctionExecutionCleanupResultDto>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        return app;
    }

    private static async Task<IResult> GetById(Guid id, [FromServices] IFunctionExecutionRepository repository)
    {
        var execution = await repository.GetByIdAsync(id);
        return execution is null
            ? AdminResults.NotFoundEntity("Function execution", id)
            : Results.Ok(execution.ToDto());
    }

    private static Task<IResult> GetByVirtualKey(
        int virtualKeyId, HttpContext context, [FromServices] IFunctionExecutionRepository repository) =>
        GetPage(context, repository, new FunctionExecutionFilter.ByVirtualKey(virtualKeyId));

    private static Task<IResult> GetByConfiguration(
        int functionConfigurationId, HttpContext context, [FromServices] IFunctionExecutionRepository repository) =>
        GetPage(context, repository, new FunctionExecutionFilter.ByConfiguration(functionConfigurationId));

    private static Task<IResult> GetByState(
        string state, HttpContext context, [FromServices] IFunctionExecutionRepository repository) =>
        Enum.TryParse<ExecutionState>(state, true, out var parsedState)
            ? GetPage(context, repository, new FunctionExecutionFilter.ByState(parsedState))
            : Task.FromResult(AdminResults.BadRequest($"Invalid execution state: {state}"));

    private static Task<IResult> GetExpiredLeases(HttpContext context, [FromServices] IFunctionExecutionRepository repository) =>
        GetPage(context, repository, new FunctionExecutionFilter.ExpiredLeases());

    private static Task<IResult> GetReadyForRetry(HttpContext context, [FromServices] IFunctionExecutionRepository repository) =>
        GetPage(context, repository, new FunctionExecutionFilter.ReadyForRetry());

    private static async Task<IResult> GetPage(
        HttpContext context, IFunctionExecutionRepository repository, FunctionExecutionFilter filter)
    {
        var page = AdminPageRequest.From(context.Request);
        var (items, total) = await repository.GetHistoryPageAsync(
            filter, page.Page, page.PageSize, context.RequestAborted);
        return Results.Ok(page.Result(items.ConvertAll(execution => execution.ToDto()), total));
    }

    private static FunctionExecutionCleanup? CleanupScope(
        int olderThanDays, int? configurationId, string? state, DateTimeOffset? cutoff = null)
    {
        var now = DateTime.UtcNow;
        if (olderThanDays < 1 || olderThanDays > (now - DateTime.MinValue).Days || configurationId is <= 0)
            return null;
        var latest = now.AddDays(-olderThanDays);
        if (cutoff?.UtcDateTime > latest)
            return null;
        ExecutionState? filter = null;
        if (state is not null)
        {
            if (!Enum.TryParse<ExecutionState>(state, true, out var parsed) || !Enum.IsDefined(parsed))
                return null;
            filter = parsed;
        }
        return new(cutoff?.UtcDateTime ?? latest, configurationId, filter);
    }

    private static async Task<IResult> PreviewCleanup(
        [FromServices] IFunctionExecutionRepository repository, HttpContext context,
        [FromQuery] int olderThanDays = 30, [FromQuery] int? functionConfigurationId = null, [FromQuery] string? state = null)
    {
        var scope = CleanupScope(olderThanDays, functionConfigurationId, state);
        if (scope is null)
            return AdminResults.BadRequest("Invalid retention period, configuration or execution state.");
        var count = await repository.CountForCleanupAsync(scope, context.RequestAborted);
        return Results.Ok(new FunctionExecutionCleanupPreviewDto(scope.Cutoff, count));
    }

    private static async Task<IResult> Cleanup(
        [FromServices] IFunctionExecutionRepository repository,
        HttpContext httpContext,
        ILoggerFactory loggerFactory,
        [FromQuery] int olderThanDays = 30, [FromQuery] int? functionConfigurationId = null,
        [FromQuery] string? state = null, [FromQuery] DateTimeOffset? cutoff = null, [FromQuery] int? expectedCount = null)
    {
        var scope = CleanupScope(olderThanDays, functionConfigurationId, state, cutoff);
        if (scope is null || expectedCount is < 0)
            return AdminResults.BadRequest("Invalid retention period, configuration, execution state or preview.");
        var deletedCount = await repository.DeleteOldExecutionsAsync(scope, expectedCount, httpContext.RequestAborted);
        if (!deletedCount.HasValue)
            return AdminResults.Conflict("The execution history changed. Preview the cleanup again.");
        AdminAudit.Log(
            httpContext,
            loggerFactory.CreateLogger("ConduitLLM.Admin.Endpoints.FunctionExecutions"),
            "Cleanup",
            "FunctionExecution",
            detail: $"Cutoff: {scope.Cutoff:o}, Configuration: {scope.ConfigurationId}, State: {scope.State}, DeletedCount: {deletedCount}");
        return Results.Ok(new FunctionExecutionCleanupResultDto
        {
            DeletedCount = deletedCount.Value,
            Message = $"Deleted {deletedCount} executions older than {olderThanDays} days"
        });
    }
}
