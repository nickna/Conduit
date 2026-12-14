using System.Data.Common;

using ConduitLLM.Core.Events;

namespace ConduitLLM.Core.Interfaces;

/// <summary>Stages a price invalidation on the transaction that owns the price and its links.</summary>
public interface IModelCostChangeOutbox
{
    /// <summary>
    /// Persist the message before commit or throw. Invoke the returned dispatch only after commit.
    /// The durable transport can recover it if immediate dispatch fails.
    /// </summary>
    Task<Func<Task>> EnlistAsync(DbTransaction transaction, ModelCostChanged change);
}

/// <summary>Stages either price or metadata invalidation in the catalog import transaction.</summary>
public interface IModelCatalogOutbox : IModelCostChangeOutbox
{
    /// <summary>Persist a discovery event for a model-only import. Invoke the returned dispatch after commit.</summary>
    Task<Func<Task>> EnlistAsync(DbTransaction transaction, DiscoveryCacheInvalidationRequested change);
}
