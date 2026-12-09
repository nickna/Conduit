using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Services
{
    /// <summary>
    /// Service that estimates usage when providers don't return usage data in streaming responses.
    /// Uses conservative estimation to prevent undercharging customers.
    /// </summary>
    public class UsageEstimationService : IUsageEstimationService
    {
        private readonly ITokenCounter _tokenCounter;
        private readonly ILogger<UsageEstimationService> _logger;
        
        /// <summary>
        /// Buffer percentage added to estimated tokens to ensure we don't undercharge, sized by
        /// how the count was produced (#1233).
        /// </summary>
        /// <remarks>
        /// An exact count keeps the historical 10% — the per-message overhead arithmetic is still
        /// an estimate. A stand-in vocabulary (Claude counted with cl100k_base, ...) is typically
        /// 10-30% off, and the chars/4 heuristic under-counts English prose by 20-40% and CJK by
        /// far more, so those tiers carry proportionally larger buffers.
        /// </remarks>
        private static double BufferFor(TokenCountFidelity fidelity) => fidelity switch
        {
            TokenCountFidelity.Exact => 0.10,
            TokenCountFidelity.ApproximateVocabulary => 0.20,
            _ => 0.40,
        };

        public UsageEstimationService(
            ITokenCounter tokenCounter,
            IImageTokenCalculator imageTokenCalculator,
            ILogger<UsageEstimationService> logger)
        {
            _tokenCounter = tokenCounter ?? throw new ArgumentNullException(nameof(tokenCounter));
            // Retain the constructor contract. Character estimates use only local image data.
            ArgumentNullException.ThrowIfNull(imageTokenCalculator);
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <inheritdoc/>
        public async Task<Usage> EstimateUsageFromStreamingResponseAsync(
            string modelId,
            List<Message> inputMessages,
            string streamedContent,
            IReadOnlyList<Tool>? tools = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(modelId))
                throw new ArgumentNullException(nameof(modelId));
            if (inputMessages == null || inputMessages.Count == 0)
                throw new ArgumentException("Input messages cannot be null or empty", nameof(inputMessages));
            if (string.IsNullOrEmpty(streamedContent))
                throw new ArgumentException("Streamed content cannot be null or empty", nameof(streamedContent));

            try
            {
                _logger.LogInformation("Estimating usage for model {Model} with {MessageCount} input messages and {OutputLength} characters of output",
                    modelId, inputMessages.Count, streamedContent.Length);

                // Estimate prompt tokens from input messages, including tool definitions
                var promptTokens = await _tokenCounter.EstimateTokenCountAsync(modelId, inputMessages, tools);

                // Estimate completion tokens from streamed content
                var completionTokens = await _tokenCounter.EstimateTokenCountAsync(modelId, streamedContent);

                var usage = BufferedUsage(promptTokens, completionTokens);

                _logger.LogInformation(
                    "Estimated usage for model {Model}: Prompt={PromptTokens} (raw={RawPrompt}, {PromptFidelity}), " +
                    "Completion={CompletionTokens} (raw={RawCompletion}, {CompletionFidelity}), Total={TotalTokens}",
                    modelId, usage.PromptTokens, promptTokens.Tokens, promptTokens.Fidelity,
                    usage.CompletionTokens, completionTokens.Tokens, completionTokens.Fidelity,
                    usage.TotalTokens);

                return usage;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to estimate usage for model {Model}, falling back to character-based estimation", modelId);
                
                // Fallback to character-based estimation if tokenization fails
                // Using conservative 4 characters per token estimate
                var fallbackPromptTokens = EstimateTokensFromCharacters(MessageTokenHeuristic.CountCharacters(inputMessages, tools));
                var fallbackCompletionTokens = EstimateTokensFromCharacters(streamedContent.Length);

                var fallbackUsage = BufferedUsage(fallbackPromptTokens, fallbackCompletionTokens);

                _logger.LogWarning(
                    "Using character-based fallback estimation for model {Model}: " +
                    "Prompt={PromptTokens}, Completion={CompletionTokens}, Total={TotalTokens}",
                    modelId, fallbackUsage.PromptTokens, fallbackUsage.CompletionTokens, fallbackUsage.TotalTokens);

                return fallbackUsage;
            }
        }

        /// <inheritdoc/>
        public async Task<Usage> EstimateUsageFromTextAsync(
            string modelId,
            string inputText,
            string outputText,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(modelId))
                throw new ArgumentNullException(nameof(modelId));
            if (string.IsNullOrEmpty(inputText))
                throw new ArgumentException("Input text cannot be null or empty", nameof(inputText));
            if (string.IsNullOrEmpty(outputText))
                throw new ArgumentException("Output text cannot be null or empty", nameof(outputText));

            try
            {
                _logger.LogInformation("Estimating usage for model {Model} from text: input={InputLength} chars, output={OutputLength} chars",
                    modelId, inputText.Length, outputText.Length);

                // Estimate tokens for input and output
                var promptTokens = await _tokenCounter.EstimateTokenCountAsync(modelId, inputText);
                var completionTokens = await _tokenCounter.EstimateTokenCountAsync(modelId, outputText);

                var usage = BufferedUsage(promptTokens, completionTokens);

                _logger.LogInformation(
                    "Estimated text usage for model {Model}: Prompt={PromptTokens}, Completion={CompletionTokens}, Total={TotalTokens}",
                    modelId, usage.PromptTokens, usage.CompletionTokens, usage.TotalTokens);

                return usage;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to estimate text usage for model {Model}, using fallback", modelId);
                
                // Fallback to character-based estimation
                var fallbackPromptTokens = EstimateTokensFromCharacters(inputText.Length);
                var fallbackCompletionTokens = EstimateTokensFromCharacters(outputText.Length);

                return BufferedUsage(fallbackPromptTokens, fallbackCompletionTokens);
            }
        }

        /// <summary>
        /// Estimates token count from character count using conservative 4 characters per token ratio.
        /// This is a fallback when proper tokenization fails.
        /// </summary>
        private static TokenCount EstimateTokensFromCharacters(long characterCount)
        {
            var tokens = Math.Ceiling((double)characterCount / MessageTokenHeuristic.CharactersPerToken);
            return new TokenCount((int)Math.Clamp(tokens, 1, int.MaxValue), TokenCountFidelity.CharacterHeuristic);
        }

        private static Usage BufferedUsage(TokenCount prompt, TokenCount completion)
        {
            static int BufferedTokens(TokenCount count) =>
                (int)Math.Min(Math.Ceiling(count.Tokens * (1 + BufferFor(count.Fidelity))), int.MaxValue);

            var promptTokens = BufferedTokens(prompt);
            var completionTokens = BufferedTokens(completion);
            return new Usage
            {
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TotalTokens = (int)Math.Min((long)promptTokens + completionTokens, int.MaxValue)
            };
        }
    }
}
