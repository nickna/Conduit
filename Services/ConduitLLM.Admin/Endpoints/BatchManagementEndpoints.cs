using System.Net;

using Amazon.S3;

using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.OpenApi;

using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>Deployment operators only. All file and job authorities are resolved on the server.</summary>
public static class BatchManagementEndpoints
{
    public static IEndpointRouteBuilder MapAdminBatchEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/batches").RequireAuthorization("MasterKeyPolicy")
            .WithTags("Batches");
        group.MapBatchReadOperations();
        group.MapPost("/{id}/cancel", Cancel).WithName("Batches_Cancel")
            .WithSummary("Request batch cancellation")
            .WithDescription("Records a cancellation request for the existing worker. A repeated request is accepted until the job is terminal. Incurred usage remains billable.")
            .WithParameterDescription("id", "Local Conduit batch ID.")
            .Produces<AdminBatchCancellationDto>(StatusCodes.Status202Accepted)
            .Produces<AdminProblemDetails>(401, "application/problem+json").Produces<AdminProblemDetails>(403, "application/problem+json")
            .Produces<AdminProblemDetails>(404, "application/problem+json").Produces<AdminProblemDetails>(409, "application/problem+json");
        group.MapGet("/{id}/files/{kind}", Download).WithName("Batches_Download")
            .WithSummary("Download a retained batch file")
            .WithDescription("Streams the private input, output or error JSONL attached to this batch. Expired, deleted or absent files return 404.")
            .WithParameterDescription("id", "Local Conduit batch ID.")
            .WithParameterDescription("kind", "One of input, output or error.")
            .Produces<byte[]>(StatusCodes.Status200OK, "application/octet-stream")
            .Produces<AdminProblemDetails>(400, "application/problem+json")
            .Produces<AdminProblemDetails>(401, "application/problem+json").Produces<AdminProblemDetails>(403, "application/problem+json")
            .Produces<AdminProblemDetails>(404, "application/problem+json").Produces<AdminProblemDetails>(503, "application/problem+json");
        return app;
    }

    private static async Task<IResult> Cancel(string id, HttpContext context, [FromServices] IAdminBatchActions actions,
        [FromServices] ILoggerFactory logs, CancellationToken ct)
    {
        var result = await actions.CancelAsync(id, ct);
        AdminAudit.Log(context, logs.CreateLogger("BatchManagement"), "RequestCancellation", "Batch", id, result.ToString());
        return result switch
        {
            BatchCancelResult.Requested => Results.Accepted(value: new AdminBatchCancellationDto(id, true)),
            BatchCancelResult.Terminal => AdminResults.Conflict("The batch is already terminal."),
            _ => AdminResults.NotFound("Batch not found.")
        };
    }

    private static async Task<IResult> Download(string id, string kind, HttpContext context, [FromServices] IAdminBatchActions actions,
        [FromServices] IBatchObjectStore objects, [FromServices] ILoggerFactory logs, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        BatchFilePurpose? purpose = kind switch
        {
            "input" => BatchFilePurpose.Input, "output" => BatchFilePurpose.Output, "error" => BatchFilePurpose.Error, _ => null
        };
        if (purpose == null) return AdminResults.BadRequest("File kind must be input, output or error.");
        var logger = logs.CreateLogger("BatchManagement");
        var key = await actions.FindDownloadAsync(id, purpose.Value, ct);
        AdminAudit.Log(context, logger, "RequestBatchFile", "Batch", id, $"File kind {kind}");
        if (key == null) return AdminResults.NotFound("No retained file for this batch and file kind.");
        try
        {
            if (!objects.IsConfigured) return AdminResults.ServiceUnavailable("Private batch file storage is unavailable.");
            var stream = await objects.OpenAsync(key, ct);
            return Results.Stream(stream, "application/octet-stream", $"batch-{kind}.jsonl");
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return AdminResults.NotFound("Batch file is no longer available.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is (Amazon.Runtime.AmazonServiceException or IOException or HttpRequestException or TimeoutException))
        {
            return AdminResults.ServiceUnavailable("Private batch file storage is unavailable.");
        }
    }
}
