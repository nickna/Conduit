using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Configuration.Repositories
{
    /// <summary>A competing provider assigned the alias to a different canonical model.</summary>
    public sealed class MappingAliasModelConflictException()
        : InvalidOperationException("The alias is already assigned to a different canonical model.");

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
                throw new ArgumentException("Model name cannot be null or empty", nameof(modelName));

            return await ExecuteAsync(context => ApplyDefaultIncludes(GetDbSet(context).AsNoTracking())
                .FirstOrDefaultAsync(m => m.ModelAlias == modelName, cancellationToken),
                cancellationToken, $"getting by model name {LoggingSanitizer.S(modelName)}");
        }

        /// <inheritdoc/>
        public async Task<ModelProviderMapping?> GetEnabledByAliasAsync(
            string modelName,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
            return await ExecuteAsync(context => Candidates(context, modelName).FirstOrDefaultAsync(
                m => m.IsEnabled && m.Provider.IsEnabled && m.ModelProviderTypeAssociation.IsEnabled, cancellationToken),
                cancellationToken, $"getting enabled mapping by alias {LoggingSanitizer.S(modelName)}");
        }

        public async Task<List<ModelProviderMapping>> GetAllByModelNameAsync(
            string modelName,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
            return await ExecuteAsync(context => Candidates(context, modelName).ToListAsync(cancellationToken),
                cancellationToken, $"getting all mappings by model name {LoggingSanitizer.S(modelName)}");
        }

        private IQueryable<ModelProviderMapping> Candidates(ConduitDbContext context, string alias) =>
            ApplyDefaultIncludes(QueryByAlias(context, alias))
                .OrderBy(mapping => mapping.RoutingPriority).ThenBy(mapping => mapping.Id);

        internal static IQueryable<ModelProviderMapping> QueryByAlias(ConduitDbContext context, string alias)
        {
            var query = context.ModelProviderMappings.AsNoTracking();
            if (context.Database.IsNpgsql())
            {
                // Admin and Gateway must both use the index's ICU conversion, including
                // expansions such as Straße -> STRASSE that .NET casing does not perform.
                return query.Where(m => EF.Property<string>(m, "ModelAliasKey") ==
                    EF.Functions.Collate(EF.Functions.Collate(alias, "und-x-icu").ToUpper(), "C"));
            }

            var normalized = alias.ToLowerInvariant();
            return query.Where(m => m.ModelAlias == alias || m.ModelAlias.ToLower() == normalized);
        }

        // A named constructor avoids the trim-unsafe property metadata used by anonymous EF projections.
        private sealed record AliasCandidate(int Id, string ModelAlias, int ProviderId, int ModelId);

        public Task<List<(int Id, int ProviderId, int ModelId)>> GetAliasAssignmentsForWriteAsync(
            string alias, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync(async context =>
            {
                var postgres = context.Database.IsNpgsql();
                var query = postgres ? QueryByAlias(context, alias) : GetDbSet(context).AsNoTracking();
                var candidates = await query
                    .Select(m => new AliasCandidate(m.Id, m.ModelAlias, m.ProviderId, m.ModelProviderTypeAssociation.ModelId))
                    .ToListAsync(cancellationToken);
                // SQLite's built-in upper() only handles ASCII.
                if (!postgres)
                    candidates.RemoveAll(m => !m.ModelAlias.Equals(alias, StringComparison.OrdinalIgnoreCase));
                return candidates
                    .Select(m => (m.Id, m.ProviderId, m.ModelId))
                    .ToList();
            }, cancellationToken, "checking model alias assignments");
        }

        private sealed record KeyedMapping(string Key, ModelProviderMapping Mapping);

        public Task<(Dictionary<string, string> Keys, List<ModelProviderMapping> Mappings)> GetMappingsForAliasesAsync(
            string[] aliases, CancellationToken cancellationToken = default) =>
            ExecuteAsync(async context =>
            {
                var query = ApplyDefaultIncludes(GetDbSet(context).AsNoTracking());
                var keys = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!context.Database.IsNpgsql())
                {
                    var mappings = await query.ToListAsync(cancellationToken);
                    foreach (var alias in aliases.Concat(mappings.Select(m => m.ModelAlias)))
                        keys[alias] = alias.ToUpperInvariant();
                    var requested = aliases.Select(alias => keys[alias]).ToHashSet();
                    return (keys, mappings.Where(m => requested.Contains(keys[m.ModelAlias])).ToList());
                }

                // One batch for the input keys, then load only the matching provider graphs.
                var input = new NpgsqlParameter("aliases", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = aliases };
                var normalized = await context.Database.SqlQueryRaw<string>("""
                    SELECT upper(alias COLLATE "und-x-icu") AS "Value"
                    FROM unnest(@aliases) WITH ORDINALITY AS input(alias, position)
                    ORDER BY position
                    """, input).ToArrayAsync(cancellationToken);
                for (var i = 0; i < aliases.Length; i++)
                    keys[aliases[i]] = normalized[i];

                var matches = await query
                    .Where(m => normalized.Contains(EF.Property<string>(m, "ModelAliasKey")))
                    .Select(m => new KeyedMapping(EF.Property<string>(m, "ModelAliasKey"), m))
                    .ToListAsync(cancellationToken);
                foreach (var match in matches)
                    keys[match.Mapping.ModelAlias] = match.Key;
                return (keys, matches.Select(m => m.Mapping).ToList());
            }, cancellationToken, "resolving mapping aliases");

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
        public override async Task<int> CreateAsync(
            ModelProviderMapping entity, CancellationToken cancellationToken = default)
        {
            var saved = (await SaveAsync(entity, creating: true, includeDetails: false, cancellationToken))!;
            entity.CreatedAt = saved.CreatedAt;
            entity.UpdatedAt = saved.UpdatedAt;
            entity.Id = saved.Id;
            return saved.Id;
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

        /// <inheritdoc/>
        public Task<ModelProviderMapping?> SaveIfUnchangedAsync(
            ModelProviderMapping mapping, ModelProviderMappingSnapshot expected, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(expected);
            return SaveAsync(mapping, creating: false, includeDetails: true, cancellationToken, expected);
        }

        private Task<ModelProviderMapping?> SaveAsync(
            ModelProviderMapping modelProviderMapping, bool creating, bool includeDetails,
            CancellationToken cancellationToken, ModelProviderMappingSnapshot? expected = null)
        {
            ArgumentNullException.ThrowIfNull(modelProviderMapping);

            return ExecuteAsync<ModelProviderMapping?>(async context =>
            {
                if (!context.Database.IsNpgsql())
                    return await PersistAsync(context);

                return await context.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
                {
                    // A retry must reload the current row and rebuild any pending insert.
                    context.ChangeTracker.Clear();
                    await using var transaction = await context.Database.BeginTransactionAsync(
                        System.Data.IsolationLevel.ReadCommitted, ct);
                    await LockAliasAsync(context, modelProviderMapping.ModelAlias, ct);
                    var saved = await PersistAsync(context);
                    await transaction.CommitAsync(ct);
                    return saved;
                }, cancellationToken);
            }, cancellationToken, creating ? "creating mapping" : $"updating ID {modelProviderMapping.Id}");

            async Task<ModelProviderMapping?> PersistAsync(ConduitDbContext context)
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

                // A deleted target returns missing even if another provider has since
                // claimed the requested alias. Only validate a write that can proceed.
                if (context.Database.IsNpgsql())
                    await GuardAliasAssignmentAsync(context, modelProviderMapping, creating, cancellationToken);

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
                    existingEntity.CreatedAt = includeDetails ? existingEntity.UpdatedAt : modelProviderMapping.CreatedAt;
                    OnBeforeCreate(existingEntity);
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

                if (expected is null)
                {
                    await context.SaveChangesAsync(cancellationToken);
                }
                else if (!await TryApplyPatchAsync(context, existingEntity, expected, cancellationToken))
                {
                    if (!await GetDbSet(context).AnyAsync(m => m.Id == modelProviderMapping.Id, cancellationToken))
                        return null;

                    throw new DbUpdateConcurrencyException("The mapping changed while the patch was being applied.");
                }

                // PostgreSQL stores decimal(4, 2), but EF retains the unrounded input.
                if (includeDetails && context.Database.IsNpgsql())
                    existingEntity.RoutingWeight = decimal.Round(existingEntity.RoutingWeight, 2, MidpointRounding.AwayFromZero);
                return existingEntity;
            }
        }

        private static Task LockAliasAsync(ConduitDbContext context, string alias, CancellationToken cancellationToken)
        {
            // Lock the same ICU key across providers. A separate READ COMMITTED statement
            // then sees the winning transaction even if the lock acquisition had to wait.
            return context.Database.ExecuteSqlAsync($"""
                SELECT pg_advisory_xact_lock(hashtextextended(
                    upper({alias} COLLATE "und-x-icu") COLLATE "C", 1830))
                """, cancellationToken);
        }

        private static async Task GuardAliasAssignmentAsync(ConduitDbContext context,
            ModelProviderMapping mapping, bool creating, CancellationToken cancellationToken)
        {
            // The unique index handles same-provider races, including idempotent bulk retries.
            var conflicts = from other in QueryByAlias(context, mapping.ModelAlias)
                            from requested in context.ModelProviderTypeAssociations
                            where requested.Id == mapping.ModelProviderTypeAssociationId &&
                                  (creating || other.Id != mapping.Id) &&
                                  other.ProviderId != mapping.ProviderId &&
                                  other.ModelProviderTypeAssociation.ModelId != requested.ModelId
                            select other.Id;
            if (await conflicts.AnyAsync(cancellationToken))
                throw new MappingAliasModelConflictException();
        }

        // Match the original values in the UPDATE itself. A check before loading the
        // response graph leaves a race, and some writers do not advance UpdatedAt.
        private static async Task<bool> TryApplyPatchAsync(ConduitDbContext context, ModelProviderMapping updated,
            ModelProviderMappingSnapshot original, CancellationToken cancellationToken)
        {
            var affected = await context.ModelProviderMappings
                .Where(m => m.Id == updated.Id && m.Id == original.Id &&
                    m.ModelAlias == original.ModelAlias && m.ProviderModelId == original.ProviderModelId &&
                    m.ProviderId == original.ProviderId &&
                    m.ModelProviderTypeAssociationId == original.ModelProviderTypeAssociationId &&
                    m.ProviderOptions == original.ProviderOptions && m.IsEnabled == original.IsEnabled &&
                    m.RoutingPriority == original.RoutingPriority && m.RoutingWeight == original.RoutingWeight &&
                    m.CreatedAt == original.CreatedAt && m.UpdatedAt == original.UpdatedAt)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.ModelAlias, updated.ModelAlias)
                    .SetProperty(m => m.ProviderModelId, updated.ProviderModelId)
                    .SetProperty(m => m.ProviderId, updated.ProviderId)
                    .SetProperty(m => m.ModelProviderTypeAssociationId, updated.ModelProviderTypeAssociationId)
                    .SetProperty(m => m.ProviderOptions, updated.ProviderOptions)
                    .SetProperty(m => m.IsEnabled, updated.IsEnabled)
                    .SetProperty(m => m.RoutingPriority, updated.RoutingPriority)
                    .SetProperty(m => m.RoutingWeight, updated.RoutingWeight)
                    .SetProperty(m => m.UpdatedAt, updated.UpdatedAt), cancellationToken);
            return affected == 1;
        }
    }
}
