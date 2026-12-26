using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConduitLLM.Core.Models
{
    /// <summary>
    /// Represents a request to generate images based on a text prompt.
    /// </summary>
    /// <remarks>
    /// This class is designed to be compatible with OpenAI's image generation API
    /// but can be mapped to other providers' image generation capabilities as well.
    /// </remarks>
    public class ImageGenerationRequest
    {
        /// <summary>
        /// The text prompt that describes what image to generate.
        /// More detailed prompts with clear descriptions tend to generate better results.
        /// </summary>
        [JsonPropertyName("prompt")]
        public required string Prompt { get; set; }

        /// <summary>
        /// The model to use for image generation (e.g., "dall-e-2", "dall-e-3").
        /// Defaults to "dall-e-2" if not specified.
        /// </summary>
        [JsonPropertyName("model")]
        public string? Model { get; set; } = "dall-e-2";

        /// <summary>Controls whether the generated image has a transparent, opaque, or automatic background.</summary>
        [JsonPropertyName("background")]
        public string? Background { get; set; }

        /// <summary>Controls provider-side moderation strictness when the selected model supports it.</summary>
        [JsonPropertyName("moderation")]
        public string? Moderation { get; set; }

        /// <summary>Compression level for generated JPEG or WebP output.</summary>
        [JsonPropertyName("output_compression")]
        public int? OutputCompression { get; set; }

        /// <summary>The requested image encoding, such as png, jpeg, or webp.</summary>
        [JsonPropertyName("output_format")]
        public string? OutputFormat { get; set; }

        /// <summary>Number of partial images emitted for streaming generation.</summary>
        [JsonPropertyName("partial_images")]
        public int? PartialImages { get; set; }

        /// <summary>Whether to stream partial image generation events.</summary>
        [JsonPropertyName("stream")]
        public bool? Stream { get; set; }

        /// <summary>
        /// The number of images to generate. Defaults to 1.
        /// Note that some providers may have different limits on the maximum number of images.
        /// </summary>
        [JsonPropertyName("n")]
        public int N { get; set; } = 1;

        /// <summary>
        /// The quality of the image to generate. 
        /// Options typically include "standard" or "hd" depending on the model.
        /// Not all providers or models support this parameter.
        /// </summary>
        [JsonPropertyName("quality")]
        public string? Quality { get; set; }

        /// <summary>
        /// The format in which the generated images are returned.
        /// Common values include "url" or "b64_json" (base64 encoded JSON).
        /// </summary>
        [JsonPropertyName("response_format")]
        public string? ResponseFormat { get; set; }

        /// <summary>
        /// The size of the generated image. 
        /// Common values include "256x256", "512x512", "1024x1024", and "1792x1024".
        /// Available sizes may vary by model and provider.
        /// </summary>
        [JsonPropertyName("size")]
        public string? Size { get; set; }

        /// <summary>
        /// The style of the generated image.
        /// Options typically include "vivid" or "natural" depending on the model.
        /// Not all providers or models support this parameter.
        /// </summary>
        [JsonPropertyName("style")]
        public string? Style { get; set; }

        /// <summary>
        /// A unique identifier representing your end-user, which can help
        /// monitor and detect abuse. Not all providers use this field.
        /// </summary>
        [JsonPropertyName("user")]
        public string? User { get; set; }

        /// <summary>
        /// Base64-encoded image to use as input for image-to-image generation.
        /// When provided, the prompt will be used to modify or enhance this image.
        /// Supported by providers like OpenAI (for edits/variations) and Replicate models.
        /// </summary>
        [JsonPropertyName("image")]
        public string? Image { get; set; }

        /// <summary>
        /// Base64-encoded mask image for image editing (PNG with transparency).
        /// Only the transparent areas will be edited when both image and mask are provided.
        /// Primarily used with OpenAI's image editing functionality.
        /// </summary>
        [JsonPropertyName("mask")]
        public string? Mask { get; set; }

        /// <summary>
        /// The operation type for image generation.
        /// - "generate": Standard text-to-image generation (default)
        /// - "edit": Edit existing image using prompt and optional mask
        /// - "variation": Create variations of existing image
        /// </summary>
        [JsonPropertyName("operation")]
        public string Operation { get; set; } = "generate";

        /// <summary>
        /// Additional model-specific parameters that are passed through to the provider API.
        /// These parameters are not explicitly mapped but are forwarded as-is to support
        /// various open-source models with different parameter requirements.
        /// Examples include negative_prompt, seed, guidance_scale, num_inference_steps, etc.
        /// </summary>
        /// <remarks>
        /// This property captures any JSON properties not explicitly mapped to other properties.
        /// Common parameters for open-source models include:
        /// - negative_prompt: Text describing what to avoid in the generation
        /// - seed: Random seed for reproducible results
        /// - guidance_scale: How closely to follow the prompt (typically 1-20)
        /// - num_inference_steps: Number of denoising steps (typically 20-100)
        /// - sampler: Sampling method (e.g., "DPM++ 2M Karras", "Euler a")
        /// - scheduler: Scheduling algorithm (e.g., "DDIM", "PNDM")
        /// - width/height: Explicit dimensions instead of size string
        /// </remarks>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        /// <summary>The application will account for completed images before downloading them.</summary>
        [JsonIgnore]
        public bool DeferImageDelivery { get; set; }

        /// <summary>Checks streaming parameters before provider dispatch or queued submission.</summary>
        public (string Parameter, string Message)? GetStreamingError()
        {
            if (Stream != true)
                return PartialImages.HasValue ? ("partial_images", "partial_images requires stream=true.") : null;

            if (PartialImages is < 0 or > 3)
                return ("partial_images", "partial_images must be between 0 and 3.");
            if (N != 1)
                return ("n", "Streaming image generation supports one image per request. Set n=1.");
            if (ResponseFormat is not (null or "b64_json"))
                return ("response_format", "Streaming images are returned as base64. Omit response_format or use b64_json.");
            if (Operation != "generate")
                return ("operation", "Image streaming supports text-to-image generation only.");
            if (Image != null || Mask != null)
                return (Image != null ? "image" : "mask", "Streaming does not support image or mask inputs.");
            return null;
        }
    }
}
