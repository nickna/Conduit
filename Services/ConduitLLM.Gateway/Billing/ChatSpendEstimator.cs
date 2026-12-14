using System.Text.Json;

using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Billing;

public sealed record ChatSpendEstimate(
    bool Succeeded,
    decimal Amount,
    int PromptTokens,
    int MaximumOutputTokens,
    int? ModelCostId,
    string? FailureReason = null);

public interface IChatSpendEstimator
{
    Task<ChatSpendEstimate> EstimateMaximumCostAsync(
        ChatCompletionRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class ChatSpendEstimator : IChatSpendEstimator
{
    /// <summary>
    /// Admission and restart use the identical projected body and frozen policy. Reserve a
    /// token per wire byte for text, including schemas, tool arguments and chat framing.
    /// A remote image cannot be estimated from its URL, so it needs a known input ceiling.
    /// Round each row upward to eight decimals before summing the job hold.
    /// </summary>
    internal static decimal EstimateBatchMaximum(BatchRewriteItem item, BatchPricingSnapshot prices)
    {
        var request = item.Request;
        BatchInputException Unbounded() => new(item.LineNumber, "The batch cannot bound the cost of this request.");
        if (item.WireBodyBytes <= 0 || item.MaximumOutputTokens <= 0 || request.N is <= 0 ||
            request.ExtensionData is { Count: > 0 } || request.WebSearchOptions != null ||
            request.Audio != null || request.Modalities?.Any(m => m != "text") == true ||
            request.ServiceTier is not (null or "default") || request.Prediction != null ||
            request.PromptCacheOptions != null || request.PromptCacheRetention != null ||
            request.Reasoning?.MaxTokens != null)
            throw Unbounded();

        int input = Math.Min(item.WireBodyBytes, prices.MaximumInputTokens ?? int.MaxValue);
        foreach (var message in request.Messages)
        {
            if (message.Images != null || message.Audio != null ||
                message.ExtensionData?.Keys.Any(k => k is not ("function_call" or "refusal")) == true)
                throw Unbounded();
            if (message.Content is not JsonElement { ValueKind: JsonValueKind.Array } parts) continue;
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("prompt_cache_breakpoint", out _)) throw Unbounded();
                switch (part.GetProperty("type").GetString())
                {
                    case "text": case "refusal": break;
                    case "image_url": input = prices.MaximumInputTokens ?? throw Unbounded(); break;
                    default: throw Unbounded();
                }
            }
        }
        try
        {
            // Cover providers that repeat the prompt for each choice. The projected output
            // maximum already includes all choices and is the limit sent on the wire.
            var amount = CostCalculationService.EstimateBatchChargeBound(prices,
                checked(input * (request.N ?? 1)), item.MaximumOutputTokens);
            var rounded = decimal.Round(amount, 8, MidpointRounding.ToPositiveInfinity);
            if (rounded <= 0 || rounded > BatchAmountLimits.MaxItem) throw Unbounded();
            return rounded;
        }
        catch (Exception ex) when (ex is OverflowException or InvalidDataException)
        {
            throw Unbounded();
        }
    }

    private readonly IModelProviderMappingReader _mappingService;
    private readonly ITokenCounter _tokenCounter;
    private readonly ICostCalculationService _costCalculationService;
    private readonly BillingAdmissionOptions _options;

    public ChatSpendEstimator(
        IModelProviderMappingReader mappingService,
        ITokenCounter tokenCounter,
        ICostCalculationService costCalculationService,
        IOptions<BillingAdmissionOptions> options)
    {
        _mappingService = mappingService;
        _tokenCounter = tokenCounter;
        _costCalculationService = costCalculationService;
        _options = options.Value;
    }

    public async Task<ChatSpendEstimate> EstimateMaximumCostAsync(
        ChatCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        var mapping = await _mappingService.GetMappingByModelAliasAsync(request.Model);
        if (mapping is null)
        {
            return Failed("No active model-provider mapping is available");
        }

        // A models-only import can leave a provider identifier unpriced. An alias
        // lookup could pick another provider's rate for the very same identifier.
        if (mapping.ModelProviderTypeAssociation is { Provider: not null, ModelCostId: null })
        {
            return Failed("No price is configured for the selected provider identifier");
        }

        var maximumOutputTokens = request.MaxCompletionTokens ??
                                  request.MaxTokens ??
                                  mapping.ModelProviderTypeAssociation?.MaxOutputTokens ??
                                  mapping.ModelProviderTypeAssociation?.Model?.MaxOutputTokens ??
                                  _options.DefaultMaximumOutputTokens;
        maximumOutputTokens = Math.Min(maximumOutputTokens, _options.MaximumOutputTokensCap);
        if (maximumOutputTokens <= 0)
        {
            return Failed("A positive maximum output-token bound is required");
        }

        var promptEstimate = await _tokenCounter.EstimateTokenCountAsync(request.Model, request.Messages, request.Tools);

        // The reservation must bound the real cost, so a count produced with a stand-in
        // vocabulary or the chars/4 heuristic is padded by a fidelity-sized buffer (#1233).
        // Reconciliation against actual usage releases any excess.
        var promptTokens = promptEstimate.Fidelity switch
        {
            TokenCountFidelity.Exact => promptEstimate.Tokens,
            TokenCountFidelity.ApproximateVocabulary =>
                (int)Math.Ceiling(promptEstimate.Tokens * (1 + _options.ApproximateVocabularyPromptBuffer)),
            _ => (int)Math.Ceiling(promptEstimate.Tokens * (1 + _options.CharacterHeuristicPromptBuffer))
        };

        var usage = new Usage
        {
            PromptTokens = promptTokens,
            CompletionTokens = maximumOutputTokens,
            TotalTokens = checked(promptTokens + maximumOutputTokens)
        };
        var modelCostId = mapping.ModelProviderTypeAssociation?.ModelCostId;
        var amount = modelCostId.HasValue
            ? await _costCalculationService.CalculateCostByIdAsync(modelCostId.Value, usage, cancellationToken)
            : await _costCalculationService.CalculateCostAsync(request.Model, usage, cancellationToken);
        if (amount <= 0m)
        {
            return Failed("Pricing did not produce a positive bounded reservation amount");
        }

        return new ChatSpendEstimate(
            true,
            amount,
            promptTokens,
            maximumOutputTokens,
            modelCostId);
    }

    private static ChatSpendEstimate Failed(string reason) =>
        new(false, 0m, 0, 0, null, reason);
}
