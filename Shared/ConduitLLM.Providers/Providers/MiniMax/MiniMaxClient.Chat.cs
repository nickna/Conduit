using System.Text.Json;

using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers.MiniMax
{
    /// <summary>
    /// MiniMaxClient partial class containing chat completion methods.
    /// </summary>
    public partial class MiniMaxClient
    {
        /// <inheritdoc />
        public override async Task<ChatCompletionResponse> CreateChatCompletionAsync(
            ChatCompletionRequest request,
            string? apiKey = null,
            CancellationToken cancellationToken = default)
        {
            ValidateRequest(request, "CreateChatCompletion");

            return await ExecuteApiRequestAsync(async () =>
            {
                using var httpClient = CreateHttpClient(apiKey);
                
                var miniMaxRequest = CreateChatRequest(request, request.Stream == true);

                var endpoint = ChatEndpoint(miniMaxRequest);

                if (Logger.IsEnabled(LogLevel.Debug))
                {
                    var requestJson = JsonSerializer.Serialize(
                        miniMaxRequest,
                        GetRequiredJsonTypeInfo<MiniMaxChatCompletionRequest>(StreamingJsonOptions));
                    Logger.LogDebug("MiniMax request to {Endpoint}: {Request}", endpoint, requestJson);
                }

                var response = await SendMiniMaxJsonAsync<
                    MiniMaxChatCompletionRequest,
                    MiniMaxChatCompletionResponse>(
                    httpClient,
                    endpoint,
                    miniMaxRequest,
                    CaseInsensitiveJsonOptions,
                    cancellationToken);

                Logger.LogDebug("MiniMax response choices count: {Count}", response.Choices?.Count ?? 0);

                // Check for MiniMax error response
                if (response.BaseResp is { } baseResp && baseResp.StatusCode != 0)
                {
                    Logger.LogError("MiniMax error: {StatusCode} - {StatusMsg}",
                        baseResp.StatusCode, baseResp.StatusMsg);
                    throw new LLMCommunicationException($"MiniMax error: {baseResp.StatusMsg}");
                }

                if (UsesChatCompletions(miniMaxRequest.Model))
                {
                    ValidateChatUsage(response.Usage, response.Error);
                }

                var coreResponse = ConvertToCoreResponse(response, request.Model ?? ProviderModelId);
                RecordUsage(coreResponse.Usage, "CreateChatCompletion");
                return coreResponse;
            }, "CreateChatCompletion", cancellationToken);
        }

        // Only switch model IDs covered by the current chat completions contract.
        // Older integrations use the v2 streaming schema, including synthetic names.
        private static bool UsesChatCompletions(string model) =>
            string.Equals(model, "MiniMax-M4", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(model, "MiniMax-M3.1-Flash", StringComparison.OrdinalIgnoreCase);

        private string ChatEndpoint(MiniMaxChatCompletionRequest request) =>
            request.Stream && !UsesChatCompletions(request.Model)
                ? $"{_baseUrl}/v1/text/chatcompletion_v2"
                : $"{_baseUrl}/v1/chat/completions";

        private string ResolveChatModel(ChatCompletionRequest request)
        {
            // The router leaves the public alias on the request. Select the protocol,
            // token bound and wire model together from the actual provider mapping.
            if (UsesChatCompletions(ProviderModelId) ||
                (request.SelectedMappingId.HasValue &&
                 !string.IsNullOrWhiteSpace(ProviderModelId) &&
                 !string.Equals(ProviderModelId, "Unknown", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(ProviderModelId, "default-model-id", StringComparison.OrdinalIgnoreCase)))
            {
                return ProviderModelId;
            }

            // Unmapped legacy clients and provider-only lookups specify the model per call.
            return request.Model ?? ProviderModelId;
        }

        private MiniMaxChatCompletionRequest CreateChatRequest(
            ChatCompletionRequest request,
            bool stream)
        {
            var model = ResolveChatModel(request);
            var modern = UsesChatCompletions(model);
            var declared = modern ? request.MaxCompletionTokens ?? request.MaxTokens : request.MaxTokens;
            var limit = modern && request.ReservedOutputTokenLimit is int reserved
                ? Math.Min(reserved, declared ?? reserved)
                : declared;
            var useLegacyLimit = !modern || (request.MaxCompletionTokens is null && request.MaxTokens.HasValue);
            return new()
            {
                Model = model,
                Messages = ConvertMessages(request.Messages, includeNames: stream && !modern),
                Stream = stream,
                // Accounting needs provider totals even if the caller did not request a usage event.
                // Never change the caller's copy of stream_options.
                StreamOptions = modern && stream ? new StreamOptions { IncludeUsage = true } : null,
                MaxTokens = useLegacyLimit ? limit : null,
                MaxCompletionTokens = useLegacyLimit ? null : limit,
                ReasoningEffort = modern ? request.ReasoningEffort : null,
                Temperature = request.Temperature,
                TopP = request.TopP,
                Tools = ConvertTools(request.Tools),
                ToolChoice = ConvertToolChoice(request.ToolChoice),
                ReplyConstraints = request.ResponseFormat != null ? new ReplyConstraints
                {
                    GuidanceType =
                        request.ResponseFormat.Type == "json_object" ? "json_schema" : null,
                    JsonSchema =
                        request.ResponseFormat.Type == "json_object"
                            ? new Dictionary<string, string> { ["type"] = "object" }
                            : null
                } : null
            };
        }
    }
}
