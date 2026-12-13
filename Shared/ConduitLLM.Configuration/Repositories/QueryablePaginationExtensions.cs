using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Configuration.Repositories;

public static class QueryablePaginationExtensions
{
    /// <summary>
    /// Counts matching rows and fetches a one-based page from an already filtered and ordered EF query.
    /// </summary>
    public static async Task<(List<T> Items, int TotalCount)> ReadPageAsync<T>(
        this IQueryable<T> orderedQuery, int page, int pageSize, CancellationToken cancellationToken)
    {
        var totalCount = await orderedQuery.CountAsync(cancellationToken);
        // Skip accepts an int. Check against the count before narrowing even for extreme page numbers.
        var offset = (page - 1L) * pageSize;
        if (offset >= totalCount || offset < 0 || pageSize < 1)
            return ([], totalCount);

        var items = await orderedQuery
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}
