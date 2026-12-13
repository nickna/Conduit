using System.Text.Json;

using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Responses;

namespace ConduitLLM.Gateway.Services;

internal sealed record ResponseValidationError(string Parameter, string Message);

/// <summary>The validated chat input shared by Responses rate limiting and execution.</summary>
internal sealed record ResponseTranslation(
    ChatCompletionRequest? Request,
    string? Instructions,
    ResponseValidationError? Error)
{
    private static ResponseTranslation Failed(string parameter, string message) =>
        new(null, null, new ResponseValidationError(parameter, message));

    public static ResponseTranslation FromRequest(CreateResponseRequest request)
    {
        if (request.ExtensionData is { Count: > 0 })
        {
            var field = request.ExtensionData.Keys.Order(StringComparer.Ordinal).First();
            return Failed(field, $"Unknown Responses parameter '{field}'.");
        }

        if (string.IsNullOrWhiteSpace(request.Model))
            return Failed("model", "The 'model' parameter is required.");
        if (request.Store is not false)
            return Failed("store", "Conduit's stateless Responses subset requires 'store' to be false.");
        if (request.MaxOutputTokens is < 16)
            return Failed("max_output_tokens", "'max_output_tokens' must be at least 16.");
        if (request.Temperature is < 0 or > 2)
            return Failed("temperature", "'temperature' must be between 0 and 2.");
        if (request.TopP is < 0 or > 1)
            return Failed("top_p", "'top_p' must be between 0 and 1.");

        foreach (var unsupported in UnsupportedFields(request))
        {
            if (IsSpecified(unsupported.Value))
                return Failed(
                    unsupported.Name,
                    $"The '{unsupported.Name}' parameter is not supported by Conduit's stateless Responses subset.");
        }

        string? instructions = null;
        if (IsSpecified(request.Instructions))
        {
            if (request.Instructions!.Value.ValueKind != JsonValueKind.String)
                return Failed("instructions", "'instructions' must be a string.");
            instructions = request.Instructions.Value.GetString();
        }

        var inputResult = ParseInput(request.Input);
        if (inputResult.Error is not null)
            return Failed(inputResult.Error.Parameter, inputResult.Error.Message);

        var messages = new List<Message>();
        if (!string.IsNullOrEmpty(instructions))
        {
            messages.Add(new Message { Role = "developer", Content = instructions });
        }
        messages.AddRange(inputResult.Messages!);

        return new ResponseTranslation(
            new ChatCompletionRequest
            {
                Model = request.Model,
                Messages = messages,
                Temperature = request.Temperature,
                TopP = request.TopP,
                MaxCompletionTokens = request.MaxOutputTokens,
                Stream = request.Stream,
                StreamOptions = request.Stream == true ? new StreamOptions { IncludeUsage = true } : null,
                User = request.User,
                Store = false,
                EnableAgenticMode = false,
                MaxAgenticIterations = 1
            },
            instructions,
            null);
    }

    private static InputParseResult ParseInput(JsonElement? input)
    {
        if (!IsSpecified(input))
            return InputParseResult.Failed("input", "The 'input' parameter is required.");

        var element = input!.Value;
        if (element.ValueKind == JsonValueKind.String)
        {
            return new InputParseResult(
                [new Message { Role = MessageRole.User, Content = element.GetString() ?? string.Empty }],
                null);
        }

        if (element.ValueKind != JsonValueKind.Array)
            return InputParseResult.Failed("input", "'input' must be a string or an array of text messages.");

        var messages = new List<Message>();
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return InputParseResult.Failed($"input[{index}]", "Each input item must be a message object.");

            var allowed = new HashSet<string>(StringComparer.Ordinal) { "role", "content", "type" };
            var extra = item.EnumerateObject().Select(property => property.Name)
                .FirstOrDefault(name => !allowed.Contains(name));
            if (extra is not null)
                return InputParseResult.Failed($"input[{index}].{extra}", $"Input message field '{extra}' is not supported.");

            if (!item.TryGetProperty("role", out var roleElement) ||
                roleElement.ValueKind != JsonValueKind.String)
            {
                return InputParseResult.Failed(
                    $"input[{index}].role",
                    "Input message role must be user, assistant, system, or developer.");
            }
            var role = roleElement.GetString();
            if (role is not ("user" or "assistant" or "system" or "developer"))
            {
                return InputParseResult.Failed(
                    $"input[{index}].role",
                    "Input message role must be user, assistant, system, or developer.");
            }

            if (!item.TryGetProperty("content", out var contentElement) ||
                contentElement.ValueKind != JsonValueKind.String)
            {
                return InputParseResult.Failed(
                    $"input[{index}].content",
                    "Only string message content is supported.");
            }

            if (item.TryGetProperty("type", out var typeElement) &&
                typeElement.ValueKind is not JsonValueKind.Null &&
                (typeElement.ValueKind != JsonValueKind.String || typeElement.GetString() != "message"))
            {
                return InputParseResult.Failed(
                    $"input[{index}].type",
                    "Input message type must be 'message'.");
            }

            messages.Add(new Message
            {
                Role = role,
                Content = contentElement.GetString() ?? string.Empty
            });
            index++;
        }

        return messages.Count == 0
            ? InputParseResult.Failed("input", "'input' must contain at least one message.")
            : new InputParseResult(messages, null);
    }

    private static IEnumerable<(string Name, JsonElement? Value)> UnsupportedFields(CreateResponseRequest request)
    {
        yield return ("background", request.Background);
        yield return ("context_management", request.ContextManagement);
        yield return ("conversation", request.Conversation);
        yield return ("include", request.Include);
        yield return ("max_tool_calls", request.MaxToolCalls);
        yield return ("moderation", request.Moderation);
        yield return ("parallel_tool_calls", request.ParallelToolCalls);
        yield return ("previous_response_id", request.PreviousResponseId);
        yield return ("prompt", request.Prompt);
        yield return ("prompt_cache_key", request.PromptCacheKey);
        yield return ("prompt_cache_options", request.PromptCacheOptions);
        yield return ("prompt_cache_retention", request.PromptCacheRetention);
        yield return ("reasoning", request.Reasoning);
        yield return ("safety_identifier", request.SafetyIdentifier);
        yield return ("service_tier", request.ServiceTier);
        yield return ("stream_options", request.StreamOptions);
        yield return ("text", request.Text);
        yield return ("tool_choice", request.ToolChoice);
        yield return ("tools", request.Tools);
        yield return ("top_logprobs", request.TopLogprobs);
        yield return ("truncation", request.Truncation);
    }

    private static bool IsSpecified(JsonElement? element) =>
        element is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) };

    private sealed record InputParseResult(
        List<Message>? Messages,
        ResponseValidationError? Error)
    {
        public static InputParseResult Failed(string parameter, string message) =>
            new(null, new ResponseValidationError(parameter, message));
    }
}
