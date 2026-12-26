using ConduitLLM.Core.Models;
using ConduitLLM.Core.Exceptions;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers.MiniMax
{
    /// <summary>
    /// MiniMaxClient partial class containing image generation functionality.
    /// </summary>
    public partial class MiniMaxClient
    {
        /// <inheritdoc />
        public override async Task<ImageGenerationResponse> CreateImageAsync(
            ImageGenerationRequest request,
            string? apiKey = null,
            CancellationToken cancellationToken = default)
        {
            ValidateRequest(request, "CreateImage");

            return await ExecuteApiRequestAsync(async () =>
            {
                using var httpClient = CreateHttpClient(apiKey);
                
                var miniMaxRequest = new MiniMaxImageGenerationRequest
                {
                    Model = request.Model ?? "image-01",
                    Prompt = request.Prompt,
                    AspectRatio = MapSizeToAspectRatio(request.Size),
                    ResponseFormat = "url", // Always request URLs, we'll convert if needed
                    N = request.N,
                    PromptOptimizer = true
                };

                // Add subject reference if provided (for future use)
                if (!string.IsNullOrEmpty(request.User))
                {
                    // MiniMax uses this for tracking, not subject reference
                }

                var endpoint = $"{_baseUrl}/v1/image_generation";
                
                var response = await SendMiniMaxJsonAsync<
                    MiniMaxImageGenerationRequest,
                    MiniMaxImageGenerationResponse>(
                    httpClient,
                    endpoint,
                    miniMaxRequest,
                    MediaJsonOptions,
                    cancellationToken);
                
                // Check for MiniMax error response
                if (response.BaseResp is { } baseResp && baseResp.StatusCode != 0)
                {
                    Logger.LogError("MiniMax image generation error: {StatusCode} - {StatusMsg}", 
                        baseResp.StatusCode, baseResp.StatusMsg);
                    throw new LLMCommunicationException($"MiniMax error: {baseResp.StatusMsg}");
                }

                // A provider request ID can help reconcile an accepted job. Never persist a signed URL as the ID.
                if (response.Id is { Length: > 0 and <= 200 } id &&
                    id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                {
                    await RecordMediaOperationAsync(id, cancellationToken);
                }

                // Map MiniMax response to Core response
                var imageData = new List<ImageData>();
                
                // Handle URL response format
                if (response.Data?.ImageUrls != null)
                {
                    foreach (var imageUrl in response.Data.ImageUrls)
                    {
                        string url;
                        try
                        {
                            url = ValidateMediaUrl(imageUrl);
                        }
                        catch (LLMCommunicationException) when (request.DeferImageDelivery)
                        {
                            // Preserve the generated count for settlement without retaining the rejected URL.
                            imageData.Add(new ImageData());
                            continue;
                        }

                        var bytes = !request.DeferImageDelivery && request.ResponseFormat == "b64_json"
                            ? await DownloadMediaAsync(url, "ImageDownload", cancellationToken)
                            : null;
                        imageData.Add(new ImageData
                        {
                            Url = bytes is null ? url : null,
                            B64Json = bytes is null ? null : Convert.ToBase64String(bytes)
                        });
                    }
                }
                
                // Handle base64 response format
                if (response.Data?.Images != null)
                {
                    foreach (var image in response.Data.Images)
                    {
                        imageData.Add(new ImageData
                        {
                            Url = null,
                            B64Json = image?.B64
                        });
                    }
                }
                
                // Handle MiniMax base64 format (image_base64 field)
                if (response.Data?.ImageBase64 != null)
                {
                    foreach (var base64Image in response.Data.ImageBase64)
                    {
                        imageData.Add(new ImageData
                        {
                            Url = null,
                            B64Json = base64Image
                        });
                    }
                }

                return new ImageGenerationResponse
                {
                    Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Data = imageData
                };
            }, "CreateImage", cancellationToken);
        }
    }
}
