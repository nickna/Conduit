using ConduitLLM.Core.Models;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Gateway.DTOs;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints;

internal static class ImageEndpointsRegistration
{
    internal const string StatusRouteName = "Images_GetStatus";

    internal static void AddImageEndpoints(this IServiceCollection services)
    {
        services.AddScoped<ImagesEndpoints>();
        services.AddScoped<Base64MediaProcessor>();
        services.AddScoped<UrlMediaProcessor>();
    }

    internal static void MapImageEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder ImageGroup(string prefix) => app.MapGroup(prefix)
            .RequireAuthorization("VirtualKeyAuthentication")
            .AddEndpointFilter<RequireBalanceEndpointFilter>()
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("Images");

        var images = ImageGroup("/v1/images");
        images.MapPost("/generations", ([FromServices] ImagesEndpoints endpoints, ImageGenerationRequest request, CancellationToken cancellationToken) => endpoints.CreateImage(request, cancellationToken))
            .WithName("Images_Create")
            .WithMetadata(new UsageTrackingMetadata(RequestOperation.Image, "image"))
            .WithSummary("Creates one or more images given a prompt.")
            .WithDescription("Returns JSON by default. For a streaming image model and provider, set stream=true to receive text/event-stream with image_generation.partial_image previews and a final image_generation.completed event. Set partial_images to 0–3 only when streaming. Streaming supports one text-to-image result (n=1) with base64 data. Unsupported streaming requests return HTTP 400.")
            .Produces<ImageGenerationResponse>()
            .Produces<OpenAIErrorResponse>(402);

        var conduitImages = ImageGroup("/v1/conduit/images");
        conduitImages.MapPost("/generations/async", ([FromServices] ImagesEndpoints endpoints, ImageGenerationRequest request) => endpoints.CreateImageAsync(request))
            .WithName("Images_CreateImageAsync")
            .WithMetadata(new UsageTrackingMetadata(RequestOperation.Image, "image"))
            .WithSummary("Creates an async image generation task.")
            .WithDescription("Accepts an image generation job and returns a task ID. Poll the task status endpoint for completion. For streaming, use POST /v1/images/generations instead.")
            .Produces<AsyncTaskResponse>(StatusCodes.Status202Accepted)
            .Produces<OpenAIErrorResponse>(402);
        conduitImages.MapGet("/generations/{taskId}/status", ([FromServices] ImagesEndpoints endpoints, string taskId) => endpoints.GetGenerationStatus(taskId))
            .WithName(StatusRouteName)
            .WithSummary("Gets the status of an async image generation task.")
            .WithParameterDescription("taskId", "The task ID.").Produces<AsyncTaskStatusResponse>()
            .Produces<OpenAIErrorResponse>(402)
            .Produces<OpenAIErrorResponse>(404);
        conduitImages.MapDelete("/generations/{taskId}", ([FromServices] ImagesEndpoints endpoints, string taskId) => endpoints.CancelGeneration(taskId))
            .WithName("Images_Cancel")
            .WithSummary("Cancels an async image generation task.")
            .WithParameterDescription("taskId", "The task ID to cancel.").Produces<TaskCancellationResponse>()
            .Produces<OpenAIErrorResponse>(402)
            .Produces<OpenAIErrorResponse>(404);
    }
}
