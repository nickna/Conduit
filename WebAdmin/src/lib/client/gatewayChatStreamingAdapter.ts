import { getBrowserGatewayClient } from './browserGatewayClient';
import {
  isConduitError,
  isRateLimitError,
  isChatCompletionChunk,
  isStreamingMetrics,
  isFinalMetrics,
  isStreamingErrorEvent,
  isReasoningEvent,
  isToolExecutingEvent,
  isToolResultEvent,
  buildMessageContent,
  inferAttachmentKind,
  type MessageContent,
  type StreamingCallbacks,
  type StreamMessageOptions,
  type StreamingError
} from '@/lib/gateway-api';


// Keep diagnostic shapes, never the prompt, credentials, signed URLs or inline files.
function requestPreview(request: Record<string, unknown> & {
  messages: Array<{ role: string; content: MessageContent }>;
}) {
  const redacted = '[redacted]';
  const visibleFields = ['stream', 'temperature', 'max_tokens',
    'top_p', 'frequency_penalty', 'presence_penalty', 'seed'];
  const fields = Object.fromEntries(Object.entries(request).map(([key, value]) => {
    if (value === undefined || key === 'model' || key === 'function_configuration_ids'
      || (visibleFields.includes(key) && (typeof value === 'number' || typeof value === 'boolean'))) return [key, value];
    if (key === 'plugins' && Array.isArray(value)) {
      return [key, value.map((plugin: unknown) => plugin && typeof plugin === 'object'
        && 'id' in plugin && plugin.id === 'file-parser' ? plugin : redacted)];
    }
    return [key, redacted];
  }));
  return {
    ...fields,
    messages: request.messages.map(({ role, content }) => ({
      role,
      content: Array.isArray(content)
        ? content.map(({ type }) => ({ type, [type]: redacted }))
        : redacted,
    })),
  };
}

/**
 * Delivers Gateway JSON responses and enhanced SSE streams to the same chat callbacks.
 */
export class GatewayChatStreamingAdapter {
  private abortController: AbortController | null = null;

  constructor(
    private config: {
      timeoutMs?: number;
      trackPerformanceMetrics?: boolean;
      showTokensPerSecond?: boolean;
      useServerMetrics?: boolean;
      enableLogging?: boolean;
    }
  ) {}

