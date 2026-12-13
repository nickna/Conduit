using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

using ConduitLLM.Admin.Serialization;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>
/// Runtime-only request wrapper that keeps merge-patch parsing separate from the normal JSON
/// options used by OpenAPI schema generation.
/// </summary>
internal sealed class JsonMergePatch<T>
    where T : class
{
    private JsonMergePatch(T value)
    {
        Value = value;
    }

    public T Value { get; }

    public static async ValueTask<JsonMergePatch<T>> BindAsync(
        HttpContext context,
        ParameterInfo parameter) =>
        new(await JsonMergePatchBody.ReadAsync(context, JsonMergePatchState.Parse<T>));
}

/// <summary>Shared HTTP checks and field lookup for typed and legacy JSON Merge Patch bindings.</summary>
internal sealed record JsonMergePatchBody(JsonElement Document, JsonSerializerOptions SerializerOptions)
{
    public static async ValueTask<T> ReadAsync<T>(
        HttpContext context,
        Func<JsonElement, JsonSerializerOptions, T> parse)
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
            return parse(document.RootElement, applicationOptions);
        }
        catch (JsonException exception)
        {
            throw new BadHttpRequestException(
                "The JSON Merge Patch request body is invalid.",
                StatusCodes.Status400BadRequest,
                exception);
        }
    }

    public T Deserialize<T>()
        where T : class
    {
        if (Document.ValueKind != JsonValueKind.Object)
            throw new JsonException("A JSON Merge Patch request body must be a JSON object.");

        var typeInfo = SerializerOptions.GetTypeInfo(typeof(T));
        var comparer = SerializerOptions.PropertyNameCaseInsensitive
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var writableNames = typeInfo.Properties
            .Where(property => property.Set is not null)
            .Select(property => property.Name)
            .ToHashSet(comparer);

        foreach (var property in Document.EnumerateObject())
        {
            if (!writableNames.Contains(property.Name))
                throw new JsonException($"The merge-patch property '{property.Name}' is not writable.");
        }

        return (T?)JsonSerializer.Deserialize(Document, typeInfo)
            ?? throw new JsonException("The JSON Merge Patch request body cannot be null.");
    }

    public string GetJsonName(string clrPropertyName) =>
        SerializerOptions.PropertyNamingPolicy?.ConvertName(clrPropertyName) ?? clrPropertyName;

    public bool TryGetProperty(string clrPropertyName, out JsonElement value)
    {
        var name = GetJsonName(clrPropertyName);
        var comparison = SerializerOptions.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var property in Document.EnumerateObject())
        {
            if (string.Equals(property.Name, name, comparison))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>Retains the original document for legacy handlers that only accept an update DTO.</summary>
internal static class JsonMergePatchState
{
    private static readonly ConditionalWeakTable<object, JsonMergePatchBody> States = new();

    public static T Parse<T>(JsonElement document, JsonSerializerOptions serializerOptions)
        where T : class
    {
        var body = new JsonMergePatchBody(document.Clone(), serializerOptions);
        var request = body.Deserialize<T>();
        States.AddOrUpdate(request, body);
        return request;
    }

    private static JsonMergePatchBody Serialize<TRequest>(TRequest request)
    {
        var options = AdminJsonOptions.Create();
        return new(JsonSerializer.SerializeToElement(request, GetTypeInfo<TRequest>(options)), options);
    }

    public static bool IsDefined<TRequest>(this TRequest request, string clrPropertyName)
        where TRequest : class
    {
        if (States.TryGetValue(request, out var state))
        {
            return state.TryGetProperty(clrPropertyName, out _);
        }

        return Serialize(request).TryGetProperty(clrPropertyName, out var value)
            && value.ValueKind != JsonValueKind.Null;
    }

    public static bool TryGetPatchedProperty<TRequest, TValue>(
        this TRequest request,
        string clrPropertyName,
        TValue currentValue,
        out TValue patchedValue)
        where TRequest : class
    {
        if (!States.TryGetValue(request, out var state))
        {
            var fallback = Serialize(request);
            if (!fallback.TryGetProperty(clrPropertyName, out var value)
                || value.ValueKind == JsonValueKind.Null)
            {
                patchedValue = currentValue;
                return false;
            }

            patchedValue = (TValue)JsonSerializer.Deserialize(
                value,
                GetTypeInfo<TValue>(fallback.SerializerOptions))!;
            return true;
        }

        if (!state.TryGetProperty(clrPropertyName, out var patch))
        {
            patchedValue = currentValue;
            return false;
        }

        if (patch.ValueKind == JsonValueKind.Null &&
            typeof(TValue).IsValueType &&
            Nullable.GetUnderlyingType(typeof(TValue)) is null)
        {
            throw new BadHttpRequestException(
                $"Property '{state.GetJsonName(clrPropertyName)}' cannot be null.");
        }

        var valueTypeInfo = GetTypeInfo<TValue>(state.SerializerOptions);
        var targetNode = JsonSerializer.SerializeToNode(currentValue, valueTypeInfo);
        var patchNode = JsonNode.Parse(patch.GetRawText());
        var merged = JsonMerge.Apply(targetNode, patchNode);
        patchedValue = merged is null
            ? default!
            : (TValue)JsonSerializer.Deserialize(merged, valueTypeInfo)!;
        return true;
    }

    private static JsonTypeInfo GetTypeInfo<T>(JsonSerializerOptions options)
    {
        var typeInfo = options.GetTypeInfo(typeof(T));
        if (typeInfo is null)
            throw new JsonException($"No JSON contract is registered for {typeof(T).Name}.");
        return typeInfo;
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
