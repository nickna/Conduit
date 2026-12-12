using ConduitLLM.Core.OpenApi;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Models.ProviderSync;
using ConduitLLM.Core.Interfaces;

using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

public static class ProviderSyncEndpoints
{
    private const string SyncLockKey = "openrouter:metadata-sync:leader";

    public static IEndpointRouteBuilder MapProviderSyncEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/provider-sync-jobs")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("ProviderSync");
        group.MapGet("/drift", ListDrift).WithName("ProviderSync_ListDrift")
            .WithParameterDescription("status", "Filter drift items by review status.")
            .WithParameterDescription("driftType", "Filter by the type of detected configuration drift.")
            .WithSummary("List detected provider configuration drift")
            .WithParameterDescription("providerId", "Identifier of the configured provider account.")
            .WithParameterDescription("page", "Page number, starting at 1.")
            .WithParameterDescription("pageSize", "Number of records per page; values are normalized to the supported pagination range.").ProducesAdminPage<DriftItemDto>();
        group.MapGet("/drift/{id:int}", GetDrift).WithName("ProviderSync_GetDrift")
            .WithSummary("Get a provider configuration drift item")
            .WithParameterDescription("id", "Identifier of the ProviderSync resource.")
            .Produces<DriftItemDto>().Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        group.MapPost("/drift/{id:int}/apply", Apply).WithName("ProviderSync_ApplyDrift")
            .WithSummary("Apply a provider configuration drift item")
            .WithParameterDescription("id", "Identifier of the ProviderSync resource.")
            .Produces<DriftActionResultDto>();
        group.MapPost("/drift/{id:int}/dismiss", Dismiss).WithName("ProviderSync_DismissDrift")
            .WithSummary("Dismiss a provider configuration drift item")
            .WithParameterDescription("id", "Identifier of the ProviderSync resource.")
            .Produces<DriftActionResultDto>();
        group.MapPost("/drift/bulk/apply", ApplyBulk).WithName("ProviderSync_ApplyDriftBulk")
            .WithSummary("Apply multiple provider configuration drift items")
            .Produces<BulkDriftActionResponse>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapPost("/drift/bulk/dismiss", DismissBulk).WithName("ProviderSync_DismissDriftBulk")
            .WithSummary("Dismiss multiple provider configuration drift items")
            .Produces<BulkDriftActionResponse>().Produces<AdminProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        group.MapPost("/run", Run).WithName("ProviderSync_Run")
            .WithSummary("Run provider configuration synchronization")
            .Produces<ProviderSyncRunDto>().Produces<AdminProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        group.MapGet("/runs", ListRuns).WithName("ProviderSync_ListRuns")
            .WithSummary("List provider synchronization runs")
            .WithParameterDescription("page", "Page number, starting at 1.")
            .WithParameterDescription("pageSize", "Number of records per page; values are normalized to the supported pagination range.").ProducesAdminPage<ProviderSyncRunDto>();
        return app;
    }

    private static async Task<IResult> ListDrift(
        [FromServices] IAdminProviderSyncService service,
        [FromQuery] string? status,
        [FromQuery] string? driftType,
        [FromQuery] int? providerId,
        CancellationToken cancellationToken,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        var request = AdminPageRequest.From(page, pageSize, maxPageSize: 200);
        var (items, totalCount) = await service.GetDriftItemsAsync(
            status, driftType, providerId, request.Page, request.PageSize, cancellationToken);
        return Results.Ok(request.Result(items, totalCount));
    }

    private static async Task<IResult> GetDrift(int id, [FromServices] IAdminProviderSyncService service)
    {
        var item = await service.GetDriftItemAsync(id);
        return item is null ? AdminResults.NotFoundEntity("Drift item", id) : Results.Ok(item);
    }

    private static async Task<IResult> Apply(
        int id,
        [FromServices] IAdminProviderSyncService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var result = await service.ApplyAsync(id, CurrentActor(context));
        AdminAudit.Log(context, Logger(loggerFactory), "AppliedDrift", "ProviderMetadataDriftItem", id,
            result.Success ? "applied" : result.Error);
        return Results.Ok(result);
    }

    private static async Task<IResult> Dismiss(
        int id,
        [FromServices] IAdminProviderSyncService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        var result = await service.DismissAsync(id, CurrentActor(context));
        AdminAudit.Log(context, Logger(loggerFactory), "DismissedDrift", "ProviderMetadataDriftItem", id);
        return Results.Ok(result);
    }

    private static async Task<IResult> ApplyBulk(
        [FromBody] BulkDriftActionRequest request,
        [FromServices] IAdminProviderSyncService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return AdminResults.BadRequest("No drift item ids provided.");
        }
        var result = await service.ApplyBulkAsync(request.Ids, CurrentActor(context));
        AdminAudit.LogBulk(context, Logger(loggerFactory), "BulkAppliedDrift", "ProviderMetadataDriftItem",
            result.SucceededCount, result.FailedCount);
        return Results.Ok(result);
    }

    private static async Task<IResult> DismissBulk(
        [FromBody] BulkDriftActionRequest request,
        [FromServices] IAdminProviderSyncService service,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return AdminResults.BadRequest("No drift item ids provided.");
        }
        var result = await service.DismissBulkAsync(request.Ids, CurrentActor(context));
        AdminAudit.LogBulk(context, Logger(loggerFactory), "BulkDismissedDrift", "ProviderMetadataDriftItem",
            result.SucceededCount, result.FailedCount);
        return Results.Ok(result);
    }

    internal static async Task<IResult> Run(
        [FromServices] IOpenRouterDriftDetectionService detectionService,
        [FromServices] IDistributedLockProvider lockService,
        HttpContext context,
        ILoggerFactory loggerFactory)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
            context.RequestServices.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? CancellationToken.None);
        await using var lockHandle = await lockService.TryAcquireAsync(SyncLockKey, TimeSpan.Zero, request.Token);
        if (lockHandle is null)
        {
            return AdminResults.Conflict("A sync is already in progress.");
        }
        using var work = lockHandle.CreateOperationCancellation(request.Token, TimeSpan.FromMinutes(15));
        work.Token.ThrowIfCancellationRequested();
        var run = await detectionService.RunSyncAsync("Manual", work.Token);
        work.Token.ThrowIfCancellationRequested();
        AdminAudit.Log(context, Logger(loggerFactory), "RanSync", "ProviderMetadataSyncRun", run.Id,
            $"Status: {run.Status}");
        return Results.Ok(run);
    }

    private static async Task<IResult> ListRuns(
        [FromServices] IAdminProviderSyncService service,
        CancellationToken cancellationToken,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25)
    {
        var request = AdminPageRequest.From(page, pageSize, defaultPageSize: 25);
        var (items, totalCount) = await service.GetSyncRunsAsync(request.Page, request.PageSize, cancellationToken);
        return Results.Ok(request.Result(items, totalCount));
    }

    private static string CurrentActor(HttpContext context) => context.User.Identity?.Name ?? "admin";
    private static ILogger Logger(ILoggerFactory factory) =>
        factory.CreateLogger("ConduitLLM.Admin.Endpoints.ProviderSync");
}
