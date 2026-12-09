using System.Collections;
using System.Text.Json;

using ConduitLLM.Core.Models;

namespace ConduitLLM.Core.Services;

/// <summary>Counts text characters and local media reservations when no vocabulary is available.</summary>
internal static class MessageTokenHeuristic
{
    public const int CharactersPerToken = 4;

    public static long CountCharacters(IReadOnlyList<Message> messages, IReadOnlyList<Tool>? tools)
    {
        var characters = messages.Sum(message =>
            (message.Role?.Length ?? 0) + (message.Name?.Length ?? 0) + ContentCharacters(message.Content) +
            (message.ToolCalls is { } calls ? ToolCallCharacters(calls) : 0));
        return characters + (tools is null ? 0 : ToolDefinitionCharacters(tools));
    }

    public static int ToolCallCharacters(IReadOnlyList<ToolCall> calls) =>
        calls.Sum(call => call.Function.Name.Length + call.Function.Arguments.Length);

    public static int ToolDefinitionCharacters(IReadOnlyList<Tool> tools) =>
        tools.Sum(tool => tool.Function.Name.Length + (tool.Function.Description?.Length ?? 0) +
                          (tool.Function.Parameters?.ToJsonString().Length ?? 0));

    public static long ContentCharacters(object? content)
    {
        switch (content)
        {
            case string text:
                return text.Length;
            case JsonElement { ValueKind: JsonValueKind.String } jsonText:
                return jsonText.GetString()!.Length;
            case JsonElement { ValueKind: JsonValueKind.Array } array:
                return array.EnumerateArray().Sum(part => (long)JsonPartCharacters(part));
            case IEnumerable parts when content is not IDictionary:
                long count = 0;
                foreach (var part in parts)
                    count += PartCharacters(part);
                return count;
            default:
                return PartCharacters(content);
        }
    }

    private static int PartCharacters(object? part) => part switch
    {
        TextContentPart text => text.Text?.Length ?? 0,
        ImageUrlContentPart image => CharactersPerToken * (image.ImageUrl is null
            ? ImageTokenCalculator.ConservativeHighDetailTokens
            : ImageTokenCalculator.EstimateImageTokens(image.ImageUrl).Tokens),
        InputAudioContentPart => CharactersPerToken * MediaReservation("input_audio"),
        VideoUrlContentPart => CharactersPerToken * MediaReservation("video_url"),
        FileContentPart => CharactersPerToken * MediaReservation("file"),
        ProviderContentPart provider => ProviderPartCharacters(provider),
        JsonElement json => JsonPartCharacters(json),
        IDictionary fields when StringValue(fields["type"]) is { } type => PartCharacters(type, fields[type]),
        _ => 0
    };

    private static int JsonPartCharacters(JsonElement part)
    {
        if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String)
            return 0;

        var name = type.GetString()!;
        part.TryGetProperty(name, out var value);
        return PartCharacters(name, value);
    }

    private static int ProviderPartCharacters(ProviderContentPart part)
    {
        JsonElement value = default;
        part.ExtensionData?.TryGetValue(part.Type, out value);
        return PartCharacters(part.Type, value);
    }

    private static string? StringValue(object? value) => value switch
    {
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
        _ => null
    };

    private static int PartCharacters(string type, object? value) => type switch
    {
        "text" => StringValue(value)?.Length ?? 0,
        "image_url" => CharactersPerToken * (value switch
        {
            JsonElement image => ImageTokenCalculator.EstimateImageUrlTokens(image).Tokens,
            ImageUrl image => ImageTokenCalculator.EstimateImageTokens(image).Tokens,
            IDictionary image when StringValue(image["url"]) is { } url =>
                ImageTokenCalculator.EstimateImageTokens(new ImageUrl { Url = url, Detail = StringValue(image["detail"]) }).Tokens,
            _ => ImageTokenCalculator.ConservativeHighDetailTokens
        }),
        _ => CharactersPerToken * MediaReservation(type)
    };

    public static int MediaReservation(string type) => type switch
    {
        "input_audio" => 8_192,
        "video_url" or "file" => 16_384,
        _ => 1_024
    };
}
