using ConduitLLM.Admin.Auditing;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.ModelCatalogs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Admin.Endpoints;

public sealed record CatalogPreviewRequest(string[] Providers, string Mode);
public sealed record CatalogSelection(string Provider, string Identifier, bool Model, bool Price);
public sealed record CatalogApplyRequest(string[] Providers, string Mode, string Token, CatalogSelection[] Selections);

public sealed record CatalogPreviewItem(
    string Provider, string Identifier, string ModelAction, string PriceAction,
    CatalogRates? Current, CatalogRates? Proposed, string? Detail);
public sealed record CatalogPreview(string CatalogVersion, string Token, CatalogPreviewItem[] Items);
public sealed record CatalogApplyResult(int ModelsCreated, int ModelsUpdated, int PricesCreated, int PricesUpdated, int Skipped);

public static class ModelCatalogEndpoints
{
    public static IEndpointRouteBuilder MapModelCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/model-catalogs")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .AddEndpointFilter(HandleCatalogErrors)
            .WithTags("ModelCatalog");

        group.MapGet("/manifest", async ([FromServices] IModelCatalogClient client, CancellationToken ct) =>
                Results.Ok(await client.GetManifestAsync(ct)))
            .WithName("ModelCatalog_Manifest").WithSummary("Check the public catalog for available providers")
            .Produces<CatalogManifest>().Produces<AdminProblemDetails>(502);
        group.MapPost("/preview", async (CatalogPreviewRequest request, [FromServices] IModelCatalogService service, CancellationToken ct) =>
                Results.Ok(await service.PreviewAsync(request, ct)))
            .WithName("ModelCatalog_Preview").WithSummary("Compare provider models and pricing with local records")
            .Produces<CatalogPreview>().Produces<AdminProblemDetails>(400).Produces<AdminProblemDetails>(502);
        group.MapPost("/apply", Apply)
            .WithName("ModelCatalog_Apply").WithSummary("Apply the selected changes from a current catalog preview")
            .Produces<CatalogApplyResult>().Produces<AdminProblemDetails>(400)
            .Produces<AdminProblemDetails>(409).Produces<AdminProblemDetails>(502);
        return app;
    }

    private static async Task<IResult> Apply(CatalogApplyRequest request, [FromServices] IModelCatalogService service,
        HttpContext context, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var result = await service.ApplyAsync(request, ct);
        AdminAudit.Log(context, loggerFactory.CreateLogger("ModelCatalog"), "Imported", "ModelCatalog",
            request.Token, $"Providers {string.Join(", ", request.Providers)}, mode {request.Mode}, " +
            $"models created {result.ModelsCreated}, updated {result.ModelsUpdated}, " +
            $"prices created {result.PricesCreated}, updated {result.PricesUpdated}, skipped {result.Skipped}");
        return Results.Ok(result);
    }

    private static async ValueTask<object?> HandleCatalogErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        IResult Error(int status, string code, string message) => Results.Json(new AdminProblemDetails
        {
            Title = message, Detail = message, Code = code, Status = status, TraceId = context.HttpContext.TraceIdentifier
        }, AdminHttpResponseJsonContext.Default.AdminProblemDetails,
            statusCode: status, contentType: "application/problem+json");

        try { return await next(context); }
        catch (ArgumentException ex) { return Error(400, "invalid_catalog_request", ex.Message); }
        catch (DbUpdateConcurrencyException)
        {
            return Error(409, "stale_catalog_preview", "The catalog or local records changed. Review a new preview before applying changes.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or TimeoutException ||
            ex is OperationCanceledException && !context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ModelCatalog")
                .LogWarning(ex, "The public catalog could not be downloaded or validated");
            return Error(502, "catalog_unavailable", "The public model catalog could not be downloaded or verified. Please try again.");
        }
    }
}