  /**
   * Stream a chat message using the local Gateway client.
   */
  async streamMessage(
    message: string,
    options: StreamMessageOptions,
    callbacks: StreamingCallbacks
  ): Promise<void> {
    // Track content and tool calls for callbacks (declared outside try to be accessible in catch)
    let totalContent = '';
    let totalReasoning = '';
    const toolCalls: Array<{
      id: string;
      type: 'function';
      function: {
        name: string;
        arguments: string;
      };
    }> = [];

    // Track completion state to handle race condition between finish_reason and metrics-final
    let completionTriggered = false;
    let lastFinishReason: string | null = null;

    const controller = new AbortController();
    this.abortController = controller;
    try {
      const client = await getBrowserGatewayClient();
      controller.signal.throwIfAborted();

      // Prepare the chat request
      const attachments = options.attachments ?? options.images;
      const historyAttachments = (options.messages ?? []).flatMap(
        (historyMessage) => historyMessage.attachments ?? historyMessage.images ?? []
      );
      const hasPdf = [...historyAttachments, ...(attachments ?? [])].some(item => inferAttachmentKind(item) === 'pdf');
      const dynamicParameters = options.dynamicParameters ?? {};
      const plugins: unknown[] = Array.isArray(dynamicParameters.plugins)
        ? dynamicParameters.plugins.filter((plugin: unknown) => !(plugin && typeof plugin === 'object'
          && 'id' in plugin && plugin.id === 'file-parser'))
        : [];
      if (hasPdf && options.pdfParser && options.pdfParser !== 'auto') {
        plugins.push({ id: 'file-parser', pdf: { engine: options.pdfParser } });
      }
      const chatRequest = {
        temperature: options.temperature,
        max_tokens: options.maxTokens,
        top_p: options.topP,
        frequency_penalty: options.frequencyPenalty,
        presence_penalty: options.presencePenalty,
        seed: options.seed,
        stop: options.stop,
        response_format: options.responseFormat ? { type: options.responseFormat } : undefined,
        ...dynamicParameters,
        messages: [
          ...(options.systemPrompt ? [{ role: 'system' as const, content: options.systemPrompt }] : []),
          ...(options.messages ?? []).map((historyMessage) => ({
            role: historyMessage.role,
            content: buildMessageContent(
              historyMessage.content,
              historyMessage.attachments ?? historyMessage.images
            )
          })),
          {
            role: 'user' as const,
            content: buildMessageContent(message, attachments)
          }
        ],
        model: options.model,
        stream: options.stream,
        function_configuration_ids: options.functionConfigurationIds,
        plugins: plugins.length ? plugins : undefined,
      };

      callbacks.onRequestPreview?.(requestPreview(chatRequest));
      // Start callback
      if (callbacks.onStart) {
        callbacks.onStart();
      }

      const request = { signal: controller.signal, timeout: this.config.timeoutMs ?? 300_000 };
      if (!options.stream) {
        const response = await client.chat.complete(chatRequest, request);
        const choice = response.choices?.[0];
        if (!choice?.message) throw new Error('Gateway returned no chat choices.');
        const { content, reasoning, tool_calls: calls } = choice.message;
        const text = Array.isArray(content)
          ? content.map(part => {
              if (part.type === 'text') return part.text;
              if (part.type === 'refusal') return part.refusal;
              return '';
            }).join('')
          : content;
        if (reasoning) callbacks.onReasoning?.(reasoning, reasoning);
        callbacks.onComplete?.({
          content: text ? text : reasoning ?? '',
          metadata: {
            model: response.model ?? options.model,
            finishReason: choice.finish_reason,
            tokensUsed: response.usage?.total_tokens ?? undefined,
            promptTokens: response.usage?.prompt_tokens ?? undefined,
            completionTokens: response.usage?.completion_tokens ?? undefined,
            streaming: false,
            toolCalls: calls?.map(call => ({ ...call, type: 'function' as const })),
          },
        });
        return;
      }

      const stream = await client.chat.create(chatRequest, request);
      // Process the stream
      for await (const data of stream) {
        // Handle different event types from the stream
        if (isChatCompletionChunk(data)) {
          // Handle chunk callback
          if (callbacks.onChunk) {
            // Normalize the wire chunk to the callback type.
            const transformedChunk = {
              ...data,
              choices: data.choices?.map(choice => ({
                ...choice,
                finish_reason: choice.finish_reason ?? undefined
              })) ?? []
            };
            callbacks.onChunk(transformedChunk);
          }

          // Handle content updates
          const content = data.choices?.[0]?.delta?.content;
          if (content) {
            totalContent += content;

            if (callbacks.onContent) {
              callbacks.onContent(content, totalContent);
            }
          }

          // Note: We do NOT accumulate delta.reasoning here because:
          // 1. The backend sends reasoning via dedicated "event: reasoning" SSE events
          // 2. It also includes delta.reasoning in chunks for compatibility
          // 3. Accumulating from both sources causes text duplication
          // 4. We only accumulate from the reasoning event (lines 260-272)
          //
          // If a provider sends ONLY delta.reasoning without reasoning events,
          // that's a backend issue that should be fixed by emitting reasoning events.

          // Handle tool calls in streaming response
          const deltaToolCalls = data.choices?.[0]?.delta?.tool_calls as Array<{
            index?: number;
            id?: string;
            type?: 'function';
            function?: {
              name?: string;
              arguments?: string;
            };
          }> | undefined;

          if (deltaToolCalls && Array.isArray(deltaToolCalls)) {
            for (const toolCall of deltaToolCalls) {
              const index = toolCall.index ?? 0;

              // Initialize tool call if it doesn't exist
              if (!toolCalls[index]) {
                toolCalls[index] = {
                  id: toolCall.id ?? `call_${index}`,
                  type: 'function',
                  function: {
                    name: toolCall.function?.name ?? '',
                    arguments: toolCall.function?.arguments ?? ''
                  }
                };
              } else {
                // Append to existing tool call
                if (toolCall.id) {
                  toolCalls[index].id = toolCall.id;
                }
                if (toolCall.function?.name) {
                  toolCalls[index].function.name += toolCall.function.name;
                }
                if (toolCall.function?.arguments) {
                  toolCalls[index].function.arguments += toolCall.function.arguments;
                }
              }
            }
          }

          // Check for completion in chunk (some providers send finish_reason in a chunk)
          const finishReason = data.choices?.[0]?.finish_reason;
          if (finishReason) {
            // IMPORTANT: finish_reason can appear in the middle of a stream!
            // - finish_reason: "tool_calls" = tool invocation, backend will continue streaming with tool results
            // - finish_reason: "stop" = actual end of stream
            // - finish_reason: "length" = max tokens reached, actual end

            if (finishReason === 'tool_calls') {
              // Tool call completion - DO NOT end the stream!
              // The backend will execute the tool and continue streaming the results
              // Just continue processing chunks
              continue;
            } else {
              // stop/length/other = completion detected
              // Note the finish_reason but DON'T end the stream yet
              // Wait for metrics-final event which has the actual token counts and timing
              lastFinishReason = finishReason;
              // Continue processing to wait for metrics-final event
            }
          }
        } else if (isStreamingMetrics(data)) {
          // Handle streaming metrics updates — the type guard narrows to StreamingMetrics

          // Update tokens per second if available
          if (callbacks.onTokensPerSecond && this.config.showTokensPerSecond) {
            const tokensPerSecond = data.current_tokens_per_second;
            if (tokensPerSecond !== undefined) {
              callbacks.onTokensPerSecond(tokensPerSecond);
            }
          }

          // Pass metrics to callback if available
          if (callbacks.onMetrics) {
            callbacks.onMetrics(data);
          }
        } else if (isFinalMetrics(data)) {
          // Handle final metrics - this has the accurate token counts and timing
          const finalMetrics = data;

          // Build metadata from server-provided final metrics
          // The backend calculates accurate timing using Stopwatch from request start to completion
          const metadata = {
            model: finalMetrics.model ?? options.model,
            finishReason: lastFinishReason ?? 'stop',
            tokensUsed: finalMetrics.total_tokens ?? undefined,
            completionTokens: finalMetrics.completion_tokens ?? undefined,
            promptTokens: finalMetrics.prompt_tokens ?? undefined,
            latency: finalMetrics.total_latency_ms ?? undefined,
            timeToFirstToken: finalMetrics.time_to_first_token_ms ?? undefined,
            tokensPerSecond: finalMetrics.tokens_per_second ?? finalMetrics.completion_tokens_per_second ?? undefined,
            streaming: true,
            provider: finalMetrics.provider ?? undefined,
            toolCalls: toolCalls.length > 0 ? toolCalls : undefined
          };

          // Mark completion as triggered so we don't call it again in fallback
          completionTriggered = true;

          if (callbacks.onComplete) {
            // Use reasoning as fallback if no regular content was received
            // This handles models like gpt-oss-20b that non-deterministically output to reasoning
            const finalContent = totalContent.length > 0 ? totalContent : totalReasoning;

            callbacks.onComplete({
              content: finalContent,
              metadata
            });
          }
          break; // Stream is complete
        } else if (isStreamingErrorEvent(data)) {
          // Handle error event - sent as "event: error" when upstream provider fails
          // This surfaces provider errors (model not found, auth failure, rate limit, etc.)
          const streamingError: StreamingError = Object.assign(
            new Error(data.error),
            {
              status: undefined,
              code: 'provider_error',
              context: data.error,
              retryable: false
            }
          );

          if (callbacks.onError) {
            callbacks.onError(streamingError);
          }
          completionTriggered = true; // Prevent fallback from also firing
          break; // Stream is done after an error
        } else if (isReasoningEvent(data)) {
          // Handle reasoning event - sent as "event: reasoning"
          const reasoning = data.content;
          if (reasoning) {
            totalReasoning += reasoning;

            // Call the reasoning callback if available
            if (callbacks.onReasoning) {
              callbacks.onReasoning(reasoning, totalReasoning);
            }
          }
        } else if (isToolExecutingEvent(data)) {
          // Handle tool execution status event - sent as "event: tool-executing"
          // Provides real-time feedback during function calling
          if (callbacks.onToolExecuting) {
            callbacks.onToolExecuting({
              tool_call_id: data.tool_call_id,
              function_name: data.function_name,
              status: data.status,
              result: data.result,
              cost: data.cost,
              error_message: data.error_message,
              function_execution_id: data.function_execution_id
            });
          }
        } else if (isToolResultEvent(data)) {
          // Handle individual tool result event - sent as "event: tool-result"
          // Optional detailed logging of tool execution outcomes
          if (callbacks.onToolResult) {
            callbacks.onToolResult({
              tool_call_id: data.tool_call_id,
              result: data.result,
              error: data.error
            });
          }
        }
      }

      // If stream ended without receiving metrics-final event, use fallback metadata
      // This can happen if:
      // 1. Provider doesn't send metrics-final (shouldn't happen with our backend)
      // 2. Stream was interrupted before metrics-final arrived
      // 3. Race condition where finish_reason chunk was the last chunk
      if (!completionTriggered && callbacks.onComplete) {
        const fallbackMetadata = {
          model: options.model,
          finishReason: lastFinishReason ?? 'stop',
          tokensUsed: undefined,
          completionTokens: undefined,
          promptTokens: undefined,
          latency: undefined,
          timeToFirstToken: undefined,
          tokensPerSecond: undefined,
          streaming: true,
          provider: undefined,
          toolCalls: toolCalls.length > 0 ? toolCalls : undefined
        };

        // Use reasoning as fallback if no regular content was received
        const finalContent = totalContent.length > 0 ? totalContent : totalReasoning;

        callbacks.onComplete({
          content: finalContent,
          metadata: fallbackMetadata
        });
      }
    } catch (error) {
      if (controller.signal.aborted || (error instanceof Error && error.name === 'AbortError')) {
        callbacks.onAbort?.();
      } else {
        const message = error instanceof Error ? error.message : 'Gateway chat request failed.';
        const gatewayError = isConduitError(error) ? error : undefined;
        const status = gatewayError?.statusCode;
        const wireCode = gatewayError?.context?.code;
        const code = typeof wireCode === 'string' ? wireCode : gatewayError?.code;
        const retryAfter = isRateLimitError(error) ? error.retryAfter : undefined;
        const context = code === 'function_not_allowed'
          ? 'Function access changed. Refresh the selected functions and check the WebAdmin key grants.'
          : message;
        callbacks.onError?.(Object.assign(new Error(message, { cause: error }), {
          status, code, context, retryAfter, retryable: status === 429,
        }));
      }
    } finally {
      if (this.abortController === controller) this.abortController = null;
    }
  }

  /**
   * Abort the current streaming operation
   */
  abort(): void {
    if (this.abortController) {
      this.abortController.abort();
      this.abortController = null;
    }
  }

  /**
   * Clean up resources
   */
  dispose(): void {
    this.abort();
  }
}
