using System.Data.Common;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Repositories
{
    /// <summary>Reads the complete graphs for one identifier, including future candidates.</summary>
    internal interface IModelCostCandidates
    {
        Task<List<ModelCost>> GetCandidatesAsync(string identifier, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Repository implementation for model costs using Entity Framework Core.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This repository provides data access operations for model cost entities using Entity Framework Core.
    /// It extends RepositoryBase for standard CRUD operations and implements domain-specific methods
    /// from IModelCostRepository.
    /// </para>
    /// <para>
    /// ModelCost entities store pricing information for different LLM models, including input token costs,
    /// output token costs, and additional costs for specific operations like embeddings or image generation.
    /// This repository enables the application to manage these cost records and calculate usage expenses.
    /// </para>
    /// </remarks>
    public class ModelCostRepository : RepositoryBase<ModelCost, int>, IModelCostRepository, IModelCostCandidates
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ModelCostRepository"/> class.
        /// </summary>
        /// <param name="dbContextFactory">The database context factory used to create DbContext instances.</param>
        /// <param name="logger">The logger for recording diagnostic information.</param>
        public ModelCostRepository(
            IDbContextFactory<ConduitDbContext> dbContextFactory,
            ILogger<ModelCostRepository> logger)
            : base(dbContextFactory, logger)
        {
        }

        /// <inheritdoc/>
        protected override DbSet<ModelCost> GetDbSet(ConduitDbContext context)
        {
            return context.ModelCosts;
        }

        /// <inheritdoc/>
        protected override IQueryable<ModelCost> ApplyDefaultIncludes(IQueryable<ModelCost> query)
        {
            return query
                .Include(m => m.ModelProviderTypeAssociations)
                    .ThenInclude(mpta => mpta.Model);
        }

        /// <inheritdoc/>
        protected override IQueryable<ModelCost> ApplyDefaultOrdering(IQueryable<ModelCost> query)
        {
            return query.OrderBy(m => m.CostName);
        }

        Task<List<ModelCost>> IModelCostCandidates.GetCandidatesAsync(
            string identifier, CancellationToken cancellationToken) =>
            ExecuteAsync(context =>
            {
                var matches = context.ModelCosts.AsNoTracking().Where(cost => cost.IsActive &&
                    cost.ModelProviderTypeAssociations.Any(link => link.IsEnabled && link.Identifier == identifier));
                return ApplyDefaultOrdering(ApplyDefaultIncludes(matches)).ToListAsync(cancellationToken);
            }, cancellationToken, nameof(IModelCostCandidates.GetCandidatesAsync));

        private static IQueryable<ModelCost> ApplyProviderFilter(
            IQueryable<ModelCost> query,
            ConduitDbContext context,
            int providerId)
        {
            var providerAssociationIds = context.ModelProviderMappings
                .AsNoTracking()
                .Where(mapping => mapping.ProviderId == providerId)
                .Select(mapping => mapping.ModelProviderTypeAssociationId);

            return query.Where(cost => cost.ModelProviderTypeAssociations.Any(association =>
                association.IsEnabled && providerAssociationIds.Contains(association.Id)));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Overrides the graph-traversing <c>DbSet.Update()</c> in the base class and marks only
        /// the root <see cref="ModelCost"/> entity as modified. Entities returned by
        /// <c>GetByIdAsync</c>/<c>GetByCostNameAsync</c> carry the included
        /// ModelProviderTypeAssociations → Model graph, and <c>Model.Series</c> is a phantom
        /// <c>new ModelSeries()</c> (Id = 0, with a phantom <c>ModelAuthor</c>) because the
        /// query does not include it. A graph-wide Update() attached those phantoms as Added,
        /// inserting empty ModelSeries/ModelAuthor rows and failing with unique-constraint
        /// violations on subsequent saves (issue #977). For association changes use
        /// <see cref="SaveWithAssociationsAsync"/>.
        /// </remarks>
        public override async Task<bool> UpdateAsync(ModelCost entity, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entity);

            await using var context = await DbContextFactory.CreateDbContextAsync(cancellationToken);

            OnBeforeUpdate(entity);

            // Attach only the root entity — never the detached navigation graph.
            context.Entry(entity).State = EntityState.Modified;
            int rowsAffected = await context.SaveChangesAsync(cancellationToken);

            return rowsAffected > 0;
        }

        /// <inheritdoc/>
        public async Task<(int Id, bool AssociationsChanged)> SaveWithAssociationsAsync(
            ModelCost? original, ModelCost? replacement, IReadOnlyCollection<int>? associationIds,
            Func<DbTransaction, int, bool, Task>? beforeCommit,
            CancellationToken cancellationToken = default)
        {
            if (original is null) ArgumentNullException.ThrowIfNull(replacement);
            if (replacement is not null && replacement.Id != (original?.Id ?? 0))
                throw new ArgumentException("The replacement must have the same price ID as the original.");
            await using var context = await DbContextFactory.CreateDbContextAsync(cancellationToken);
            var requested = associationIds?.ToHashSet();
            return await ResourceMutationGuard.ExecuteOnceAsync(context, async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

                ModelCost row;
                if (original is null)
                {
                    // Only the price row belongs to this insert, never the caller's graph.
                    row = replacement!.CopyScalarValues();
                    OnBeforeCreate(row);
                    context.ModelCosts.Add(row);
                    await context.SaveChangesAsync(cancellationToken); // Obtain the price ID before assigning links.
                }
                else
                {
                    row = await LockOriginalAsync(context, original, cancellationToken);
                }

                var changed = replacement is not null && requested is not null &&
                    await ReplaceAssociationsAsync(context, row.Id, requested, cancellationToken);
                if (original is not null)
                {
                    if (replacement is null)
                        context.ModelCosts.Remove(row);
                    else
                    {
                        context.Entry(row).CurrentValues.SetValues(context.Entry(replacement).CurrentValues);
                        // Link updates bypass EF tracking. Advance the price snapshot for those edits
                        // too, even when both writes occur in the same PostgreSQL microsecond.
                        if (changed || context.ChangeTracker.HasChanges())
                        {
                            OnBeforeUpdate(row);
                            if (row.UpdatedAt - original.UpdatedAt < TimeSpan.FromMicroseconds(1))
                                row.UpdatedAt = original.UpdatedAt.AddMicroseconds(1);
                        }
                    }
                    await context.SaveChangesAsync(cancellationToken);
                }

                if (beforeCommit is not null)
                    await beforeCommit(transaction.GetDbTransaction(), row.Id, changed);

                await transaction.CommitAsync(cancellationToken);
                return (row.Id, changed);
            });
        }

        private static async Task<ModelCost> LockOriginalAsync(
            ConduitDbContext context, ModelCost original, CancellationToken cancellationToken)
        {
            // Acquire the write lock before reading, as in ResourceMutationGuard. Check every
            // persisted field because a concurrent writer may preserve the timestamp.
            var query = context.ModelCosts.Where(c => c.Id == original.Id);
            var matched = await query.ExecuteUpdateAsync(
                setters => setters.SetProperty(c => c.UpdatedAt, c => c.UpdatedAt), cancellationToken);
            if (matched == 0)
                throw new KeyNotFoundException($"Model cost with ID '{original.Id}' not found");

            var row = await query.SingleAsync(cancellationToken);
            var current = context.Entry(row).CurrentValues;
            var expected = context.Entry(original).CurrentValues;
            if (current.Properties.Any(p => !Equals(current[p], expected[p])))
                throw new DbUpdateConcurrencyException("The model cost changed during the operation.");
            return row;
        }

        private static async Task<bool> ReplaceAssociationsAsync(
            ConduitDbContext context, int priceId, HashSet<int> requested, CancellationToken cancellationToken)
        {
            var associations = context.ModelProviderTypeAssociations;
            // Test ownership in the UPDATE itself. A concurrent claim by another price
            // must not be cleared by writing a stale list of previously owned IDs.
            var removed = await associations.Where(a => a.ModelCostId == priceId && !requested.Contains(a.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.ModelCostId, (int?)null), cancellationToken);
            if (requested.Count == 0) return removed > 0;

            var selected = associations.Where(a => requested.Contains(a.Id));
            var assigned = await selected.Where(a => a.ModelCostId != priceId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.ModelCostId, priceId), cancellationToken);
            if (await selected.CountAsync(a => a.ModelCostId == priceId, cancellationToken) != requested.Count)
                throw new ArgumentException("One or more model provider associations do not exist.");

            return removed > 0 || assigned > 0;
        }

        /// <inheritdoc/>
        public async Task<ModelCost?> GetByCostNameAsync(string costName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(costName))
            {
                throw new ArgumentException("Cost name cannot be null or empty", nameof(costName));
            }

            return await ExecuteAsync(async context =>
            {
                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                return await query.FirstOrDefaultAsync(m => m.CostName == costName, cancellationToken);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        [Obsolete("Use GetByProviderPaginatedAsync instead. This method loads all records into memory and will be removed in a future version.")]
        public async Task<List<ModelCost>> GetByProviderAsync(int providerId, CancellationToken cancellationToken = default)
        {
            return await ExecuteAsync(async context =>
            {
                // Verify provider exists
                var provider = await context.Providers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == providerId, cancellationToken);

                if (provider == null)
                {
                    Logger.LogWarning("No provider found with ID {ProviderId}", providerId);
                    return new List<ModelCost>();
                }

                var hasProviderMappings = await context.ModelProviderMappings
                    .AsNoTracking()
                    .AnyAsync(mapping => mapping.ProviderId == providerId, cancellationToken);

                if (!hasProviderMappings)
                {
                    Logger.LogInformation("No model mappings found for provider {ProviderId}", providerId);
                    return new List<ModelCost>();
                }

                // Get model costs associated with models from this provider
                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                query = ApplyProviderFilter(query, context, providerId);
                query = ApplyDefaultOrdering(query);

                return await query.ToListAsync(cancellationToken);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task<(List<ModelCost> Items, int TotalCount)> GetByProviderPaginatedAsync(
            int providerId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            (pageNumber, pageSize) = NormalizePagination(pageNumber, pageSize);

            return await ExecuteAsync(async context =>
            {
                // Verify provider exists
                var provider = await context.Providers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == providerId, cancellationToken);

                if (provider == null)
                {
                    Logger.LogWarning("No provider found with ID {ProviderId}", providerId);
                    return (new List<ModelCost>(), 0);
                }

                var query = GetDbSet(context).AsNoTracking();
                query = ApplyDefaultIncludes(query);
                query = ApplyProviderFilter(query, context, providerId);

                var totalCount = await query.CountAsync(cancellationToken);

                query = ApplyDefaultOrdering(query);
                var items = await query
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(cancellationToken);

                return (items, totalCount);
            }, cancellationToken);
        }
    }
}
