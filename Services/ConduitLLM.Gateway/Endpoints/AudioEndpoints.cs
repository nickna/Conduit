using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Configuration;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Audio;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>
    /// Handles audio transcription (speech-to-text) and speech synthesis (text-to-speech)
    /// following OpenAI's API format.
    /// </summary>
    public class AudioEndpoints : GatewayEndpointHandlerBase
    {
        internal static void MapRoutes(IEndpointRouteBuilder app)
        {
            var audio = app.MapGroup("/v1/audio")
                .RequireAuthorization("VirtualKeyAuthentication")
                .AddEndpointFilter<RequireBalanceEndpointFilter>()
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Audio");

            audio.MapPost("/transcriptions",
                ([FromServices] AudioEndpoints endpoints,
                    [FromForm] IFormFile file,
                    [FromForm] string model,
                    [FromForm] string? language,
                    [FromForm] string? prompt,
                    [FromForm(Name = "response_format")] string? responseFormat,
                    [FromForm] double? temperature,
                    [FromForm(Name = "chunking_strategy")] string? chunkingStrategy,
                    [FromForm] bool? stream,
                    CancellationToken cancellationToken) =>
                    endpoints.CreateTranscription(
                        file, model, language, prompt, responseFormat, temperature,
                        chunkingStrategy, stream, cancellationToken))
                .WithName("Audio_CreateTranscription")
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.Audio, "transcription"))
                .WithSummary("Transcribes uploaded audio to text (OpenAI /audio/transcriptions compatible).")
                .WithDescription("Upload a multipart request of up to 25 MiB with file and model fields. Set stream=true to receive transcript events as text/event-stream on a streaming model. The whisper-1 model ignores stream. A non-streaming request returns application/json by default or text/plain for response_format=text. Response formats and diarization support depend on the provider and model.")
                .DisableAntiforgery()
                .WithMetadata(new RequestSizeLimitMetadata(26_214_400))
                .Produces<AudioTranscriptionResponse>()
                .Produces<OpenAIErrorResponse>(402);

            audio.MapPost("/speech",
                ([FromServices] AudioEndpoints endpoints, TextToSpeechRequest request, CancellationToken cancellationToken) =>
                    endpoints.CreateSpeech(request, cancellationToken))
                .WithName("Audio_CreateSpeech")
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.Audio, "tts"))
                .WithSummary("Synthesizes speech from text (OpenAI /audio/speech compatible). Returns raw audio bytes.")
                .WithDescription("Returns generated audio bytes. The response_format selects the encoding; supported formats depend on the configured provider.")
                .Produces<byte[]>(200, "application/octet-stream")
                .Produces<OpenAIErrorResponse>(402);
        }

        private readonly ILLMClientFactory _clientFactory;
        private readonly IModelProviderMappingService _modelMappingService;
        private readonly ILogger<AudioEndpoints> _logger;
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly IProviderErrorTranslator _providerErrorTranslator;

        public AudioEndpoints(
            ILLMClientFactory clientFactory,
            IModelProviderMappingService modelMappingService,
            ILogger<AudioEndpoints> logger,
            IEventPublisher eventPublisher,
            IHttpContextAccessor httpContextAccessor,
            JsonSerializerOptions? jsonOptions = null,
            IProviderErrorTranslator? providerErrorTranslator = null)
            : base(eventPublisher, httpContextAccessor, logger)
        {
            _clientFactory = clientFactory;
            _modelMappingService = modelMappingService;
            _logger = logger;
            _jsonOptions = jsonOptions ?? GatewayJsonOptions.Create();
            _providerErrorTranslator = providerErrorTranslator ?? new ProviderErrorTranslator(new CustomerErrorOptions());
        }

        /// <summary>
        /// Transcribes uploaded audio to text (OpenAI <c>/audio/transcriptions</c> compatible).
        /// </summary>
        public async Task<IResult> CreateTranscription(
            IFormFile file,
            string model,
            string? language = null,
            string? prompt = null,
            string? responseFormat = null,
            double? temperature = null,
            string? chunkingStrategy = null,
            bool? stream = null,
            CancellationToken cancellationToken = default)
        {
            if (file == null || file.Length == 0)
                return OpenAIError(400, "An audio file is required.", "invalid_request");
            if (string.IsNullOrEmpty(model))
                return OpenAIError(400, "A model is required.", "invalid_request");

            var mapping = await _modelMappingService.GetMappingByModelAliasAsync(model);
            var supported = mapping?.ModelProviderTypeAssociation?.Model?.SupportsSpeechToText ?? false;
            if (mapping == null || !supported)
                return OpenAIError(400, $"Model {model} does not support speech-to-text transcription.", "unsupported_model");

            StampBillingItems(mapping);

            var client = await _clientFactory.GetClientAsync(model, cancellationToken);
            var stt = client.FindInChain<IAudioTranscriptionClient>();
            if (stt == null)
                return OpenAIError(400, $"Model {model} does not support speech-to-text transcription.", "unsupported_model");

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, cancellationToken);

            // OpenAI's whisper-1 ignores stream=true, including when selected through an alias.
            bool ignoresStreaming = mapping.ProviderModelId is "whisper-1" or "openai/whisper-1";
            var request = new AudioTranscriptionRequest
            {
                Model = mapping.ProviderModelId,
                AudioData = ms.ToArray(),
                FileName = file.FileName,
                ContentType = file.ContentType,
                Language = language,
                Prompt = prompt,
                Temperature = temperature,
                ResponseFormat = responseFormat,
                ChunkingStrategy = ParseChunkingStrategy(chunkingStrategy),
                Include = ReadFormValues(HttpContext.Request.Form, "include"),
                KnownSpeakerNames = ReadFormValues(HttpContext.Request.Form, "known_speaker_names"),
                Stream = stream == true && ignoresStreaming ? false : stream,
                TimestampGranularities = ReadFormValues(
                    HttpContext.Request.Form, "timestamp_granularities")
            };
            var knownSpeakerReferences =
                HttpContext.Request.Form.Files.GetFiles("known_speaker_references");
            if (knownSpeakerReferences.Count > 0)
            {
                request.KnownSpeakerReferences = [];
                foreach (var reference in knownSpeakerReferences)
                {
                    using var referenceStream = new MemoryStream();
                    await reference.CopyToAsync(referenceStream, cancellationToken);
                    request.KnownSpeakerReferences.Add(new AudioTranscriptionReference
                    {
                        AudioData = referenceStream.ToArray(),
                        FileName = reference.FileName,
                        ContentType = reference.ContentType
                    });
                }
            }

            if (request.Stream == true)
            {
                var streamingClient = client.FindInChain<IStreamingAudioTranscriptionClient>();
                if (streamingClient is null)
                    return OpenAIError(400, $"Model {model} does not support streaming transcription.", "unsupported_model", param: "stream");

                await StreamTranscriptionAsync(streamingClient, request, model, cancellationToken);
                return Results.Empty;
            }

            var result = await stt.TranscribeAudioAsync(request, cancellationToken: cancellationToken);
            result.Model = model; // echo the caller's alias, not the provider model id

            // Hand the billable audio duration to the middleware, which never parses the response body.
            HttpContext.SetUsageContext(new AudioUsageContext
            {
                Model = model,
                AudioDurationSeconds = result.DurationSeconds
            });
            var transcriptionUsage = new ConduitLLM.Core.Models.Usage
            {
                AudioDurationSeconds = result.DurationSeconds
            };
            var transcriptionAccounting = HttpContext.GetOrCreateRequestAccountingContext();
            transcriptionAccounting.SetOperation(RequestOperation.Audio, CurrentVirtualKeyId, model);
            transcriptionAccounting.RecordProviderUsage(
                transcriptionUsage,
                model,
                UsageEvidenceSource.Provider);

            if (string.Equals(responseFormat, "text", StringComparison.OrdinalIgnoreCase))
                return Content(result.Text, "text/plain");
            return Ok(result);
        }

        private async Task StreamTranscriptionAsync(
            IStreamingAudioTranscriptionClient client,
            AudioTranscriptionRequest request,
            string model,
            CancellationToken cancellationToken)
        {
            var accounting = HttpContext.GetOrCreateRequestAccountingContext();
            accounting.SetOperation(RequestOperation.Audio, CurrentVirtualKeyId, model);
            HttpContext.SetUsageContext(new AudioUsageContext { Model = model });
            HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            var writer = Response.CreateEnhancedSSEWriter(_jsonOptions, enhancedEvents: false);
            var outcome = StreamTransportOutcome.ProviderFailed;
            var reportedUsage = new ConduitLLM.Core.Models.Usage();
            long received = 0;
            DateTimeOffset? firstEventAt = null;
            try
            {
                await foreach (var item in client.StreamTranscriptionAsync(request, cancellationToken: cancellationToken))
                {
                    received++;
                    firstEventAt ??= DateTimeOffset.UtcNow;
                    if (item.Usage is { } usage)
                    {
                        // Record partial provider reports before flushing in case the caller disconnects.
                        reportedUsage = reportedUsage.WithStreamingUpdate(usage);
                        accounting.RecordProviderUsage(reportedUsage, model, UsageEvidenceSource.Provider);
                        HttpContext.SetUsageContext(new AudioUsageContext
                        {
                            Model = model,
                            AudioDurationSeconds = reportedUsage.AudioDurationSeconds
                        });
                    }
                    if (item.ErrorData is { } errorData)
                    {
                        var error = _providerErrorTranslator.Translate(null, errorData, HttpContext.Items["ProviderType"]?.ToString());
                        await writer.WriteErrorEventAsync(error.Message, error.Detail, cancellationToken);
                        return;
                    }
                    await writer.WriteFrameAsync(item.Frame, cancellationToken);
                }
                outcome = StreamTransportOutcome.Completed;
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is OperationCanceledException or IOException)
            {
                outcome = StreamTransportOutcome.ClientDisconnected;
            }
            catch (Exception ex) when (Response.HasStarted)
            {
                _logger.LogWarning(ex, "Provider transcription stream ended before completion");
                var error = _providerErrorTranslator.Translate(ex, HttpContext.Items["ProviderType"]?.ToString());
                await writer.WriteErrorEventAsync(error.Message, error.Detail, cancellationToken);
            }
            finally
            {
                accounting.RecordTransport(new StreamTransportEvidence(outcome, received,
                    writer.EventsWritten, writer.BytesWritten, firstEventAt, writer.FirstClientFlushAt, false));
            }
        }

        private static System.Text.Json.JsonElement? ParseChunkingStrategy(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(value);
                return document.RootElement.Clone();
            }
            catch (System.Text.Json.JsonException)
            {
                return System.Text.Json.JsonSerializer.SerializeToElement(
                    value,
                    ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.String);
            }
        }

        private static List<string>? ReadFormValues(IFormCollection form, string name)
        {
            var values = form[name].Concat(form[$"{name}[]"])
                .Where(value => value is not null)
                .Select(value => value!)
                .ToList();
            if (values.Count == 1 &&
                values[0] is { } value &&
                value.TrimStart().StartsWith("[", StringComparison.Ordinal))
            {
                try
                {
                    return System.Text.Json.JsonSerializer.Deserialize(
                        value,
                        ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.ListString);
                }
                catch (System.Text.Json.JsonException)
                {
                    // Preserve malformed JSON-looking values for provider validation.
                }
            }

            return values.Count == 0 ? null : values!;
        }

        /// <summary>
        /// Synthesizes speech from text (OpenAI <c>/audio/speech</c> compatible). Returns raw audio bytes.
        /// </summary>
        public async Task<IResult> CreateSpeech(
            TextToSpeechRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrEmpty(request.Model))
                return OpenAIError(400, "A model is required.", "invalid_request");
            if (string.IsNullOrEmpty(request.Input))
                return OpenAIError(400, "Input text is required.", "invalid_request");
            if (request.Voice is null || string.IsNullOrEmpty(request.Voice.Id))
                return OpenAIError(400, "A voice is required.", "invalid_request");

            var alias = request.Model;
            var mapping = await _modelMappingService.GetMappingByModelAliasAsync(alias);
            var supported = mapping?.ModelProviderTypeAssociation?.Model?.SupportsTextToSpeech ?? false;
            if (mapping == null || !supported)
                return OpenAIError(400, $"Model {alias} does not support text-to-speech.", "unsupported_model");

            StampBillingItems(mapping);

            var client = await _clientFactory.GetClientAsync(alias, cancellationToken);
            var tts = client.FindInChain<ITextToSpeechClient>();
            if (tts == null)
                return OpenAIError(400, $"Model {alias} does not support text-to-speech.", "unsupported_model");

            var characterCount = request.Input.Length;
            request.Model = mapping.ProviderModelId; // swap alias -> provider model id before dispatch

            var result = await tts.CreateSpeechAsync(request, cancellationToken: cancellationToken);

            // Hand the billable character count to the middleware, which never parses the binary body.
            HttpContext.SetUsageContext(new AudioUsageContext
            {
                Model = alias,
                TtsCharacters = characterCount
            });
            var speechUsage = new ConduitLLM.Core.Models.Usage
            {
                TtsCharacters = characterCount
            };
            var speechAccounting = HttpContext.GetOrCreateRequestAccountingContext();
            speechAccounting.SetOperation(RequestOperation.Audio, CurrentVirtualKeyId, alias);
            speechAccounting.RecordProviderUsage(
                speechUsage,
                alias,
                UsageEvidenceSource.Estimated);

            return File(result.AudioData, result.ContentType);
        }

        private void StampBillingItems(ConduitLLM.Configuration.Entities.ModelProviderMapping mapping)
        {
            HttpContext.Items["ProviderId"] = mapping.ProviderId;
            HttpContext.Items["ProviderType"] = mapping.Provider?.ProviderType;
            if (mapping.ModelProviderTypeAssociation?.ModelCostId != null)
                HttpContext.Items[HttpContextKeys.ModelCostId] = mapping.ModelProviderTypeAssociation.ModelCostId;
        }
    }
}
