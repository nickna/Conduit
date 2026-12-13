using System.Globalization;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Endpoints;

public sealed record BatchFileObject(string Id, long Bytes, long CreatedAt, long ExpiresAt, string Filename, string Purpose)
{
    public string Object => "file";
    public string Status => "processed";

    internal static BatchFileObject From(BatchFile file) => new(
        file.Id, file.SizeBytes, new DateTimeOffset(file.CreatedAt).ToUnixTimeSeconds(),
        new DateTimeOffset(file.ExpiresAt).ToUnixTimeSeconds(), file.FileName,
        file.Purpose == BatchFilePurpose.Input ? "batch" : "batch_output");
}

public sealed record BatchFilePage(
    BatchFileObject[] Data, bool HasMore,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FirstId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LastId)
{
    public string Object => "list";
}

public sealed record DeletedBatchFile(string Id)
{
    public string Object => "file";
    public bool Deleted => true;
}

// Opt in per route group. Other Gateway routes retain their existing authentication challenge.
internal sealed class OpenAIAuthenticationChallenge
{
    public static IResult Unauthorized(HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        return GatewayResults.OpenAIError(401, "A valid virtual key is required.", "invalid_api_key", "authentication_error");
    }
}

internal static class BatchFileEndpoints
{
    private const int MaxPageSize = 10_000;
    private static GatewayHttpJsonContext Json => GatewayHttpJsonContext.Default;

    internal static void MapBatchFileEndpoints(this IEndpointRouteBuilder app)
    {
        var files = app.MapGroup("/v1/files").RequireAuthorization("VirtualKeyAuthentication")
            .WithMetadata(new OpenAIAuthenticationChallenge()).WithTags("Files");
        files.MapPost("", (HttpContext context, [FromServices] IBatchFileService service,
            [FromServices] IOptions<BatchFileOptions> options) => OwnedAsync(context, async (owner, ct) =>
        {
            var file = await BatchMultipartUpload.ReadAsync(context, options.Value, service, owner, ct);
            return Results.Json(BatchFileObject.From(file), Json.BatchFileObject);
        }))
            .WithName("Files_Create").WithSummary("Upload a private JSONL file for batch inference.")
            .Produces<BatchFileObject>().Produces<OpenAIErrorResponse>(400).Produces<OpenAIErrorResponse>(413);

        files.MapGet("", (HttpContext context, [FromServices] IBatchFileService service,
            string? after, string? limit, string? order, string? purpose) => OwnedAsync(context, async (owner, ct) =>
        {
            foreach (var name in new[] { "after", "limit", "order", "purpose" })
                if (context.Request.Query[name].Count > 1)
                    throw new BatchFileException(400, "Supply each list parameter once.", name);

            if (after != null && string.IsNullOrWhiteSpace(after))
                throw new BatchFileException(400, "Supply a file ID for the cursor.", "after");
            var size = MaxPageSize;
            if (limit != null && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out size)
                || size is < 1 or > MaxPageSize))
                throw new BatchFileException(400, "Limit must be between 1 and 10000.", "limit");
            if (order is not (null or "asc" or "desc"))
                throw new BatchFileException(400, "Order must be asc or desc.", "order");
            bool? inputs = purpose switch
            {
                null => null,
                "batch" => true,
                "batch_output" => false,
                _ => throw new BatchFileException(400, "Purpose must be batch or batch_output.", "purpose")
            };
            var page = await service.ListAsync(owner, after, size + 1, order == "asc", inputs, ct);
            var data = page.Take(size).Select(BatchFileObject.From).ToArray();
            return Results.Json(new BatchFilePage(data, page.Count > size,
                data.FirstOrDefault()?.Id, data.LastOrDefault()?.Id), Json.BatchFilePage);
        }))
            .WithName("Files_List").WithSummary("List private batch files owned by this virtual key.")
            .WithParameterDescription("after", "Return files after this file ID in the requested order.")
            .WithParameterDescription("limit", "Page size from 1 to 10000. Defaults to 10000.")
            .WithParameterDescription("order", "Creation time order, asc or desc. Defaults to desc.")
            .WithParameterDescription("purpose", "Filter by batch inputs (batch) or results and errors (batch_output).")
            .Produces<BatchFilePage>().Produces<OpenAIErrorResponse>(400).Produces<OpenAIErrorResponse>(404);

        files.MapGet("/{file_id}", (HttpContext context, [FromServices] IBatchFileService service, string file_id) =>
            OwnedAsync(context, async (owner, ct) =>
                await service.GetAsync(owner, file_id, ct) is { } file
                    ? Results.Json(BatchFileObject.From(file), Json.BatchFileObject) : Missing()))
            .WithName("Files_Retrieve").WithSummary("Get metadata for a private batch file.")
            .WithParameterDescription("file_id", "Local file ID.").Produces<BatchFileObject>().Produces<OpenAIErrorResponse>(404);

        files.MapGet("/{file_id}/content", (HttpContext context, [FromServices] IBatchFileService service, string file_id) =>
            OwnedAsync(context, async (owner, ct) =>
                await service.OpenAsync(owner, file_id, ct) is { } stream
                    ? Results.Stream(stream, "application/octet-stream") : Missing()))
            .WithName("Files_Content").WithSummary("Download the original bytes of a private batch file.")
            .WithParameterDescription("file_id", "Local file ID.").Produces<byte[]>(200, "application/octet-stream")
            .Produces<OpenAIErrorResponse>(404);

        files.MapDelete("/{file_id}", (HttpContext context, [FromServices] IBatchFileService service, string file_id) =>
            OwnedAsync(context, async (owner, ct) =>
                await service.DeleteAsync(owner, file_id, ct)
                    ? Results.Json(new DeletedBatchFile(file_id), Json.DeletedBatchFile) : Missing()))
            .WithName("Files_Delete").WithSummary("Delete a private file when no active batch needs it.")
            .WithParameterDescription("file_id", "Local file ID.").Produces<DeletedBatchFile>()
            .Produces<OpenAIErrorResponse>(404).Produces<OpenAIErrorResponse>(409);
    }

    private static IResult Missing() =>
        GatewayResults.OpenAIError(404, "File not found.", "file_not_found", param: "file_id");

    private static async Task<IResult> OwnedAsync(HttpContext context, Func<int, CancellationToken, Task<IResult>> action)
    {
        if (context.GetVirtualKeyId() is not int owner || owner <= 0)
            return OpenAIAuthenticationChallenge.Unauthorized(context);

        context.Response.Headers.CacheControl = "private, no-store";
        try
        {
            return await action(owner, context.RequestAborted);
        }
        catch (BatchFileException error)
        {
            if (error.StatusCode == 404) return Missing();
            var code = error.StatusCode switch
            {
                409 => "file_in_use", 413 => "file_too_large", 429 => "rate_limit_exceeded",
                >= 500 => "server_error", _ => "invalid_request"
            };
            return GatewayResults.OpenAIError(error.StatusCode, error.Message, code,
                error.StatusCode >= 500 ? "server_error" : "invalid_request_error", error.Param);
        }
    }
}
