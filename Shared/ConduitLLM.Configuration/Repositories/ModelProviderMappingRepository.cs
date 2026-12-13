using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Repositories
{
    /// <summary>
    /// Repository implementation for model provider mappings using Entity Framework Core.
    /// </summary>
    public class ModelProviderMappingRepository : RepositoryBase<ModelProviderMapping, int>, IModelProviderMappingRepository
    {
        /// <summary>
        /// Creates a new instance of the repository
        /// </summary>
        /// <param name="dbContextFactory">The database context factory</param>
        /// <param name="logger">The logger</param>
        public ModelProviderMappingRepository(
            IDbContextFactory<ConduitDbContext> dbContextFactory,
            ILogger<ModelProviderMappingRepository> logger)
            : base(dbContextFactory, logger)
        {
        }

        /// <inheritdoc/>
        protected override DbSet<ModelProviderMapping> GetDbSet(ConduitDbContext context)
        {
            return context.ModelProviderMappings;
        }

        /// <inheritdoc/>
        protected override IQueryable<ModelProviderMapping> ApplyDefaultIncludes(IQueryable<ModelProviderMapping> query)
        {
            return query
                .Include(m => m.Provider)
                .Include(m => m.ModelProviderTypeAssociation)
                    .ThenInclude(a => a.ModelCost)
                .Include(m => m.ModelProviderTypeAssociation)
                    .ThenInclude(a => a.Model)
                        .ThenInclude(m => m.Series);
        }

        /// <inheritdoc/>
        protected override IQueryable<ModelProviderMapping> ApplyDefaultOrdering(IQueryable<ModelProviderMapping> query)
        {
            return query.OrderBy(m => m.ModelAlias);
        }

        /// <inheritdoc/>
        public async Task<ModelProviderMapping?> GetByModelNameAsync(
            string modelName,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(modelName))
            {
                throw new ArgumentException("Model name cannot be null or empty", nameof(modelName));
            }

            return await ExecuteAsync(async context =>
            {
                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                return await query.FirstOrDefaultAsync(m => m.ModelAlias == modelName, cancellationToken);
            }, cancellationToken, $"getting by model name {LoggingSanitizer.S(modelName)}");
        }

        public async Task<List<ModelProviderMapping>> GetAllByModelNameAsync(
            string modelName,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(modelName))
                throw new ArgumentException("Model name cannot be null or empty", nameof(modelName));
            return await ExecuteAsync(async context =>
            {
                var query = ApplyDefaultIncludes(GetDbSet(context).AsNoTracking());
                // Aliases are identifiers. The request's culture must not change the
                // lookup (for example, Turkish casing of the ASCII letter I).
                var normalizedModelName = modelName.ToLowerInvariant();
                return await query.Where(mapping => mapping.ModelAlias.ToLower() == normalizedModelName)
                    .OrderBy(mapping => mapping.RoutingPriority).ThenBy(mapping => mapping.Id)
                    .ToListAsync(cancellationToken);
            }, cancellationToken, $"getting all mappings by model name {LoggingSanitizer.S(modelName)}");
        }

        // A named constructor avoids the trim-unsafe property metadata used by anonymous EF projections.
        private sealed record AliasCandidate(int Id, string ModelAlias, int ProviderId, int ModelId);

        public Task<List<(int Id, int ProviderId, int ModelId)>> GetAliasAssignmentsForWriteAsync(
            string alias, CancellationToken cancellationToken = default)
        {
            // SQL lower() depends on collation and can miss non-ASCII conflicts. Limit
            // the query to candidate identifiers, then apply the API's exact comparison.
            // PostgreSQL and SQLite count code points, EF InMemory counts UTF-16 units.
            var length = alias.EnumerateRunes().Count();
            return ExecuteAsync(async context =>
            {
                var candidates = await GetDbSet(context).AsNoTracking()
                    .Where(m => m.ModelAlias.Length == length || m.ModelAlias.Length == alias.Length)
                    .Select(m => new AliasCandidate(m.Id, m.ModelAlias, m.ProviderId, m.ModelProviderTypeAssociation.ModelId))
                    .ToListAsync(cancellationToken);
                return candidates
                    .Where(m => string.Equals(m.ModelAlias, alias, StringComparison.OrdinalIgnoreCase))
                    .Select(m => (m.Id, m.ProviderId, m.ModelId))
                    .ToList();
            }, cancellationToken, "checking model alias assignments");
        }

        public async Task<int?> GetCanonicalModelIdForAssociationAsync(int associationId, CancellationToken cancellationToken = default) =>
            await ExecuteAsync(async context => await context.ModelProviderTypeAssociations.AsNoTracking()
                .Where(association => association.Id == associationId)
                .Select(association => (int?)association.ModelId)
                .SingleOrDefaultAsync(cancellationToken), cancellationToken, $"getting canonical model for association {associationId}");

        /// <inheritdoc/>
        [Obsolete("Use GetByProviderPaginatedAsync instead. This method loads all records into memory and will be removed in a future version.")]
        public async Task<List<ModelProviderMapping>> GetByProviderAsync(
            ProviderType providerType,
            CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(async context =>
            {
                var credential = await context.Providers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(pc => pc.ProviderType == providerType, cancellationToken);

                if (credential == null)
                {
                    return new List<ModelProviderMapping>();
                }

                // Then find mappings with this credential ID
                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                return await query
                    .Where(m => m.ProviderId == credential.Id)
                    .OrderBy(m => m.ModelAlias)
                    .ToListAsync(cancellationToken);
            }, cancellationToken, $"getting by provider type {providerType}");
        }

        /// <inheritdoc/>
        public async Task<(List<ModelProviderMapping> Items, int TotalCount)> GetByProviderPaginatedAsync(
            int providerId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            return await GetFilteredPaginatedAsync(
                m => m.ProviderId == providerId,
                pageNumber,
                pageSize,
                q => q.OrderBy(m => m.ModelAlias),
                cancellationToken,
                $"getting paginated for provider {providerId}");
        }

        /// <inheritdoc/>
        public async Task<List<ModelProviderMapping>> GetByModelIdAsync(
            int modelId,
            CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(async context =>
            {
                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                return await query
                    .Where(m => m.ModelProviderTypeAssociation != null && m.ModelProviderTypeAssociation.ModelId == modelId)
                    .OrderBy(m => m.ModelAlias)
                    .ToListAsync(cancellationToken);
            }, cancellationToken, $"getting by model ID {modelId}");
        }

        /// <inheritdoc/>
        public override async Task<bool> UpdateAsync(
            ModelProviderMapping modelProviderMapping,
            CancellationToken cancellationToken = default) =>
            await SaveAsync(modelProviderMapping, creating: false, includeDetails: false, cancellationToken) is not null;

        /// <inheritdoc/>
        public Task<ModelProviderMapping?> SaveWithDetailsAsync(
            ModelProviderMapping mapping, bool creating, CancellationToken cancellationToken = default) =>
            SaveAsync(mapping, creating, includeDetails: true, cancellationToken);

        private Task<ModelProviderMapping?> SaveAsync(
            ModelProviderMapping modelProviderMapping, bool creating, bool includeDetails, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(modelProviderMapping);

            return ExecuteAsync<ModelProviderMapping?>(async context =>
            {
                // Copy only scalar values. The patch may have changed either foreign key
                // while the detached navigation properties still point at the old rows.
                var existingEntity = creating
                    ? new ModelProviderMapping { Id = modelProviderMapping.Id }
                    : await GetDbSet(context).AsTracking()
                        .FirstOrDefaultAsync(m => m.Id == modelProviderMapping.Id, cancellationToken);

                if (existingEntity == null)
                {
                    Logger.LogWarning("Cannot update non-existent model provider mapping with ID {MappingId}", modelProviderMapping.Id);
                    return null;
                }

                // Update fields
                existingEntity.ModelAlias = modelProviderMapping.ModelAlias;
                existingEntity.ProviderModelId = modelProviderMapping.ProviderModelId;
                existingEntity.ProviderId = modelProviderMapping.ProviderId;
                existingEntity.IsEnabled = modelProviderMapping.IsEnabled;
                existingEntity.ModelProviderTypeAssociationId = modelProviderMapping.ModelProviderTypeAssociationId;
                existingEntity.ProviderOptions = modelProviderMapping.ProviderOptions;
                existingEntity.RoutingPriority = modelProviderMapping.RoutingPriority;
                existingEntity.RoutingWeight = modelProviderMapping.RoutingWeight;

                existingEntity.UpdatedAt = DateTime.UtcNow;

                if (creating)
                {
                    existingEntity.CreatedAt = existingEntity.UpdatedAt;
                    GetDbSet(context).Add(existingEntity);
                }
                else
                {
                    Logger.LogInformation(
                        "Updating model mapping {MappingId} with AssociationId={AssociationId}",
                        existingEntity.Id,
                        existingEntity.ModelProviderTypeAssociationId);
                }

                if (includeDetails)
                {
                    // Resolve the response graph before saving. Another writer can change
                    // or remove this row immediately after SaveChangesAsync commits.
                    var entry = context.Entry(existingEntity);
                    await entry.Reference(m => m.Provider).LoadAsync(cancellationToken);
                    await entry.Reference(m => m.ModelProviderTypeAssociation).Query()
                        .Include(a => a.ModelCost)
                        .Include(a => a.Model).ThenInclude(m => m.Series)
                        .LoadAsync(cancellationToken);
                }

                await context.SaveChangesAsync(cancellationToken);
                // PostgreSQL stores decimal(4, 2), but EF retains the unrounded input.
                if (includeDetails && context.Database.IsNpgsql())
                    existingEntity.RoutingWeight = decimal.Round(existingEntity.RoutingWeight, 2, MidpointRounding.AwayFromZero);
                return existingEntity;
            }, cancellationToken, creating ? "creating mapping" : $"updating ID {modelProviderMapping.Id}");
        }
    }
}
