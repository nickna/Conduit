using Microsoft.Extensions.Logging;
using CoreModels = ConduitLLM.Core.Models;
using ConduitLLM.Providers.OpenAI;

namespace ConduitLLM.Providers.OpenAICompatible
{
    /// <summary>
    /// OpenAICompatibleClient partial class containing image generation functionality.
    /// </summary>
    public abstract partial class OpenAICompatibleClient
    {
        /// <summary>
        /// Creates images using the OpenAI-compatible API.
        /// </summary>
        /// <param name="request">The image generation request.</param>
        /// <param name="apiKey">Optional API key to override the one in credentials.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An image generation response.</returns>
        /// <remarks>
        /// This implementation sends an image generation request to the provider's API and maps the
        /// response to the generic format. If a provider doesn't support image generation, this method
        /// should be overridden to throw a <see cref="NotSupportedException"/>.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when the request is null.</exception>
        /// <exception cref="ValidationException">Thrown when the request fails validation.</exception>
        /// <exception cref="LLMCommunicationException">Thrown when there is a communication error with the provider.</exception>
        /// <exception cref="NotSupportedException">Thrown when the provider doesn't support image generation.</exception>
        public override async Task<CoreModels.ImageGenerationResponse> CreateImageAsync(
            CoreModels.ImageGenerationRequest request,
            string? apiKey = null,
            CancellationToken cancellationToken = default)
        {
            ValidateRequest(request, "CreateImage");
            if (request.Stream == true || request.PartialImages.HasValue)
                throw new NotSupportedException("Streaming image options require StreamImageGenerationAsync.");

            return await ExecuteApiRequestAsync(async () =>
            {
                using var client = CreateHttpClient(apiKey);

                var openAiRequest = MapImageRequest(request);

                var endpoint = GetImageGenerationEndpoint();

                Logger.LogInformation("Creating images using {Provider} at {Endpoint} with model {Model}, prompt: {Prompt}, size: {Size}, format: {Format}", 
                    ProviderName, endpoint, openAiRequest["model"], 
                    request.Prompt?.Substring(0, Math.Min(50, request.Prompt?.Length ?? 0)), 
                    openAiRequest.GetValueOrDefault("size"), openAiRequest.GetValueOrDefault("response_format"));
                    
                var response = await PostJsonAsync<Dictionary<string, object?>, ImageGenerationResponse>(
                    client,
                    endpoint,
                    openAiRequest,
                    apiKey,
                    cancellationToken);

                return new CoreModels.ImageGenerationResponse
                {
                    Created = response.Created,
                    Background = request.Background,
                    OutputFormat = request.OutputFormat,
                    Quality = request.Quality,
                    Size = request.Size,
                    Data = response.Data?.Select(d => new CoreModels.ImageData
                    {
                        Url = d.Url,
                        B64Json = d.B64Json,
                        RevisedPrompt = d.RevisedPrompt
                    }).ToList() ?? new List<CoreModels.ImageData>()
                };
            }, "CreateImage", cancellationToken);
        }

        private Dictionary<string, object?> MapImageRequest(CoreModels.ImageGenerationRequest request)
        {
            // Create the request as a dictionary to support extension data
            var openAiRequest = new Dictionary<string, object?>
            {
                ["prompt"] = request.Prompt,
                ["model"] = request.Model ?? ProviderModelId,
                ["n"] = request.N
            };

            // Add optional standard parameters
            if (!string.IsNullOrEmpty(request.Size))
                openAiRequest["size"] = request.Size;
            // Streaming GPT Image models always emit base64 and do not accept response_format.
            if (request.Stream != true && !string.IsNullOrEmpty(request.ResponseFormat))
                openAiRequest["response_format"] = request.ResponseFormat;
            if (!string.IsNullOrEmpty(request.User))
                openAiRequest["user"] = request.User;
            if (!string.IsNullOrEmpty(request.Background))
                openAiRequest["background"] = request.Background;
            if (!string.IsNullOrEmpty(request.Moderation))
                openAiRequest["moderation"] = request.Moderation;
            if (request.OutputCompression.HasValue)
                openAiRequest["output_compression"] = request.OutputCompression.Value;
            if (!string.IsNullOrEmpty(request.OutputFormat))
                openAiRequest["output_format"] = request.OutputFormat;
            if (request.PartialImages.HasValue)
                openAiRequest["partial_images"] = request.PartialImages.Value;
            if (request.Stream.HasValue)
                openAiRequest["stream"] = request.Stream.Value;

            if (request.Stream == true || (request.Model ?? ProviderModelId).Contains("dall-e-3", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(request.Quality))
                    openAiRequest["quality"] = request.Quality;
                if (!string.IsNullOrEmpty(request.Style))
                    openAiRequest["style"] = request.Style;
            }

            // Handle edit/variation operations
            if (!string.IsNullOrEmpty(request.Image))
                openAiRequest["image"] = request.Image;
            if (!string.IsNullOrEmpty(request.Mask))
                openAiRequest["mask"] = request.Mask;

            // Pass through any extension data (model-specific parameters)
            if (request.ExtensionData != null)
            {
                foreach (var kvp in request.ExtensionData)
                {
                    // Don't override standard parameters
                    if (kvp.Key is not ("stream" or "partial_images" or "response_format") && !openAiRequest.ContainsKey(kvp.Key))
                    {
                        openAiRequest[kvp.Key] = kvp.Value;
                    }
                }
            }

            return openAiRequest;
        }
    }
}
