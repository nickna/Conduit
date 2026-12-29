using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Utilities
{
    /// <summary>
    /// Helper class for processing streaming responses, particularly server-sent events (SSE)
    /// from LLM provider APIs.
    /// </summary>
    public static class StreamHelper
    {
        /// <summary>
        /// Processes a server-sent event (SSE) stream from an HTTP response and yields deserialized objects.
        /// </summary>
        /// <typeparam name="T">The type to deserialize each data event into.</typeparam>
        /// <param name="response">The HTTP response containing the SSE stream.</param>
        /// <param name="logger">Optional logger for errors and debugging.</param>
        /// <param name="options">Optional JSON serialization options.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of deserialized objects from the stream.</returns>
        public static async IAsyncEnumerable<T> ProcessSseStreamAsync<T>(
            HttpResponseMessage response,
            JsonTypeInfo<T> jsonTypeInfo,
            ILogger? logger = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var dataBuffer in ReadSseDataLinesAsync(response, logger, cancellationToken))
            {
                var data = DeserializeFrame(dataBuffer, jsonTypeInfo, logger);
                if (data != null)
                {
                    yield return data;
                }
            }
        }

        /// <summary>
        /// For providers whose last accounting event can revise earlier usage. A dropped
        /// frame or premature EOF makes those earlier counts unsafe to settle.
        /// </summary>
        public static async IAsyncEnumerable<T> ProcessCompleteSseStreamAsync<T>(
            HttpResponseMessage response,
            JsonTypeInfo<T> jsonTypeInfo,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : class
        {
            await foreach (var data in ReadSseDataLinesAsync(response, null, cancellationToken, requireDone: true))
            {
                T? frame;
                try
                {
                    frame = JsonSerializer.Deserialize(data, jsonTypeInfo);
                }
                catch (JsonException ex)
                {
                    throw new LLMCommunicationException("Invalid provider stream event.", ex);
                }
                yield return frame ?? throw new LLMCommunicationException("Empty provider stream event.");
            }
        }

        private static T? DeserializeFrame<T>(string dataBuffer, JsonTypeInfo<T> jsonTypeInfo, ILogger? logger)
        {
            T? data = default;
            try
            {
                data = JsonSerializer.Deserialize(dataBuffer, jsonTypeInfo);
            }
            catch (JsonException ex)
            {
                logger?.LogWarning(ex, "Error deserializing stream chunk: {Data}", dataBuffer);
            }

            if (data != null)
            {
                logger?.LogTrace("Yielding deserialized stream chunk");
            }
            return data;
        }

        /// <summary>
        /// Maps each SSE JSON frame. Supply direct metadata only when the mapper
        /// simply deserializes the original JSON into the same model.
        /// </summary>
        public static async IAsyncEnumerable<T> ProcessMappedSseStreamAsync<T>(
            HttpResponseMessage response,
            JsonTypeInfo<JsonElement> elementType,
            Func<JsonElement, T?> map,
            JsonTypeInfo<T>? directType,
            ILogger? logger = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : class
        {
            await foreach (var data in ReadSseDataLinesAsync(response, logger, cancellationToken))
            {
                if (cancellationToken.IsCancellationRequested) yield break;

                if (directType != null && TryReadDirect(data, directType, out var chunk))
                {
                    logger?.LogTrace("Yielding deserialized stream chunk");
                    if (cancellationToken.IsCancellationRequested) yield break;
                    if (chunk != null) yield return chunk;
                    continue;
                }

                var element = DeserializeFrame(data, elementType, logger);
                if (cancellationToken.IsCancellationRequested) yield break;
                var mapped = map(element);
                if (mapped != null) yield return mapped;
            }
        }

        private static bool TryReadDirect<T>(string data, JsonTypeInfo<T> type, out T? chunk)
        {
            try
            {
                chunk = JsonSerializer.Deserialize(data, type);
                return true;
            }
            catch (JsonException)
            {
                // Reproduce the original failure through the mapper. Invalid JSON
                // becomes Undefined, while valid JSON can fail during typed mapping.
                chunk = default;
                return false;
            }
        }

        /// <summary>
        /// Reads raw SSE data lines from an HTTP response stream, yielding each complete
        /// event's data payload as a string. Handles SSE framing (event:/data: prefixes,
        /// empty-line delimiters, and the [DONE] sentinel) so callers only receive
        /// deserialization-ready JSON strings.
        /// </summary>
        /// <param name="response">The HTTP response containing the SSE stream.</param>
        /// <param name="logger">Optional logger for debugging.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <param name="requireDone">Reject premature EOF when usage can be revised.</param>
        /// <returns>An async enumerable of raw JSON data strings from SSE events.</returns>
        private static async IAsyncEnumerable<string> ReadSseDataLinesAsync(
            HttpResponseMessage response,
            ILogger? logger,
            [EnumeratorCancellation] CancellationToken cancellationToken = default,
            bool requireDone = false)
        {
            logger?.LogDebug("Beginning to process SSE stream");
            logger?.LogDebug(
                "Response header names: {HeaderNames}",
                string.Join(
                    "; ",
                    response.Headers.Select(header => header.Key)
                        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)));
            logger?.LogDebug(
                "Content header names: {HeaderNames}",
                string.Join(
                    "; ",
                    response.Content.Headers.Select(header => header.Key)
                        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)));

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            string? line;
            string dataBuffer = string.Empty;
            // Strict accounting streams may split a JSON event across multiple data lines.
            const int maxEventChars = 1024 * 1024;
            var eventData = requireDone ? new StringBuilder() : null;
            int lineCount = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                line = await reader.ReadLineAsync(cancellationToken);
                if (line == null) break; // End of stream
                lineCount++;

                // Log first few lines for debugging
                if (lineCount <= 5)
                {
                    logger?.LogDebug("SSE line {LineNumber}: '{Line}'", lineCount, line);
                }

                if (string.IsNullOrEmpty(line))
                {
                    // Empty line indicates the end of an event
                    if (eventData is { Length: > 0 })
                    {
                        dataBuffer = eventData.ToString();
                        eventData.Clear();
                    }
                    if (!string.IsNullOrEmpty(dataBuffer))
                    {
                        // Process the complete event data
                        if (dataBuffer == "[DONE]")
                        {
                            logger?.LogDebug("Received end of stream marker [DONE]");
                            yield break;
                        }

                        yield return dataBuffer;

                        // Reset for next event
                        dataBuffer = string.Empty;
                    }
                    continue;
                }

                // Check for event type
                if (line.StartsWith("event:"))
                {
                    // Event line - just continue to the next line
                    continue;
                }

                // Process data lines
                if (line.StartsWith("data:"))
                {
                    var value = line.AsSpan(5).TrimStart();
                    if (eventData is null)
                    {
                        dataBuffer = value.ToString();
                        continue;
                    }
                    if (eventData.Length != 0) eventData.Append('\n');
                    if (value.Length > maxEventChars - eventData.Length)
                        throw new LLMCommunicationException("Provider stream event exceeded the size limit.");
                    eventData.Append(value);
                }
            }
            if (eventData is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (eventData.ToString() != "[DONE]")
                {
                    throw new LLMCommunicationException("Provider stream ended without a completion marker.");
                }
            }
        }

        /// <summary>
        /// Processes a server-sent event (SSE) stream specially formatted for LLM chat completion responses.
        /// </summary>
        /// <param name="response">The HTTP response containing the SSE stream.</param>
        /// <param name="logger">Optional logger for errors and debugging.</param>
        /// <param name="options">Optional JSON serialization options.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of ChatCompletionChunk objects from the stream.</returns>
        public static async IAsyncEnumerable<ChatCompletionChunk> ProcessLlmStreamAsync(
            HttpResponseMessage response,
            ILogger? logger = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var chunk in ProcessSseStreamAsync<ChatCompletionChunk>(
                response,
                CoreHttpJsonContext.Default.ChatCompletionChunk,
                logger,
                cancellationToken))
            {
                yield return chunk;
            }
        }

        /// <summary>
        /// Transforms one async enumerable stream into another by applying a transform function to each item.
        /// </summary>
        /// <typeparam name="TInput">The input stream item type.</typeparam>
        /// <typeparam name="TOutput">The output stream item type.</typeparam>
        /// <param name="source">The source async enumerable to transform.</param>
        /// <param name="transform">The function to apply to each item.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of transformed items.</returns>
        public static async IAsyncEnumerable<TOutput> TransformStreamAsync<TInput, TOutput>(
            IAsyncEnumerable<TInput> source,
            Func<TInput, TOutput> transform,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var item in source.WithCancellation(cancellationToken))
            {
                yield return transform(item);
            }
        }

        /// <summary>
        /// Transforms one async enumerable stream into another by applying an async transform function to each item.
        /// </summary>
        /// <typeparam name="TInput">The input stream item type.</typeparam>
        /// <typeparam name="TOutput">The output stream item type.</typeparam>
        /// <param name="source">The source async enumerable to transform.</param>
        /// <param name="transform">The async function to apply to each item.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of transformed items.</returns>
        public static async IAsyncEnumerable<TOutput> TransformStreamAsync<TInput, TOutput>(
            IAsyncEnumerable<TInput> source,
            Func<TInput, Task<TOutput>> transform,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var item in source.WithCancellation(cancellationToken))
            {
                yield return await transform(item);
            }
        }

        /// <summary>
        /// Filters an async enumerable stream to include only items that satisfy a predicate.
        /// </summary>
        /// <typeparam name="T">The stream item type.</typeparam>
        /// <param name="source">The source async enumerable to filter.</param>
        /// <param name="predicate">A function to test each element for a condition.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of filtered items.</returns>
        public static async IAsyncEnumerable<T> FilterStreamAsync<T>(
            IAsyncEnumerable<T> source,
            Func<T, bool> predicate,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var item in source.WithCancellation(cancellationToken))
            {
                if (predicate(item))
                {
                    yield return item;
                }
            }
        }

        /// <summary>
        /// Merges two async enumerable streams into a single stream, preserving order.
        /// </summary>
        /// <typeparam name="T">The stream item type.</typeparam>
        /// <param name="first">The first async enumerable.</param>
        /// <param name="second">The second async enumerable.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable containing all items from both streams in order.</returns>
        public static async IAsyncEnumerable<T> MergeOrderedStreamsAsync<T>(
            IAsyncEnumerable<T> first,
            IAsyncEnumerable<T> second,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var item in first.WithCancellation(cancellationToken))
            {
                yield return item;
            }

            await foreach (var item in second.WithCancellation(cancellationToken))
            {
                yield return item;
            }
        }

        /// <summary>
        /// Processes a response stream from a provider that doesn't use standard SSE format.
        /// </summary>
        /// <typeparam name="TRaw">The raw response type from the provider.</typeparam>
        /// <typeparam name="TResult">The standardized result type to convert to.</typeparam>
        /// <param name="response">The HTTP response containing the stream.</param>
        /// <param name="converter">A function to convert from raw format to result format.</param>
        /// <param name="delimiter">Optional line delimiter (defaults to newline).</param>
        /// <param name="logger">Optional logger for errors and debugging.</param>
        /// <param name="options">Optional JSON serialization options.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>An async enumerable of standardized result objects.</returns>
        public static async IAsyncEnumerable<TResult> ProcessCustomStreamAsync<TRaw, TResult>(
            HttpResponseMessage response,
            Func<TRaw, TResult> converter,
            JsonTypeInfo<TRaw> jsonTypeInfo,
            string delimiter = "\n",
            ILogger? logger = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            // Process the stream outside of any try-catch
            foreach (var result in await ExtractCustomStreamDataAsync<TRaw, TResult>(
                response, converter, jsonTypeInfo, delimiter, logger, cancellationToken))
            {
                yield return result;
            }
        }

        /// <summary>
        /// Extracts and converts data from a custom stream format.
        /// </summary>
        private static async Task<List<TResult>> ExtractCustomStreamDataAsync<TRaw, TResult>(
            HttpResponseMessage response,
            Func<TRaw, TResult> converter,
            JsonTypeInfo<TRaw> jsonTypeInfo,
            string delimiter,
            ILogger? logger,
            CancellationToken cancellationToken)
        {
            var results = new List<TResult>();

            try
            {
                logger?.LogDebug("Beginning to process custom stream with delimiter: {Delimiter}", delimiter);
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var reader = new StreamReader(stream, Encoding.UTF8);

                string? line;
                while (!cancellationToken.IsCancellationRequested)
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                    if (line == null) break; // End of stream
                    if (string.IsNullOrEmpty(line))
                    {
                        continue;
                    }

                    try
                    {
                        var rawData = JsonSerializer.Deserialize(line, jsonTypeInfo);
                        if (rawData != null)
                        {
                            logger?.LogTrace("Converting raw stream data to result type");
                            results.Add(converter(rawData));
                        }
                    }
                    catch (JsonException ex)
                    {
                        logger?.LogWarning(ex, "Error deserializing custom stream line: {Line}", line);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                logger?.LogDebug("Stream processing was cancelled");
                throw;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error processing custom stream");
                throw new LLMCommunicationException("Error processing custom streaming response", ex);
            }

            return results;
        }
    }
}
