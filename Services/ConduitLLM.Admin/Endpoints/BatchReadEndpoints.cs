using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.OpenApi;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

internal static class BatchReadEndpoints
{
    internal static void MapBatchReadOperations(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).WithName("Batches_List").WithSummary("List batch jobs and settlement status")
            .WithParameterDescription("page", "One-based page number.")
            .WithParameterDescription("pageSize", "Jobs per page, from 1 through 100.")
            .WithParameterDescription("status", "Filter by worker status, including NeedsReconciliation.")
            .WithParameterDescription("from", "Inclusive job creation time.")
            .WithParameterDescription("to", "Exclusive job creation time.")
            .WithParameterDescription("providerId", "Provider instance identifier.")
            .WithParameterDescription("model", "Exact admitted model alias.")
            .WithParameterDescription("virtualKeyId", "Original virtual key identifier.")
            .WithParameterDescription("needsAttention", "Return only overdue jobs or jobs needing execution or billing reconciliation.")
            .Produces<AdminBatchPageDto>().Produces<AdminProblemDetails>(400, "application/problem+json")
            .Produces<AdminProblemDetails>(401, "application/problem+json").Produces<AdminProblemDetails>(403, "application/problem+json");
        group.MapGet("/{id}", DetailAsync).WithName("Batches_Get").WithSummary("Inspect a batch job and compare its charges")
            .WithParameterDescription("id", "Local batch identifier.")
            .Produces<AdminBatchDetailDto>().Produces<AdminProblemDetails>(404, "application/problem+json")
            .Produces<AdminProblemDetails>(401, "application/problem+json").Produces<AdminProblemDetails>(403, "application/problem+json");
    }

    private static async Task<IResult> ListAsync(HttpContext context, [FromServices] AdminBatchReadService service,
        [FromServices] ILogger<AdminBatchReadService> logger, CancellationToken ct, int page = 1, int pageSize = 25,
        string? status = null, DateTimeOffset? from = null, DateTimeOffset? to = null, int? providerId = null,
        string? model = null, int? virtualKeyId = null, bool needsAttention = false)
    {
        BatchJobState? state = null;
        if (status != null)
        {
            if (!Enum.TryParse<BatchJobState>(status, true, out var parsed) ||
                !string.Equals(parsed.ToString(), status, StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(parsed))
                return AdminResults.BadRequest("Unknown batch status.");
            state = parsed;
        }
        if (page < 1 || pageSize is < 1 or > 100 || providerId <= 0 || virtualKeyId <= 0 ||
            from >= to || model is { Length: > 500 })
            return AdminResults.BadRequest("Invalid page, time range or batch filter.");
        var result = await service.ListAsync(page, pageSize, state, from?.UtcDateTime, to?.UtcDateTime,
            providerId, model, virtualKeyId, ct, needsAttention);
        context.Response.Headers.CacheControl = "private, no-store";
        AdminAudit.Log(context, logger, "List", "Batch");
        return Results.Ok(result);
    }

    private static async Task<IResult> DetailAsync(string id, HttpContext context, [FromServices] AdminBatchReadService service,
        [FromServices] ILogger<AdminBatchReadService> logger, CancellationToken ct)
    {
        var job = await service.GetAsync(id, ct);
        context.Response.Headers.CacheControl = "private, no-store";
        if (job == null) return AdminResults.NotFound("Batch job not found.");
        AdminAudit.Log(context, logger, "Inspect", "Batch", job.Job.Id);
        return Results.Ok(job);
    }
}
