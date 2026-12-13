using System.Reflection;
using System.Text.Json;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>
/// Runtime-only request wrapper that keeps merge-patch parsing separate from the normal JSON
/// options used by OpenAPI schema generation.
/// </summary>
internal sealed class JsonMergePatch<T>(MergePatch<T> changes)
    where T : class
{
    public MergePatch<T> Changes { get; } = changes;

    public static async ValueTask<JsonMergePatch<T>> BindAsync(
        HttpContext context,
        ParameterInfo parameter)
    {
        var contentType = context.Request.GetTypedHeaders().ContentType?.MediaType.Value;
        if (!string.Equals(
                contentType,
                JsonMergePatchRouteExtensions.MediaType,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new BadHttpRequestException(
                $"PATCH requests require Content-Type: {JsonMergePatchRouteExtensions.MediaType}.",
                StatusCodes.Status415UnsupportedMediaType);
        }

        var applicationOptions = context.RequestServices
            .GetRequiredService<IOptions<HttpJsonOptions>>()
            .Value
            .SerializerOptions;
        try
        {
            using var document = await JsonDocument.ParseAsync(
                context.Request.Body,
                cancellationToken: context.RequestAborted);
            return new JsonMergePatch<T>(MergePatch<T>.Parse(document.RootElement, applicationOptions));
        }
        catch (JsonException exception)
        {
            throw new BadHttpRequestException(
                "The JSON Merge Patch request body is invalid.",
                StatusCodes.Status400BadRequest,
                exception);
        }
    }
}

/// <summary>Requires the RFC 7386 media type for an Admin PATCH operation.</summary>
internal sealed class JsonMergePatchContentTypeEndpointFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var contentType = context.HttpContext.Request.GetTypedHeaders().ContentType?.MediaType.Value;
        if (string.Equals(
                contentType,
                JsonMergePatchRouteExtensions.MediaType,
                StringComparison.OrdinalIgnoreCase))
        {
            return next(context);
        }

        return ValueTask.FromResult<object?>(Results.Problem(
            statusCode: StatusCodes.Status415UnsupportedMediaType,
            title: "Unsupported Media Type",
            detail: $"PATCH requests require Content-Type: {JsonMergePatchRouteExtensions.MediaType}.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "unsupported_media_type",
                ["traceId"] = context.HttpContext.TraceIdentifier
            }));
    }
}

internal static class JsonMergePatchRouteExtensions
{
    public const string MediaType = "application/merge-patch+json";

    public static RouteHandlerBuilder AcceptsJsonMergePatch<TRequest>(this RouteHandlerBuilder builder)
        where TRequest : class =>
        builder
            .WithMetadata(new AcceptsMetadata([MediaType], typeof(TRequest), isOptional: false))
            .AddEndpointFilter<JsonMergePatchContentTypeEndpointFilter>();
}
