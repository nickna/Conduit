using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Endpoints;

internal enum AdminCollectionResponse
{
    FixedArray,
    NamedPage,
    InlinePage
}

internal static class AdminCollectionEndpoints
{
    /// <summary>Preserve the published inline schema on routes that now return a typed page.</summary>
    public static RouteHandlerBuilder ProducesAdminPage<T>(this RouteHandlerBuilder builder) =>
        builder.Produces<PagedResult<T>>().WithMetadata(AdminCollectionResponse.InlinePage);

    /// <summary>Use only for handlers that still return the entire collection.</summary>
    public static RouteHandlerBuilder ProducesInMemoryPage<T>(this RouteHandlerBuilder builder) =>
        builder.ProducesAdminPage<T>().AddEndpointFilter<CollectionPaginationEndpointFilter<T>>();
}
