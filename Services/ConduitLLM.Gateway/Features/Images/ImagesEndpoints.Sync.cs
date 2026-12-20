using System.Diagnostics;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Configuration.Entities;
using GatewayOpsMetrics = ConduitLLM.Gateway.Services.GatewayOperationsMetricsService;

namespace ConduitLLM.Gateway.Endpoints
{
    public partial class ImagesEndpoints
    {
        /// <summary>
        /// Creates one or more images given a prompt.
        /// </summary>
        /// <param name="request">The image generation request.</param>
        /// <param name="cancellationToken">Cancellation token from the HTTP request.</param>
        /// <returns>Generated images.</returns>
        public async Task<IResult> CreateImage(
            ImageGenerationRequest request,
            CancellationToken cancellationToken = default)
        {
            var sw = Stopwatch.StartNew();
            ModelProviderMapping? mapping = null;
            try
            {
                if (string.IsNullOrWhiteSpace(request.Prompt))
                    return MissingPrompt();
                if (ValidateStreamOptions(request) is { } invalid)
                    return invalid;

                // Capture the alias before the provider replaces it with its model identifier.
                var alias = request.Model ??= "dall-e-2";
                (mapping, var supportsStreaming) = await ResolveImageMappingAsync(alias);
                if (mapping is null)
                    return UnsupportedImageModel(alias);

                if (request.Stream == true)
                    return await StreamImageAsync(request, alias, mapping, supportsStreaming, sw, cancellationToken);

                var accounting = StartAccounting(request, CurrentVirtualKeyId, alias);
                var response = await _generation.GenerateAsync(request, alias, mapping, CurrentVirtualKeyId,
                    HttpContext.TraceIdentifier, accounting, cancellationToken);
                GatewayOpsMetrics.RecordMediaOperation("generate", "image", "success", sw.Elapsed.TotalSeconds, request.Model);
                return Ok(response);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Image generation failed for model {Model}: {ErrorType}",
                    LoggingSanitizer.S(request.Model), ex.GetType().Name);
                GatewayOpsMetrics.RecordMediaOperation("generate", "image", "error", sw.Elapsed.TotalSeconds, request.Model);

                // Track error in the provider error system for dashboard visibility and auto-disable
                var keyCredentialId = mapping?.Provider?.ProviderKeyCredentials?.FirstOrDefault(k => k.IsPrimary)?.Id
                    ?? mapping?.Provider?.ProviderKeyCredentials?.FirstOrDefault()?.Id;
                await TrackProviderErrorAsync(ex, request.Model, mapping?.ProviderId, keyCredentialId);

                // Rethrow — OpenAIErrorMiddleware maps exceptions to proper HTTP responses
                // via ExceptionToResponseMapper (e.g., 429 for RateLimitExceeded, 408 for Timeout, etc.)
                throw;
            }
        }

        /// <summary>
        /// Classifies an exception and tracks it in the provider error system.
        /// </summary>
        private async Task TrackProviderErrorAsync(Exception ex, string? modelName, int? providerId, int? keyCredentialId)
        {
            try
            {
                if (providerId == null || keyCredentialId == null)
                {
                    _logger.LogWarning("Cannot track provider error — missing provider context (ProviderId={ProviderId}, KeyCredentialId={KeyCredentialId})",
                        providerId, keyCredentialId);
                    return;
                }

                var errorType = ProviderErrorClassifier.ClassifyException(ex);
                if (!ProviderErrorClassifier.ShouldTrack(errorType))
                {
                    return;
                }

                var communicationException = LLMCommunicationException.FindWithStatus(ex);
                int? httpStatusCode = communicationException?.StatusCode is { } statusCode
                    ? (int)statusCode
                    : null;

                var errorInfo = new ProviderErrorInfo
                {
                    KeyCredentialId = keyCredentialId.Value,
                    ProviderId = providerId.Value,
                    ErrorType = errorType,
                    ErrorMessage = ex.Message,
                    HttpStatusCode = httpStatusCode,
                    ModelName = modelName,
                    OccurredAt = DateTime.UtcNow,
                    RequestId = HttpContext.TraceIdentifier
                };

                await _errorTrackingService.TrackErrorAsync(errorInfo);

                _logger.LogInformation("Tracked provider error: Type={ErrorType}, Provider={ProviderId}, Key={KeyCredentialId}, Model={Model}",
                    errorType, providerId, keyCredentialId, LoggingSanitizer.S(modelName));
            }
            catch (Exception trackEx)
            {
                // Never let error tracking prevent the original error from propagating
                _logger.LogWarning(trackEx, "Failed to track provider error for model {Model}", LoggingSanitizer.S(modelName));
            }
        }

    }
}
