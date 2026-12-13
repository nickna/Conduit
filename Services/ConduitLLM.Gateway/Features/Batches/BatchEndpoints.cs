using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints;

internal static class BatchEndpoints
{
    private const int MaxBodyBytes = 128 * 1024;
    private static readonly GatewayHttpJsonContext Json = new(new JsonSerializerOptions(GatewayHttpJsonContext.Default.Options)
    {
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    });

    private sealed record Submission(BatchCreateRequest Body, string? Key);

    internal static void MapBatchEndpoints(this IEndpointRouteBuilder app)
    {
        var batches = app.MapGroup("/v1/batches").RequireAuthorization("VirtualKeyAuthentication")
            .WithMetadata(new OpenAIAuthenticationChallenge()).WithTags("Batches");

        batches.MapPost("", async (HttpContext context, [FromServices] IBatchJobService service) =>
        {
            var (body, key) = context.Features.GetRequiredFeature<Submission>();
            var owner = context.GetVirtualKeyId()!.Value;
            var job = await service.CreateAsync(owner, body.InputFileId, body.Endpoint, body.CompletionWindow,
                body.Metadata, key, context.RequestAborted);
            return Result(owner, job);
        })
            .AddEndpointFilter(CheckReplayAsync)
            .AddEndpointFilter<RequireBalanceEndpointFilter>()
            .WithName("Batches_Create").WithSummary("Create a private batch from a previously uploaded input file.")
            .Produces<BatchObject>().Produces<OpenAIErrorResponse>(400).Produces<OpenAIErrorResponse>(402)
            .Produces<OpenAIErrorResponse>(404).Produces<OpenAIErrorResponse>(409);

        batches.MapGet("", (HttpContext context, [FromServices] IBatchJobService service, string? after, string? limit) =>
            OwnedAsync(context, async (owner, ct) =>
            {
                if (context.Request.Query["after"].Count > 1 || after != null && (string.IsNullOrWhiteSpace(after) || after.Contains('\0')))
                    throw Invalid("Supply one batch ID for the cursor.", "after");
                var size = 20;
                if (context.Request.Query["limit"].Count > 1 || limit != null &&
                    (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < 1 or > 100))
                    throw Invalid("Limit must be between 1 and 100.", "limit");
                var page = await service.ListAsync(owner, after, size + 1, ct);
                if (page.Any(job => job.VirtualKeyId != owner)) return Missing();
                var data = page.Take(size).Select(BatchObject.From).ToArray();
                return Results.Json(new BatchPage(data, page.Count > size, data.FirstOrDefault()?.Id, data.LastOrDefault()?.Id),
                    Json.BatchPage);
            }))
            .WithName("Batches_List").WithSummary("List this virtual key's batches, newest first.")
            .WithParameterDescription("after", "Return batches after this local batch ID.")
            .WithParameterDescription("limit", "Page size from 1 to 100. Defaults to 20.")
            .Produces<BatchPage>().Produces<OpenAIErrorResponse>(400).Produces<OpenAIErrorResponse>(404);

        batches.MapGet("/{batch_id}", (HttpContext context, [FromServices] IBatchJobService service, string batch_id) =>
            OwnedAsync(context, async (owner, ct) => Result(owner, await service.GetAsync(owner, batch_id, ct))))
            .WithName("Batches_Retrieve").WithSummary("Get a private batch's status and result file IDs.")
            .WithParameterDescription("batch_id", "Local batch ID.")
            .Produces<BatchObject>().Produces<OpenAIErrorResponse>(404);

        batches.MapPost("/{batch_id}/cancel", (HttpContext context, [FromServices] IBatchJobService service, string batch_id) =>
            OwnedAsync(context, async (owner, ct) => Result(owner, await service.CancelAsync(owner, batch_id, ct))))
            .WithName("Batches_Cancel").WithSummary("Request cancellation of a private batch.")
            .WithParameterDescription("batch_id", "Local batch ID.")
            .Produces<BatchObject>().Produces<OpenAIErrorResponse>(404).Produces<OpenAIErrorResponse>(409);
    }

