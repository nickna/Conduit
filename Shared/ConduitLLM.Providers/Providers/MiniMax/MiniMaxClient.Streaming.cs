using System.Runtime.CompilerServices;

using ConduitLLM.Core.Models;
using ConduitLLM.Core.Exceptions;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers.MiniMax
{
    /// <summary>
    /// MiniMaxClient partial class containing streaming functionality.
    /// </summary>
    public partial class MiniMaxClient
    {
        /// <inheritdoc/>
        public override async IAsyncEnumerable<ChatCompletionChunk> StreamChatCompletionAsync(
            ChatCompletionRequest request,
            string? apiKey = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ValidateRequest(request, "StreamChatCompletion");

            await foreach (var chunk in RunStreamingAsync(
                ct => ReadMiniMaxStreamAsync(request, apiKey, ct),
                "StreamChatCompletion",
                request.Model ?? ProviderModelId,
                cancellationToken))
            {
                yield return chunk;
            }
        }

        private async IAsyncEnumerable<ChatCompletionChunk> ReadMiniMaxStreamAsync(
            ChatCompletionRequest request,
            string? apiKey,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using var httpClient = CreateHttpClient(apiKey);
            var miniMaxRequest = CreateChatRequest(request, stream: true);
            var endpoint = ChatEndpoint(miniMaxRequest);

            if (Logger.IsEnabled(LogLevel.Debug))
            {
                var requestJson = System.Text.Json.JsonSerializer.Serialize(
                    miniMaxRequest,
                    GetRequiredJsonTypeInfo<MiniMaxChatCompletionRequest>(StreamingJsonOptions));
                Logger.LogDebug(
                    "MiniMax Streaming Request to {Endpoint}: {Request}",
                    endpoint,
                    requestJson);
            }

            using var response = await Core.Utilities.HttpClientHelper.SendStreamingRequestAsync(
                httpClient,
                HttpMethod.Post,
                endpoint,
                miniMaxRequest,
                GetRequiredJsonTypeInfo<MiniMaxChatCompletionRequest>(StreamingJsonOptions),
                null,
                Logger,
                cancellationToken);
            var reportedUsage = false;

            var modern = UsesChatCompletions(miniMaxRequest.Model);
            var metadata = MiniMaxStreamJsonContext.Default.MiniMaxStreamChunk;
            var frames = modern
                ? Core.Utilities.StreamHelper.ProcessCompleteSseStreamAsync(response, metadata, cancellationToken)
                : Core.Utilities.StreamHelper.ProcessSseStreamAsync(response, metadata, Logger, cancellationToken);
            MiniMaxStreamChunk? latestReport = null;
            await foreach (var chunk in frames.WithCancellation(cancellationToken))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    Logger.LogInformation("MiniMax streaming cancelled by client");
                    yield break;
                }

                if (chunk == null)
                {
                    Logger.LogDebug("Received null chunk from MiniMax stream");
                    continue;
                }

                Logger.LogDebug(
                    "Received MiniMax chunk with ID: {Id}, Choices: {ChoiceCount}",
                    chunk.Id,
                    chunk.Choices?.Count ?? 0);

                if (chunk.BaseResp is { } baseResp && baseResp.StatusCode != 0)
                {
                    throw new LLMCommunicationException($"MiniMax error: {baseResp.StatusMsg}");
                }

                if (modern && chunk.Error.HasValue)
                {
                    throw new LLMCommunicationException("MiniMax returned an error during streaming.");
                }
                if (modern && chunk.Usage != null)
                {
                    latestReport = chunk;
                }

                ChatCompletionChunk convertedChunk;
                try
                {
                    convertedChunk = ConvertToChunk(chunk, request.Model ?? ProviderModelId);
                }
                catch (System.Text.Json.JsonException jsonEx)
                {
                    throw new LLMCommunicationException(
                        $"Failed to parse MiniMax chunk: {jsonEx.Message}",
                        jsonEx);
                }
                catch (Exception conversionException)
                {
                    throw new LLMCommunicationException(
                        $"Failed to convert MiniMax chunk: {conversionException.Message}",
                        conversionException);
                }

                if (modern)
                {
                    // A later event can revise usage after finish_reason. Forward content
                    // immediately but publish a single usage event only after [DONE].
                    convertedChunk.Usage = null;
                    if (convertedChunk.Choices.Count > 0)
                    {
                        yield return convertedChunk;
                    }
                    continue;
                }

                if (!reportedUsage && convertedChunk.Usage is { } chunkUsage &&
                    (chunkUsage.PromptTokens > 0 ||
                     chunkUsage.CompletionTokens > 0 ||
                     chunkUsage.TotalTokens > 0))
                {
                    RecordUsage(chunkUsage, "StreamChatCompletion");
                    reportedUsage = true;
                }

                yield return convertedChunk;
            }

            if (modern)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateChatUsage(latestReport?.Usage, latestReport?.Error);
                var usage = ConvertUsage(latestReport!.Usage!);
                RecordUsage(usage, "StreamChatCompletion");
                yield return new ChatCompletionChunk
                {
                    Id = latestReport.Id ?? Guid.NewGuid().ToString(),
                    Object = "chat.completion.chunk",
                    Created = latestReport.Created ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    Model = request.Model ?? ProviderModelId,
                    Choices = [],
                    Usage = usage
                };
            }
            Logger.LogDebug("MiniMax streaming completed");
        }

        private ChatCompletionChunk ConvertToChunk(MiniMaxStreamChunk miniMaxChunk, string modelId)
        {
            Logger.LogDebug("Converting MiniMax chunk: Id={Id}, ChoiceCount={ChoiceCount}",
                miniMaxChunk.Id, miniMaxChunk.Choices?.Count ?? 0);

            var chunk = new ChatCompletionChunk
            {
                Id = miniMaxChunk.Id ?? Guid.NewGuid().ToString(),
                Object = "chat.completion.chunk",
                Created = miniMaxChunk.Created ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Model = modelId,
                Choices = new List<StreamingChoice>(),
                Usage = miniMaxChunk.Usage is { } usage &&
                    (usage.PromptTokens.HasValue || usage.CompletionTokens.HasValue || usage.TotalTokens.HasValue)
                    ? ConvertUsage(usage) : null
            };

            if (miniMaxChunk.Choices != null)
            {
                foreach (var choice in miniMaxChunk.Choices)
                {
                    // DEVIATION FROM OPENAI SPEC: MiniMax sends a non-standard final chunk
                    // OpenAI spec: All chunks should only use 'delta' field for content
                    // MiniMax behavior: Final chunk with finish_reason="stop" contains:
                    //   - A complete 'message' field with the full assembled content
                    //   - object: "chat.completion" instead of "chat.completion.chunk"
                    // This is redundant (content was already streamed) and breaks OpenAI compatibility.
                    // We must check both delta and message fields to handle this non-standard format.

                    string? content = null;
                    string? role = null;
                    MiniMaxFunctionCall? functionCall = null;

                    if (choice.Message != null)
                    {
                        Logger.LogDebug("MiniMax non-standard final chunk detected with complete message");

                        content = !string.IsNullOrEmpty(choice.Message.Content?.ToString())
                            ? choice.Message.Content.ToString()
                            : choice.Message.ReasoningContent;
                        role = choice.Message.Role;
                        functionCall = choice.Message.FunctionCall;

                        if (!string.IsNullOrEmpty(content) && choice.FinishReason == "stop")
                        {
                            Logger.LogDebug("Skipping redundant complete message in MiniMax final chunk");
                            content = null;
                        }
                    }
                    else if (choice.Delta != null)
                    {
                        content = !string.IsNullOrEmpty(choice.Delta.Content)
                            ? choice.Delta.Content
                            : choice.Delta.ReasoningContent;
                        role = choice.Delta.Role;
                        functionCall = choice.Delta.FunctionCall;
                    }

                    Logger.LogDebug("MiniMax choice: Index={Index}, Content={Content}, Role={Role}, FinishReason={FinishReason}, HasMessage={HasMessage}",
                        choice.Index, content, role, choice.FinishReason, choice.Message != null);

                    chunk.Choices.Add(new StreamingChoice
                    {
                        Index = choice.Index,
                        Delta = new DeltaContent
                        {
                            Role = role,
                            Content = content,
                            ToolCalls = ConvertDeltaFunctionCallToToolCalls(functionCall)
                        },
                        FinishReason = choice.FinishReason
                    });
                }
            }

            return chunk;
        }

        private List<ToolCallChunk>? ConvertDeltaFunctionCallToToolCalls(MiniMaxFunctionCall? functionCall)
        {
            if (functionCall == null)
                return null;

            return new List<ToolCallChunk>
            {
                new ToolCallChunk
                {
                    Index = 0,
                    Id = Guid.NewGuid().ToString(),
                    Type = "function",
                    Function = new FunctionCallChunk
                    {
                        Name = functionCall.Name,
                        Arguments = functionCall.Arguments
                    }
                }
            };
        }
    }
}
