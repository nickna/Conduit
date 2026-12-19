using Microsoft.Extensions.Caching.Memory;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;

namespace ConduitLLM.Gateway.EventHandlers
{
    /// <summary>
    /// Shared utility methods for image and video generation event handlers.
    /// Consolidates duplicated cache management, failure tracking, and error analysis logic.
    /// </summary>
    internal static class MediaGenerationHandlerHelper
    {
        #region Completed Handler Helpers

        // Async submission logs start at zero. Only the orchestrator settles the
        // balance. Replaying a completion should just set the log to the same cost.
        public static async Task RecordCompletedCostAsync(
            IRequestLogRepository repository, ILogger logger, string taskId, decimal cost,
            string model, DateTime billedAtUtc, CancellationToken cancellationToken,
            double? durationSeconds = null, string? resolution = null)
        {
            try
            {
                if (!await repository.UpdateCostByTaskIdAsync(taskId, cost, model, durationSeconds,
                        resolution, billedAtUtc, cancellationToken))
                {
                    logger.LogWarning("No request log found for completed media task {TaskId}", taskId);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // A reporting failure must not prevent delivery of generated media.
                logger.LogError(ex, "Failed to record cost {Cost} for completed media task {TaskId}", cost, taskId);
            }
        }

        /// <summary>
        /// Maintains a rolling list of recently completed media generation tasks in memory cache.
        /// Keeps the last 100 entries with a 24-hour TTL.
        /// </summary>
        public static void UpdateCompletedTasksCache(IMemoryCache cache, string cacheKey, object completionData)
        {
            var completedTasks = cache.Get<List<object>>(cacheKey) ?? new List<object>();

            completedTasks.Add(completionData);

            if (completedTasks.Count > 100)
            {
                completedTasks = completedTasks.Skip(completedTasks.Count - 100).ToList();
            }

            cache.Set(cacheKey, completedTasks, TimeSpan.FromHours(24));
        }

        #endregion

        #region Failed Handler Helpers

        /// <summary>
        /// Tracks per-provider failure count in a 1-hour sliding window.
        /// Returns the updated failure count.
        /// </summary>
        public static int TrackFailureMetrics(
            IMemoryCache cache, string cacheKeyPrefix, string provider, string mediaType, ILogger logger)
        {
            var failureCacheKey = $"{cacheKeyPrefix}{provider}";
            var failureCount = 0;

            if (cache.TryGetValue<int>(failureCacheKey, out var existingCount))
            {
                failureCount = existingCount;
            }

            failureCount++;
            cache.Set(failureCacheKey, failureCount, TimeSpan.FromHours(1));

            logger.LogWarning("Provider {Provider} {MediaType} failure count in last hour: {FailureCount}",
                provider, mediaType, failureCount);

            return failureCount;
        }

        /// <summary>
        /// Common error patterns shared across all media generation types.
        /// </summary>
        private static readonly Dictionary<string, string> CommonErrorPatterns = new()
        {
            ["rate limit"] = "Provider rate limit exceeded - consider implementing backoff",
            ["timeout"] = "Request timeout - provider may be experiencing high load",
            ["invalid api key"] = "Authentication failure - check provider credentials",
            ["insufficient credits"] = "Provider account has insufficient credits",
            ["content policy"] = "Content violates provider's usage policy",
            ["model not found"] = "Requested model is not available"
        };

        /// <summary>
        /// Analyzes the error message against known patterns and logs actionable diagnostics.
        /// Checks common patterns first, then any additional media-specific patterns.
        /// </summary>
        public static void AnalyzeErrorPattern(
            string error, string taskId, ILogger logger,
            Dictionary<string, string>? additionalPatterns = null)
        {
            var lowerError = error.ToLowerInvariant();

            // Check common patterns first, then additional ones
            var allPatterns = additionalPatterns != null
                ? CommonErrorPatterns.Concat(additionalPatterns)
                : CommonErrorPatterns;

            foreach (var (pattern, analysis) in allPatterns)
            {
                if (lowerError.Contains(pattern))
                {
                    logger.LogWarning("Error pattern detected for task {TaskId}: {Analysis}",
                        taskId, analysis);
                    return;
                }
            }
        }

        /// <summary>
        /// Classifies an asynchronous failure using the same taxonomy as provider-key
        /// tracking and returns its stable metrics label.
        /// </summary>
        public static ProviderErrorType ClassifyFailure(string error, string? errorCode)
            => ProviderErrorClassifier.ClassifyFailure(errorCode, error);

        #endregion
    }
}