    // Only a matching, already-admitted request can bypass a new balance check.
    private static async ValueTask<object?> CheckReplayAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;
        return await OwnedAsync(context, async (owner, ct) =>
        {
            var key = ReadKey(context.Request);
            var body = await ReadBodyAsync(context.Request, ct);
            if (key != null)
            {
                var service = context.RequestServices.GetRequiredService<IBatchJobService>();
                var existing = await service.FindReplayAsync(owner, body.InputFileId, body.Endpoint, body.CompletionWindow,
                    body.Metadata, key, ct);
                if (existing != null) return Result(owner, existing);
            }
            context.Features.Set(new Submission(body, key));
            return (IResult)(await next(invocation))!;
        });
    }

    private static string? ReadKey(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Idempotency-Key", out var values)) return null;
        if (values.Count != 1 || values[0] is not { Length: > 0 and <= 255 } key ||
            key.Any(c => c is < '!' or > '~'))
            throw Invalid("Supply one Idempotency-Key of at most 255 visible ASCII characters.", "Idempotency-Key");
        return key;
    }

    private static async Task<BatchCreateRequest> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) throw new BatchRoutingException(415, "Expected application/json.");
        if (request.ContentLength > MaxBodyBytes) throw TooLarge();
        var buffer = ArrayPool<byte>.Shared.Rent(MaxBodyBytes + 1);
        BatchCreateRequest? body;
        try
        {
            var length = await request.Body.ReadAtLeastAsync(buffer.AsMemory(0, MaxBodyBytes + 1), MaxBodyBytes + 1, false, ct);
            if (length > MaxBodyBytes) throw TooLarge();
            body = JsonSerializer.Deserialize(buffer.AsSpan(0, length), Json.BatchCreateRequest);
        }
        catch (JsonException)
        {
            throw Invalid("Supply a JSON batch request with unique fields and string metadata.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }

        if (body == null || string.IsNullOrWhiteSpace(body.InputFileId) || body.InputFileId.Contains('\0'))
            throw Invalid("Supply an input file ID.", "input_file_id");
        if (string.IsNullOrWhiteSpace(body.Endpoint)) throw Invalid("Supply an endpoint.", "endpoint");
        if (string.IsNullOrWhiteSpace(body.CompletionWindow)) throw Invalid("Supply a completion window.", "completion_window");
        if (body.Metadata is { } metadata && (metadata.Count > 16 || metadata.Any(pair =>
            string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 64 || pair.Key.Contains('\0') ||
            pair.Value is null || pair.Value.Length > 512 || pair.Value.Contains('\0'))))
            throw Invalid("Supply up to 16 metadata pairs with nonblank keys up to 64 characters and values up to 512.", "metadata");
        return body;
    }

    private static BatchRoutingException TooLarge() => new(413, "Batch request body exceeds 128 KiB.");
    private static BatchRoutingException Invalid(string message, string? param = null) => new(400, message, param);
    private static IResult Missing() => GatewayResults.OpenAIError(404, "Batch not found.", "batch_not_found", param: "batch_id");
    private static IResult Result(int owner, BatchJob? job) => job?.VirtualKeyId == owner
        ? Results.Json(BatchObject.From(job), Json.BatchObject) : Missing();

    private static async Task<IResult> OwnedAsync(HttpContext context, Func<int, CancellationToken, Task<IResult>> action)
    {
        if (context.GetVirtualKeyId() is not int owner || owner <= 0)
            return OpenAIAuthenticationChallenge.Unauthorized(context);

        context.Response.Headers.CacheControl = "private, no-store";
        try
        {
            return await action(owner, context.RequestAborted);
        }
        catch (BatchRoutingException error)
        {
            if (error.StatusCode == 404 && error.Param != "input_file_id") return Missing();
            var code = error.StatusCode switch
            {
                401 => "invalid_api_key", 402 => "insufficient_balance", 403 => "access_denied",
                404 => "file_not_found", 409 => "conflict", 429 => "rate_limit_exceeded",
                >= 500 => "server_error", _ => "invalid_request"
            };
            var type = error.StatusCode is 401 or 402 or 403 or >= 500
                ? GatewayResults.OpenAIErrorTypeFor(error.StatusCode) : "invalid_request_error";
            return GatewayResults.OpenAIError(error.StatusCode, error.Message, code, type, error.Param);
        }
        catch (BatchInputException error)
        {
            return GatewayResults.OpenAIError(error.TooLarge ? 413 : 400,
                $"The input file is invalid for this batch at line {error.Line}.", "invalid_batch_input", param: "input_file_id");
        }
        catch (ArgumentException)
        {
            return GatewayResults.OpenAIError(400, "Invalid batch parameters.", "invalid_request");
        }
    }
}
