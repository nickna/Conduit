using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.ModelCatalogs;
using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Admin.Services;

/// <summary>A read-only comparison. Apply rebuilds the same comparison under the database write lock.</summary>
internal sealed class CatalogImportPlan(ConduitDbContext db, CatalogSnapshot snapshot)
{
    private readonly Dictionary<string, ModelAuthor> _authors = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Owner, string Series), ModelSeries> _series = [];
    private readonly Dictionary<(string Owner, string Series, string Name), Model?> _models = [];
    private readonly Dictionary<(ProviderType Provider, string Id), ModelProviderTypeAssociation> _links = [];
    private readonly Dictionary<int, ModelCostCatalogSource> _sources = [];
    private readonly HashSet<string> _costNames = new(StringComparer.Ordinal);

    public async Task<CatalogPreview> CompareAsync(string mode, CancellationToken ct)
    {
        // Load all links, including disabled and universal ones. An unselected link can
        // share a cost with a selected provider and must never be repriced implicitly.
        var links = await db.ModelProviderTypeAssociations.AsTracking().Include(x => x.ModelCost)
            .Include(x => x.Model).ToListAsync(ct);
        foreach (var link in links.Where(x => x.Provider.HasValue))
            _links.Add((link.Provider!.Value, link.Identifier), link);

        if (mode != "pricing")
        {
            foreach (var author in await db.ModelAuthors.AsTracking().ToListAsync(ct))
                _authors.Add(author.Name, author);
            foreach (var series in await db.ModelSeries.AsTracking().Include(x => x.Author).ToListAsync(ct))
                _series.Add((series.Author.Name, series.Name), series);
            foreach (var model in await db.Models.AsTracking().Include(x => x.Series).ThenInclude(x => x.Author).ToListAsync(ct))
            {
                var key = (model.Series.Author.Name, model.Series.Name, model.Name);
                if (!_models.TryAdd(key, model)) _models[key] = null; // ambiguous canonical identity
            }
        }
        if (mode != "models")
        {
            foreach (var source in await db.ModelCostCatalogSources.AsTracking().ToListAsync(ct))
                _sources.Add(source.AssociationId, source);
            _costNames.UnionWith(await db.ModelCosts.Select(x => x.CostName).ToListAsync(ct));
        }

        var items = new List<CatalogPreviewItem>();
        var token = new StringBuilder();
        Append(token, mode);
        Append(token, snapshot.Manifest.CatalogVersion);
        foreach (var provider in snapshot.Providers.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var entry = snapshot.Manifest.Providers.Single(p => p.Id == provider.Name);
            Append(token, provider.Name);
            Append(token, entry.ProviderType);
            if (mode != "pricing") Append(token, entry.Models.Sha256);
            if (mode != "models") Append(token, entry.Pricing.Sha256);

            var identifiers = mode == "pricing" ? provider.Prices.Keys : provider.Models.Keys;
            foreach (var id in identifiers.Order(StringComparer.Ordinal))
            {
                var link = _links.GetValueOrDefault(((ProviderType)entry.ProviderType, id));
                var model = provider.Models.GetValueOrDefault(id);
                var price = provider.Prices.GetValueOrDefault(id);
                var cost = link?.ModelCost;
                var source = link is null ? null : _sources.GetValueOrDefault(link.Id);
                var costHash = cost is null ? null : Fingerprint(cost);
                string? detail = null;
                var modelAction = "skip";
                var canonical = link?.Model;
                if (model is not null)
                {
                    if (CatalogModelMapper.MapTokenizer(model.TokenizerType) is null)
                    {
                        modelAction = "conflict";
                        detail = "Unrecognized tokenizer. Upgrade Conduit or configure this model manually.";
                    }
                    else if (link is not null)
                    {
                        modelAction = CatalogModelMapper.NeedsRefresh(link, model) ? "update" : "unchanged";
                    }
                    else if (_models.TryGetValue((model.Owner, model.Series, model.Name), out canonical) && canonical is null)
                    {
                        modelAction = "conflict";
                        detail = "Multiple local models match this author, series and name.";
                    }
                    else modelAction = "create";
                }

                var priceAction = "skip";
                if (price is not null)
                {
                    if (link is null && modelAction != "create")
                        detail ??= "Import this model before assigning a price.";
                    else if (price.Status != "priced")
                    {
                        priceAction = price.Status;
                        detail = cost is null
                            ? "No billable rate will be created. Review pricing before routing requests."
                            : "The current local price will remain in effect. Review it manually.";
                    }
                    else if (cost is null)
                        priceAction = "create";
                    else if (cost.ModelProviderTypeAssociations.Count > 1)
                    {
                        priceAction = "shared";
                        detail = "Selecting this price creates a separate rate for this identifier. Other links keep the shared price.";
                    }
                    else if (source is null || source.ModelCostId != cost.Id || source.Provider != provider.Name ||
                             source.Identifier != id || source.Fingerprint != costHash)
                    {
                        priceAction = "local";
                        detail = $"Selecting this price replaces the link to local pricing '{cost.CostName}' with a catalog price.";
                    }
                    else
                        priceAction = ReadRates(cost) == price.Rates ? "unchanged" : "update";
                }
                items.Add(new(provider.Name, id, modelAction, priceAction,
                    cost is null ? null : ReadRates(cost), price?.Rates, detail));

                Append(token, id);
                Append(token, modelAction);
                Append(token, priceAction);
                Append(token, link is null ? null : Fingerprint(link));
                Append(token, canonical is null ? null : Fingerprint(canonical));
                Append(token, costHash);
                Append(token, cost?.ModelProviderTypeAssociations.Count);
                Append(token, source is null ? null : Fingerprint(source));
            }
        }
        return new(snapshot.Manifest.CatalogVersion, Digest(token), items.ToArray());
    }

    // Use EF scalar metadata so new billing fields automatically participate in
    // override detection. PostgreSQL normalizes numeric scale and microseconds.
    private string Fingerprint(object entity)
    {
        var values = db.Entry(entity).CurrentValues;
        var text = new StringBuilder();
        foreach (var property in values.Properties.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            Append(text, property.Name);
            Append(text, values[property]);
        }
        return Digest(text);
    }

    private static void Append(StringBuilder text, object? value)
    {
        var normalized = value switch
        {
            null => null,
            decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
            DateTime date => (date.Ticks / 10).ToString(CultureInfo.InvariantCulture),
            byte[] bytes => Convert.ToHexString(bytes),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture)
        };
        text.Append(normalized?.Length ?? -1).Append(':').Append(normalized);
    }

    private static string Digest(StringBuilder value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));

    private static CatalogRates ReadRates(ModelCost cost)
    {
        var tokenRates = cost.EmbeddingCostPerMillionTokens is null && cost.AudioCostPerMinute is null &&
            cost.AudioCostPerThousandCharacters is null || cost.InputCostPerMillionTokens != 0 || cost.OutputCostPerMillionTokens != 0;
        return new()
        {
            InputPerMillionTokens = tokenRates ? cost.InputCostPerMillionTokens : null,
            OutputPerMillionTokens = tokenRates ? cost.OutputCostPerMillionTokens : null,
            CachedInputPerMillionTokens = cost.CachedInputCostPerMillionTokens,
            EmbeddingPerMillionTokens = cost.EmbeddingCostPerMillionTokens,
            AudioPerMinute = cost.AudioCostPerMinute,
            AudioPerThousandCharacters = cost.AudioCostPerThousandCharacters
        };
    }

    public ModelProviderTypeAssociation ResolveLink(CatalogSelection selection)
    {
        var provider = snapshot.Providers.Single(p => p.Name == selection.Provider);
        var type = (ProviderType)provider.Configuration.ProviderType;
        var id = selection.Identifier;
        _links.TryGetValue((type, id), out var existing);
        if (!selection.Model) return existing!;

        var data = provider.Models[id];
        var tokenizer = CatalogModelMapper.MapTokenizer(data.TokenizerType)!.Value;
        if (existing is not null)
        {
            CatalogModelMapper.Apply(existing, data);
            if (CatalogModelMapper.CanRefreshCanonical(existing.Model))
                CatalogModelMapper.Apply(existing.Model, data, tokenizer);
            return existing;
        }

        if (!_authors.TryGetValue(data.Owner, out var author))
        {
            author = new ModelAuthor { Name = data.Owner, WebsiteUrl = provider.Configuration.WebsiteUrl };
            _authors.Add(data.Owner, author);
        }
        if (!_series.TryGetValue((data.Owner, data.Series), out var series))
        {
            series = new ModelSeries { Name = data.Series, Author = author, TokenizerType = tokenizer };
            _series.Add((data.Owner, data.Series), series);
        }
        if (!_models.TryGetValue((data.Owner, data.Series, data.Name), out var model))
        {
            model = new Model
            {
                Series = series, Name = data.Name, Description = data.Notes,
                ModelCardUrl = provider.Configuration.ModelCardUrl, ModelParameters = "{}"
            };
            CatalogModelMapper.Apply(model, data, tokenizer);
            _models.Add((data.Owner, data.Series, data.Name), model);
        }
        var link = new ModelProviderTypeAssociation { Identifier = id, Provider = type, Model = model!, IsPrimary = true };
        CatalogModelMapper.Apply(link, data);
        db.ModelProviderTypeAssociations.Add(link);
        return link;
    }

    public void SetPrice(ModelProviderTypeAssociation link, CatalogPreviewItem item)
    {
        var rates = item.Proposed!;
        // A local or shared configuration may contain rules, schedules, discounts or
        // overrides outside this contract. Keep it intact, including all other links.
        if (item.PriceAction != "update")
        {
            var baseName = $"{item.Provider}/{item.Identifier}";
            var name = baseName;
            for (int i = 2; !_costNames.Add(name); ++i) name = $"{baseName} ({i})";
            link.ModelCost = new ModelCost { CostName = name, Description = $"Catalog pricing for {baseName}" };
            db.ModelCosts.Add(link.ModelCost);
        }
        var cost = link.ModelCost!;
        cost.ModelType = rates.EmbeddingPerMillionTokens.HasValue ? "embedding" :
            rates.AudioPerMinute.HasValue || rates.AudioPerThousandCharacters.HasValue ? "audio" : "chat";
        cost.InputCostPerMillionTokens = rates.InputPerMillionTokens ?? 0;
        cost.OutputCostPerMillionTokens = rates.OutputPerMillionTokens ?? 0;
        cost.CachedInputCostPerMillionTokens = rates.CachedInputPerMillionTokens;
        cost.EmbeddingCostPerMillionTokens = rates.EmbeddingPerMillionTokens;
        cost.AudioCostPerMinute = rates.AudioPerMinute;
        cost.AudioCostPerThousandCharacters = rates.AudioPerThousandCharacters;
        cost.UpdatedAt = DateTime.UtcNow;
    }

    public void RecordPrice(ModelProviderTypeAssociation link, CatalogPreviewItem item)
    {
        if (!_sources.TryGetValue(link.Id, out var source))
        {
            source = new ModelCostCatalogSource { AssociationId = link.Id };
            db.ModelCostCatalogSources.Add(source);
        }
        source.ModelCostId = link.ModelCost!.Id;
        source.Provider = item.Provider;
        source.Identifier = item.Identifier;
        source.CatalogVersion = snapshot.Manifest.CatalogVersion;
        source.Fingerprint = Fingerprint(link.ModelCost);
    }
}
