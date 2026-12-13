using System.Data.Common;

using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;

using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace ConduitLLM.Messaging.Wolverine;

/// <summary>Uses the Admin PostgreSQL outbox on the price repository's existing transaction.</summary>
public sealed class ModelCostChangeOutbox(IWolverineRuntime runtime) : IModelCostChangeOutbox
{
    /// <inheritdoc />
    public async Task<Func<Task>> EnlistAsync(DbTransaction transaction, ModelCostChanged change)
    {
        var outbox = new MessageContext(runtime);
        if (!outbox.TryFindMessageDatabase(out var database) || database is null)
            throw new InvalidOperationException("Price invalidation requires durable PostgreSQL messaging.");

        // The repository owns the transaction. This wrapper only stages the envelope.
        using var envelopes = new DatabaseEnvelopeTransaction(database, transaction);
        outbox.EnlistInOutbox(envelopes);
        await outbox.PublishAsync(change);
        return outbox.FlushOutgoingMessagesAsync;
    }
}
