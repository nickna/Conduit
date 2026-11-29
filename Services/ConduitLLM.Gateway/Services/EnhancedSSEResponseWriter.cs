using System.Text;
using System.Text.Json;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace ConduitLLM.Gateway.Services
{
    public sealed record SseErrorEvent(
        string Error,
        ConduitLLM.Core.Interfaces.ProviderErrorDetail? ProviderError = null);

    public sealed record SseReasoningEvent(string Content);

    /// <summary>
    /// Enhanced Server-Sent Events writer that supports multiple event types for streaming responses.
    /// </summary>
    public class EnhancedSSEResponseWriter
    {
        private readonly HttpResponse _response;
        private readonly JsonSerializerOptions _jsonOptions;
        public bool EnhancedEventsEnabled { get; }
        private bool _headersWritten;
        private int _doneWritten;
        private long _eventsWritten;
        private long _bytesWritten;
        private DateTimeOffset? _firstClientFlushAt;

        public bool HasStarted => _headersWritten || _response.HasStarted;

        public long EventsWritten => Interlocked.Read(ref _eventsWritten);

        public long BytesWritten => Interlocked.Read(ref _bytesWritten);

        public DateTimeOffset? FirstClientFlushAt => _firstClientFlushAt;

        public EnhancedSSEResponseWriter(HttpResponse response, JsonSerializerOptions jsonOptions, bool enhancedEvents = true)
        {
            _response = response ?? throw new ArgumentNullException(nameof(response));
            _jsonOptions = jsonOptions ?? throw new ArgumentNullException(nameof(jsonOptions));
            EnhancedEventsEnabled = enhancedEvents;
        }

        /// <summary>
        /// Writes SSE headers if not already written.
        /// </summary>
        private async Task EnsureHeadersWrittenAsync(CancellationToken cancellationToken)
        {
            if (!_headersWritten)
            {
                _response.ContentType = "text/event-stream";
                _response.Headers["Cache-Control"] = "no-cache, no-transform";
                _response.Headers.Append("X-Accel-Buffering", "no"); // Disable Nginx buffering

                _headersWritten = true;
                await _response.Body.FlushAsync(cancellationToken);
            }
        }

        /// <summary>
        /// Writes a content event containing a chat completion chunk.
        /// For OpenAI compatibility, this writes just "data:" without event type.
        /// </summary>
        public async Task WriteContentEventAsync<T>(T data, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            
            await EnsureHeadersWrittenAsync(cancellationToken);
            
            // OpenAI format uses just "data:" without event type
            var json = JsonSerializer.Serialize(data, GatewayJsonTypeInfo.Require<T>(_jsonOptions));
            var bytes = EncodeContentFrame(json);
            var body = _response.Body;
            // A middleware-supplied stream may perform work which its pipe does not expose.
            var kestrel = typeof(KestrelServer).Assembly;
            if (body.GetType().Assembly == kestrel &&
                _response.HttpContext?.Features?.Get<IHttpResponseBodyFeature>() is { } feature &&
                feature.GetType().Assembly == kestrel && ReferenceEquals(feature.Stream, body))
            {
                // A native pipe write already flushes the frame. Preserve the stream's final
                // flush on a cancellation or completed reader before recording the event.
                var flush = await feature.Writer.WriteAsync(bytes, cancellationToken);
                if (flush.IsCanceled || flush.IsCompleted || cancellationToken.IsCancellationRequested ||
                    !ReferenceEquals(body, _response.Body))
                    await _response.Body.FlushAsync(cancellationToken);
            }
            else
            {
                await body.WriteAsync(bytes, cancellationToken);
                await _response.Body.FlushAsync(cancellationToken);
            }
            RecordSuccessfulEvent(bytes.Length);
        }

        private static byte[] EncodeContentFrame(string json)
        {
            ReadOnlySpan<byte> prefix = "data: "u8;
            ReadOnlySpan<byte> ending = "\n\n"u8;
            var jsonLength = Encoding.UTF8.GetByteCount(json);
            var frame = new byte[checked(prefix.Length + jsonLength + ending.Length)];
            prefix.CopyTo(frame);
            Encoding.UTF8.GetBytes(json, frame.AsSpan(prefix.Length, jsonLength));
            ending.CopyTo(frame.AsSpan(prefix.Length + jsonLength));
            return frame;
        }

        /// <summary>
        /// Writes a metrics event containing streaming metrics.
        /// </summary>
        public async Task WriteMetricsEventAsync<T>(T metrics, CancellationToken cancellationToken = default)
        {
            await WriteEventAsync("metrics", metrics, cancellationToken);
        }

        /// <summary>
        /// Writes a final metrics event containing complete performance metrics.
        /// </summary>
        public async Task WriteFinalMetricsEventAsync<T>(T metrics, CancellationToken cancellationToken = default)
        {
            await WriteEventAsync("metrics-final", metrics, cancellationToken);
        }

        /// <summary>
        /// Writes an error event.
        /// </summary>
        public async Task WriteErrorEventAsync(string error, CancellationToken cancellationToken = default)
        {
            if (!EnhancedEventsEnabled)
            {
                await WriteOpenAIErrorEventAsync(error, null, cancellationToken);
                return;
            }
            await WriteEventAsync("error", new SseErrorEvent(error), cancellationToken);
        }

        /// <summary>
        /// Writes an error event with optional structured provider detail (Internal
        /// customer mode). The <c>error</c> key keeps its string shape so existing
        /// consumers are unaffected; <c>provider_error</c> appears only when detail
        /// is present.
        /// </summary>
        public async Task WriteErrorEventAsync(
            string error,
            ConduitLLM.Core.Interfaces.ProviderErrorDetail? providerError,
            CancellationToken cancellationToken = default)
        {
            if (!EnhancedEventsEnabled)
            {
                await WriteOpenAIErrorEventAsync(error, providerError, cancellationToken);
                return;
            }
            if (providerError is null)
            {
                await WriteErrorEventAsync(error, cancellationToken);
                return;
            }

            await WriteEventAsync(
                "error",
                new SseErrorEvent(error, providerError),
                cancellationToken);
        }

        private Task WriteOpenAIErrorEventAsync(
            string message,
            ConduitLLM.Core.Interfaces.ProviderErrorDetail? providerError,
            CancellationToken cancellationToken)
        {
            var error = new OpenAIError
            {
                Message = message,
                Type = "server_error",
                Code = "provider_response_error"
            };
            if (providerError is not null)
            {
                error.Metadata = JsonSerializer.SerializeToElement(
                    new Dictionary<string, ConduitLLM.Core.Interfaces.ProviderErrorDetail>
                    {
                        ["provider_error"] = providerError
                    },
                    GatewayJsonTypeInfo.Require<Dictionary<string, ConduitLLM.Core.Interfaces.ProviderErrorDetail>>(_jsonOptions));
            }
            return WriteContentEventAsync(new OpenAIErrorResponse { Error = error }, cancellationToken);
        }

        /// <summary>
        /// Writes a reasoning event containing model thinking/reasoning content.
        /// Sent as "event: reasoning" for separate display from main content.
        /// </summary>
        public async Task WriteReasoningEventAsync(string reasoning, CancellationToken cancellationToken = default)
        {
            await WriteEventAsync("reasoning", new SseReasoningEvent(reasoning), cancellationToken);
        }

        /// <summary>
        /// Writes a tool execution status event to provide real-time feedback during function calling.
        /// Sent as "event: tool-executing" with status and progress information.
        /// </summary>
        public async Task WriteToolExecutingEventAsync<T>(T statusData, CancellationToken cancellationToken = default)
        {
            await WriteEventAsync("tool-executing", statusData, cancellationToken);
        }

        /// <summary>
        /// Writes a tool result event for individual tool execution outcomes (optional, for detailed logging).
        /// Sent as "event: tool-result" with tool call ID and result data.
        /// </summary>
        public async Task WriteToolResultEventAsync<T>(T resultData, CancellationToken cancellationToken = default)
        {
            await WriteEventAsync("tool-result", resultData, cancellationToken);
        }

        /// <summary>
        /// Writes a generic SSE event with specified event type and data.
        /// </summary>
        public async Task WriteEventAsync<T>(string eventType, T data, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!EnhancedEventsEnabled)
            {
                return;
            }
            
            await EnsureHeadersWrittenAsync(cancellationToken);
            
            var json = JsonSerializer.Serialize(data, GatewayJsonTypeInfo.Require<T>(_jsonOptions));
            var eventData = new StringBuilder();

            // Add event type if specified
            if (!string.IsNullOrEmpty(eventType))
            {
                eventData.AppendLine($"event: {eventType}");
            }

            // Add data field
            eventData.AppendLine($"data: {json}");

            // Add empty line to signal end of event
            eventData.AppendLine();

            var bytes = Encoding.UTF8.GetBytes(eventData.ToString());
            await _response.Body.WriteAsync(bytes, cancellationToken);
            await _response.Body.FlushAsync(cancellationToken);
            RecordSuccessfulEvent(bytes.Length);
        }

        /// <summary>
        /// Writes the done event to signal stream completion.
        /// </summary>
        public async Task WriteDoneEventAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Interlocked.Exchange(ref _doneWritten, 1) != 0)
            {
                return;
            }

            await EnsureHeadersWrittenAsync(cancellationToken);
            
            // OpenAI format requires just "data: [DONE]" without event type
            var doneData = Encoding.UTF8.GetBytes("data: [DONE]\n\n");
            await _response.Body.WriteAsync(doneData, cancellationToken);
            await _response.Body.FlushAsync(cancellationToken);
            RecordSuccessfulEvent(doneData.Length);
        }

        /// <summary>
        /// Writes a keep-alive comment to maintain the connection.
        /// </summary>
        public async Task WriteKeepAliveAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            
            await EnsureHeadersWrittenAsync(cancellationToken);
            
            var keepAlive = Encoding.UTF8.GetBytes(": keep-alive\n\n");
            await _response.Body.WriteAsync(keepAlive, cancellationToken);
            await _response.Body.FlushAsync(cancellationToken);
            RecordSuccessfulEvent(keepAlive.Length);
        }

        private void RecordSuccessfulEvent(int byteCount)
        {
            Interlocked.Increment(ref _eventsWritten);
            Interlocked.Add(ref _bytesWritten, byteCount);
            _firstClientFlushAt ??= DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Extension methods for enhanced SSE support.
    /// </summary>
    public static class EnhancedSSEExtensions
    {
        /// <summary>
        /// Creates an enhanced SSE response writer for the HTTP response.
        /// </summary>
        public static EnhancedSSEResponseWriter CreateEnhancedSSEWriter(
            this HttpResponse response, 
            JsonSerializerOptions jsonOptions,
            bool enhancedEvents = true)
        {
            return new EnhancedSSEResponseWriter(response, jsonOptions, enhancedEvents);
        }
    }
}
