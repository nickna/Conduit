using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.ModelCatalogs;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ConduitLLM.Admin.Services;

public interface IModelCatalogService
{
    Task<CatalogPreview> PreviewAsync(CatalogPreviewRequest request, CancellationToken ct);
    Task<CatalogApplyResult> ApplyAsync(CatalogApplyRequest request, CancellationToken ct);
}

public sealed class ModelCatalogService(
    IModelCatalogClient client,
    IDbContextFactory<ConduitDbContext> factory,
    IEventBus events,
    ILogger<ModelCatalogService> logger,
    IModelCatalogOutbox? outbox = null) : IModelCatalogService
{
    public async Task<CatalogPreview> PreviewAsync(CatalogPreviewRequest request, CancellationToken ct)
    {
        var snapshot = await client.LoadAsync(request.Providers, request.Mode, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await new CatalogImportPlan(db, snapshot).CompareAsync(request.Mode, ct);
    }

    public async Task<CatalogApplyResult> ApplyAsync(CatalogApplyRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token) || request.Selections is not { Length: > 0 and <= 10000 })
            throw new ArgumentException("A preview token and at least one selected change are required.");

        // Never accept URLs or rates supplied by the browser. Download before taking locks.
        var snapshot = await client.LoadAsync(request.Providers, request.Mode, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        Func<Task>? dispatch = null;
        var result = await ResourceMutationGuard.ExecuteOnceAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // Serialize this infrequent operation with manual edits and other imports,
            // including inserts for keys that did not exist at preview time. Reads continue.
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlRawAsync("""
                    LOCK TABLE "ModelAuthors", "ModelSeries", "Models", "ModelCosts",
                        "ModelIdentifiers", "ModelCostCatalogSources" IN SHARE ROW EXCLUSIVE MODE
                    """, ct);

            var plan = new CatalogImportPlan(db, snapshot);
            var preview = await plan.CompareAsync(request.Mode, ct);
            if (preview.Token != request.Token)
                throw new DbUpdateConcurrencyException("Catalog preview is out of date.");

            var items = preview.Items.ToDictionary(x => (x.Provider, x.Identifier));
            var changes = new List<(ModelProviderTypeAssociation Link, CatalogPreviewItem Item)>();
            int created = 0, updated = 0, newPrices = 0, revisedPrices = 0;
            foreach (var selection in request.Selections)
            {
                if (selection is null or { Model: false, Price: false })
                    throw new ArgumentException("Select a model or a price for each change.");
                if (!items.Remove((selection.Provider, selection.Identifier), out var item))
                    throw new ArgumentException("Select each identifier from the preview at most once.");
                if (selection.Model && item.ModelAction is not ("create" or "update"))
                    throw new ArgumentException("The selected model has no available change.");
                if (selection.Price && item.PriceAction is not ("create" or "update" or "local" or "shared"))
                    throw new ArgumentException("The selected price has no available change.");
                if (!selection.Model && item.ModelAction == "create")
                    throw new ArgumentException("Include the model when importing its first price.");

                var link = plan.ResolveLink(selection);
                if (selection.Model)
                {
                    if (item.ModelAction == "create") created++;
                    else updated++;
                }
                if (!selection.Price) continue;
                plan.SetPrice(link, item);
                changes.Add((link, item));
                if (item.PriceAction == "create") newPrices++;
                else revisedPrices++;
            }

            await db.SaveChangesAsync(ct); // obtain generated identifier and price keys
            foreach (var (link, item) in changes)
                plan.RecordPrice(link, item);
            if (changes.Count != 0)
            {
                // One envelope per import. Every price notification clears the entire
                // billing and discovery regions, even if just one price changed.
                var first = changes[0];
                var change = new ModelCostChanged
                {
                    ModelCostId = first.Link.ModelCost!.Id, CostName = first.Link.ModelCost.CostName,
                    AdditionalModelCostIds = changes.Count == 1 ? null :
                        changes.Skip(1).Select(x => x.Link.ModelCost!.Id).ToArray(),
                    ChangeType = first.Item.PriceAction == "update" ? "Updated" : "Created",
                    ChangedProperties = ["Cost", nameof(ModelCost.ModelProviderTypeAssociations)],
                    CorrelationId = request.Token
                };
                dispatch = outbox is null
                    ? () => events.PublishAsync(change)
                    : await outbox.EnlistAsync(transaction.GetDbTransaction(), change);
            }
            else if (created + updated > 0)
            {
                // Price changes also invalidate discovery. Metadata-only imports need
                // their own durable event in the same transaction as the model writes.
                var change = new DiscoveryCacheInvalidationRequested
                {
                    Reason = "Provider catalog metadata imported", RequestedBy = "Admin User", CorrelationId = request.Token
                };
                dispatch = outbox is null
                    ? () => events.PublishAsync(change)
                    : await outbox.EnlistAsync(transaction.GetDbTransaction(), change);
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new CatalogApplyResult(created, updated, newPrices, revisedPrices, items.Count);
        });

        // Durable deliveries are already committed. Never replay a successful import
        // because an immediate notification failed.
        if (dispatch is not null)
        {
            try { await dispatch(); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                logger.LogWarning(ex, "Immediate catalog cache invalidation failed for {Token}", request.Token);
            }
        }
        return result;
    }
}
