using System.Collections;
using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Endpoints;

internal sealed record AdminCollectionMetadata(bool IsPaged);

/// <summary>Declares the collection contract where each Admin route is mapped.</summary>
internal static class AdminPagination
{
    /// <summary>Page a successful collection returned by a handler that cannot page at source yet.</summary>
    public static RouteHandlerBuilder WithCollectionPagination(this RouteHandlerBuilder route) =>
        route.WithPageParameters().AddEndpointFilter<CollectionPaginationEndpointFilter>();

    /// <summary>Document the forgiving query parameters when the handler reads them directly.</summary>
    public static RouteHandlerBuilder WithPageParameters(this RouteHandlerBuilder route) =>
        route.WithMetadata(new AdminCollectionMetadata(IsPaged: true));

    /// <summary>Return the bounded array directly, without a pagination envelope.</summary>
    public static RouteHandlerBuilder AsBoundedCollection(this RouteHandlerBuilder route) =>
        route.WithMetadata(new AdminCollectionMetadata(IsPaged: false));

    public static (int Page, int PageSize) ReadPage(HttpRequest request)
    {
        int.TryParse(request.Query["page"].ToString(), out var page);
        int.TryParse(request.Query["pageSize"].ToString(), out var pageSize);
        return Pagination.Normalize(page, pageSize);
    }
}

internal sealed class CollectionPaginationEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);
        if (result is not IValueHttpResult { Value: IEnumerable items } ||
            items is string or IDictionary ||
            result is IStatusCodeHttpResult { StatusCode: not (null or StatusCodes.Status200OK) })
            return result;

        var (page, pageSize) = AdminPagination.ReadPage(context.HttpContext.Request);
        var offset = ((long)page - 1) * pageSize;
        var data = new List<object?>(pageSize);
        int total;
        if (items is IList list)
        {
            total = list.Count;
            for (var index = offset; index < total && data.Count < pageSize; index++)
                data.Add(list[(int)index]);
        }
        else
        {
            // Deferred projections must be counted and sliced in a single enumeration.
            total = 0;
            foreach (var item in items)
            {
                if (total >= offset && data.Count < pageSize)
                    data.Add(item);
                total++;
            }
        }

        return Results.Ok(new PagedResult<object?>
        {
            Data = data,
            Pagination = PaginationMetadata.Create(page, pageSize, total)
        });
    }
}
