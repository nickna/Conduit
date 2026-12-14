using System.Data.Common;

using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;

using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace ConduitLLM.Messaging.Wolverine;

/// <summary>Uses the Admin PostgreSQL outbox on the caller's existing transaction.</summary>
public sealed class ModelCatalogOutbox(IWolverineRuntime runtime) : IModelCatalogOutbox
{
    /// <inheritdoc />
    public Task<Func<Task>> EnlistAsync(DbTransaction transaction, ModelCostChanged change) =>
        StageAsync(transaction, change);

    /// <inheritdoc />
    public Task<Func<Task>> EnlistAsync(DbTransaction transaction, DiscoveryCacheInvalidationRequested change) =>
        StageAsync(transaction, change);

    private async Task<Func<Task>> StageAsync<T>(DbTransaction transaction, T change) where T : class
    {
        var outbox = new MessageContext(runtime);
        if (!outbox.TryFindMessageDatabase(out var database) || database is null)
            throw new InvalidOperationException("Catalog invalidation requires durable PostgreSQL messaging.");

        // The caller owns the transaction. This wrapper only stages the envelope.
        using var envelopes = new DatabaseEnvelopeTransaction(database, transaction);
        outbox.EnlistInOutbox(envelopes);
        await outbox.PublishAsync(change);
        return outbox.FlushOutgoingMessagesAsync;
    }
}
