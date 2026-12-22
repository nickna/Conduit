using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Persistence;
using ConduitLLM.Providers.Batches;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Explicit execution opt-in by provider instance and upstream model, independent of cost records.</summary>
public sealed class BatchRoutingOptions
{
    public Dictionary<int, BatchProviderOptions> Providers { get; set; } = [];
}

public sealed class BatchProviderOptions
{
    public bool Enabled { get; set; }
    public string[] Models { get; set; } = [];
}

internal sealed record BatchCandidate(
    ModelProviderMapping Mapping, BatchProviderAccount Account, BatchRewriteTarget Target,
    BatchPricingSnapshot Pricing, ModelCapabilitiesDto Capabilities)
{
    public long Bytes;
    public decimal EstimatedCost { get; set; }
    public decimal MaximumCharge { get; set; }
}

internal sealed class BatchRouteResolver(
    BatchRoutePolicy policy, IProviderRepository providers, IBatchProviderClientFactory clients,
    BatchJsonlProcessor jsonl, IOptionsSnapshot<BatchRoutingOptions> options, TimeProvider? clock = null)
{
    public async Task<List<BatchCandidate>> CandidatesAsync(string alias, string endpoint, string window, CancellationToken ct)
    {
        var candidates = new List<BatchCandidate>();
        var instances = new Dictionary<int, Provider?>();
        var accounts = new Dictionary<int, BatchProviderAccount?>();
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        // The shared reader already matched the alias using the database key.
        // OrdinalIgnoreCase would discard valid ICU matches such as Straße and STRASSE.
        foreach (var mapping in await policy.GetMappingsAsync(alias, ct))
        {
            options.Value.Providers.TryGetValue(mapping.ProviderId, out var config);
            if (config != null && (!config.Enabled || !config.Models.Contains(mapping.ProviderModelId, StringComparer.Ordinal)))
                continue;

            var type = mapping.Provider.ProviderType;
            if (!BatchProviderCatalog.TryGet(type, out var caps) || endpoint != BatchProviderCapabilities.ChatEndpoint ||
                !caps.SupportedCompletionWindows.Contains(window) || !caps.SupportsModel(mapping.ProviderModelId, true))
                continue;

            var association = mapping.ModelProviderTypeAssociation;
            if (association.Provider is { } expected && expected != type) continue;
            if (association.Model is not { IsActive: true } model) continue;
            var capabilities = ModelCapabilityResolver.Resolve(model, association);
            if (!capabilities.SupportsChat) continue;
            var limits = jsonl.ResolveLimits(capabilities.MaxOutputTokens);
            if (limits.Maximum <= 0 || limits.Default <= 0) continue;

            if (!instances.TryGetValue(mapping.ProviderId, out var instance))
                instances[mapping.ProviderId] = instance = await providers.GetByIdAsync(mapping.ProviderId, ct);
            if (instance == null || !instance.IsEnabled || instance.Id != mapping.ProviderId || instance.ProviderType != type ||
                !BatchProviderRollout.Allows(type, instance.Settings, mapping.ProviderModelId, config != null))
                continue;
            var pricing = Snapshot(association, instance, capabilities.MaxInputTokens, now);
            if (pricing == null) continue;

            if (!accounts.TryGetValue(instance.Id, out var account))
                accounts[instance.Id] = account = await SelectAccountAsync(instance, ct);
            if (account == null) continue;
            var target = new BatchRewriteTarget(type, alias, mapping.ProviderModelId, true, CompletionWindow: window)
            {
                FrozenLimits = limits
            };
            candidates.Add(new(mapping, account.Value, target, pricing, capabilities));
        }
        return candidates;
    }

    public async Task<BatchCandidate?> SelectAsync(string alias, IReadOnlyList<BatchCandidate> candidates, CancellationToken ct)
    {
        var ranked = await policy.OrderAsync(alias, candidates.Select(c => c.Mapping).ToArray(),
            candidates.ToDictionary(c => c.Mapping.Id, c => c.EstimatedCost), ct);
        return ranked.Count == 0 ? null : candidates.Single(c => c.Mapping.Id == ranked[0].Id);
    }

    private async Task<BatchProviderAccount?> SelectAccountAsync(Provider provider, CancellationToken ct)
    {
        foreach (var key in BatchRoutePolicy.EnabledCredentials(provider.ProviderKeyCredentials))
        {
            if (key.ProviderId != provider.Id || key.Id <= 0) continue;
            try
            {
                var account = BatchProviderClientFactory.Bind(provider, key);
                // Check the current binding and protected secret locally before ranking.
                // Only admission may choose another credential.
                _ = await clients.CreateAsync(account, ct);
                return account;
            }
            catch (ConfigurationException)
            {
                // A broken credential disqualifies this account before any job is pinned.
                continue;
            }
        }
        return null;
    }

    private static BatchPricingSnapshot? Snapshot(ModelProviderTypeAssociation association, Provider provider,
        int? maximumInputTokens, DateTime now)
    {
        var cost = association.ModelCost;
        // Execution and pricing must both be enabled. An explicit invalid override never
        // silently falls back to the provider default.
        if (cost == null || cost.Id <= 0 || cost.Id != association.ModelCostId || !cost.IsActive ||
            cost.EffectiveDate > now || cost.ExpiryDate <= now || cost.PricingModel != PricingModel.Standard ||
            !cost.SupportsBatchProcessing || !ModelCost.IsChatPriceType(cost.ModelType) || maximumInputTokens is <= 0 ||
            cost.InputCostPerMillionTokens <= 0 || cost.OutputCostPerMillionTokens <= 0 ||
            cost.CachedInputCostPerMillionTokens < 0 || cost.CachedInputWriteCostPerMillionTokens < 0 ||
            cost.ReasoningCostPerMillionTokens < 0 ||
            (provider.TrustProviderReportedCosts && provider.ProviderCostMarkupMultiplier <= 0))
            return null;

        var multiplier = cost.BatchProcessingMultiplier ?? BatchProviderRollout.DefaultMultiplier(provider.ProviderType) ?? 0m;
        if (multiplier is <= 0 or >= 1) return null;

        // Groq bills cached batch tokens at the same rate as uncached input.
        var uniform = BatchProviderRollout.UniformCache(provider.ProviderType);
        return new(cost.InputCostPerMillionTokens, cost.OutputCostPerMillionTokens, multiplier,
            uniform ? cost.InputCostPerMillionTokens : cost.CachedInputCostPerMillionTokens,
            uniform ? cost.InputCostPerMillionTokens : cost.CachedInputWriteCostPerMillionTokens,
            provider.TrustProviderReportedCosts, provider.ProviderCostMarkupMultiplier > 0 ? provider.ProviderCostMarkupMultiplier : 1m,
            cost.Id, cost.ReasoningCostPerMillionTokens, maximumInputTokens,
            uniform ? new(cost.CachedInputCostPerMillionTokens, cost.CachedInputWriteCostPerMillionTokens) : null);
    }
}
