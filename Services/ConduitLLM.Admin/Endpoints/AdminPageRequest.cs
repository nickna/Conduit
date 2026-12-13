using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>A normalized, one-based page shared by repository and in-memory reads.</summary>
internal readonly record struct AdminPageRequest
{
    public int Page { get; }
    public int PageSize { get; }

    private AdminPageRequest((int Page, int PageSize) normalized) =>
        (Page, PageSize) = normalized;

    // Legacy collection reads treat malformed and repeated values like missing parameters.
    // Endpoints with typed query parameters still let ASP.NET reject malformed integers.
    public static AdminPageRequest From(HttpRequest request)
    {
        int.TryParse(request.Query["page"].ToString(), out var page);
        int.TryParse(request.Query["pageSize"].ToString(), out var pageSize);
        return From(page, pageSize);
    }

    public static AdminPageRequest From(
        int page,
        int pageSize,
        int maxPageSize = Pagination.DefaultMaxPageSize,
        int defaultPageSize = Pagination.DefaultPageSize) =>
        new(Pagination.Normalize(page, pageSize, maxPageSize, defaultPageSize));

    public PagedResult<T> Result<T>(List<T> data, int totalCount) => new()
    {
        Data = data,
        Pagination = PaginationMetadata.Create(Page, PageSize, totalCount)
    };

    /// <summary>Slice a collection already loaded by a handler, retaining at most one page.</summary>
    public PagedResult<T> Slice<T>(IEnumerable<T> values)
    {
        var offset = (Page - 1L) * PageSize;
        if (values.TryGetNonEnumeratedCount(out var count))
        {
            return Result<T>(offset >= count ? [] : values.Skip((int)offset).Take(PageSize).ToList(), count);
        }

        // Count a lazy sequence once, retaining only the requested rows.
        var data = new List<T>(PageSize);
        foreach (var value in values)
        {
            if (count >= offset && data.Count < PageSize)
                data.Add(value);
            count++;
        }

        return Result(data, count);
    }
}
