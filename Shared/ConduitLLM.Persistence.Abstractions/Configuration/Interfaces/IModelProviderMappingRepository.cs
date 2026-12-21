namespace ConduitLLM.Configuration.Interfaces
{
    /// <summary>Uncached mapping lookups for metadata, pagination and the routing cache loader.</summary>
    public interface IModelProviderMappingReadRepository : IReadOnlyRepository<Entities.ModelProviderMapping, int>
    {
        /// <summary>First route by priority and ID with an enabled mapping, provider and association.</summary>
        Task<Entities.ModelProviderMapping?> GetEnabledByAliasAsync(string modelName, CancellationToken cancellationToken = default);

        /// <summary>All candidates in priority and ID order, including disabled routes.</summary>
        Task<List<Entities.ModelProviderMapping>> GetAllByModelNameAsync(string modelName, CancellationToken cancellationToken = default);
    }

    /// <summary>Admin persistence for model-provider mapping management.</summary>
    public interface IModelProviderMappingRepository :
        IModelProviderMappingReadRepository, IRepositoryBase<Entities.ModelProviderMapping, int>
    {
        /// <summary>Exact alias lookup for Admin validation, including disabled mappings.</summary>
        Task<Entities.ModelProviderMapping?> GetByModelNameAsync(string modelName, CancellationToken cancellationToken = default);

        /// <summary>Returns null for a missing row and rejects a stale patch with a concurrency exception.</summary>
        Task<Entities.ModelProviderMapping?> SaveIfUnchangedAsync(
            Entities.ModelProviderMapping mapping, ModelProviderMappingSnapshot expected,
            CancellationToken cancellationToken = default);

        /// <summary>Find alias owners using the same case-insensitive key as the unique index.</summary>
        Task<List<(int Id, int ProviderId, int ModelId)>> GetAliasAssignmentsForWriteAsync(
            string alias, CancellationToken cancellationToken = default);

        /// <summary>Return the database keys for the requested spellings and any matching mappings, including disabled ones.</summary>
        Task<(Dictionary<string, string> Keys, List<Entities.ModelProviderMapping> Mappings)> GetMappingsForAliasesAsync(
            string[] aliases, CancellationToken cancellationToken = default);

        Task<int?> GetCanonicalModelIdForAssociationAsync(int associationId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets all model provider mappings for a specific provider
        /// </summary>
        /// <param name="providerType">The provider type</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>A list of model provider mappings for the specified provider</returns>
        /// <remarks>This method is obsolete. Use GetByProviderPaginatedAsync instead for better performance.</remarks>
        [Obsolete("Use GetByProviderPaginatedAsync instead. This method loads all records into memory and will be removed in a future version.")]
        Task<List<Entities.ModelProviderMapping>> GetByProviderAsync(ProviderType providerType, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets model provider mappings for a specific provider with pagination
        /// </summary>
        /// <param name="providerId">The provider ID</param>
        /// <param name="pageNumber">The page number (1-based)</param>
        /// <param name="pageSize">The number of items per page</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>A tuple with the list of mappings and the total count</returns>
        Task<(List<Entities.ModelProviderMapping> Items, int TotalCount)> GetByProviderPaginatedAsync(
            int providerId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets model provider mappings for a specific model ID
        /// </summary>
        /// <param name="modelId">The model ID</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>A list of model provider mappings for the specified model</returns>
        Task<List<Entities.ModelProviderMapping>> GetByModelIdAsync(int modelId, CancellationToken cancellationToken = default);

        /// <summary>Returns this write's mapping with its related data, or null for a missing update target.</summary>
        Task<Entities.ModelProviderMapping?> SaveWithDetailsAsync(
            Entities.ModelProviderMapping mapping, bool creating, CancellationToken cancellationToken = default);
    }
}
