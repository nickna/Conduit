namespace ConduitLLM.Admin.Endpoints;

/// <summary>
/// Adapts an existing collection handler to the Admin page contract. Repository-paged
/// handlers return their page directly and do not install this filter.
/// </summary>
public sealed class CollectionPaginationEndpointFilter<T> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method) ||
            result is not IValueHttpResult { Value: IEnumerable<T> values } ||
            result is IStatusCodeHttpResult { StatusCode: not (null or StatusCodes.Status200OK) })
        {
            return result;
        }

        return Results.Ok(AdminPageRequest.From(request).Slice(values));
    }
}
