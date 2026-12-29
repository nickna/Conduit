using System.Text.Json;

using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Utilities;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers.MiniMax
{
    /// <summary>
    /// MiniMaxClient partial class containing utility and helper methods.
    /// </summary>
    public partial class MiniMaxClient
    {
        private List<MiniMaxMessage> ConvertMessages(List<Message> messages, bool includeNames = false)
        {
            var miniMaxMessages = new List<MiniMaxMessage>();
            
            foreach (var message in messages)
            {
                var miniMaxMessage = new MiniMaxMessage
                {
                    Role = message.Role,
                    Content = ConvertMessageContent(message.Content ?? string.Empty)
                };

                // The v2 streaming API requires name fields
                if (includeNames)
                {
                    miniMaxMessage.Name = message.Role switch
                    {
                        "system" => "MiniMax AI",
                        "user" => "user", 
                        "assistant" => "assistant",
                        _ => message.Role
                    };
                }
                
                if (message.Role == "assistant" && message.ToolCalls != null && message.ToolCalls.Any())
                {
                    // MiniMax uses function_call format, convert from tool_calls
                    var firstToolCall = message.ToolCalls[0];
                    if (firstToolCall.Function != null)
                    {
                        miniMaxMessage.FunctionCall = new MiniMaxFunctionCall
                        {
                            Name = firstToolCall.Function.Name,
                            Arguments = firstToolCall.Function.Arguments
                        };
                    }
                }
                
                miniMaxMessages.Add(miniMaxMessage);
            }
            
            return miniMaxMessages;
        }

        private object ConvertMessageContent(object content)
        {
            if (content is string stringContent)
            {
                return stringContent;
            }
            else if (content is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Array)
            {
                var miniMaxParts = new List<object>();
                foreach (var element in jsonElement.EnumerateArray())
                {
                    if (element.TryGetProperty("type", out var typeElement))
                    {
                        var type = typeElement.GetString();
                        if (type == "text" && element.TryGetProperty("text", out var textElement))
                        {
                            miniMaxParts.Add(new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = textElement.GetString()
                            });
                        }
                        else if (type == "image_url" && element.TryGetProperty("image_url", out var imageElement) &&
                                 imageElement.TryGetProperty("url", out var urlElement))
                        {
                            miniMaxParts.Add(new Dictionary<string, object?>
                            {
                                ["type"] = "image_url",
                                ["image_url"] = new Dictionary<string, string?>
                                {
                                    ["url"] = urlElement.GetString()
                                }
                            });
                        }
                    }
                }
                return miniMaxParts;
            }
            else if (content is List<object> contentParts)
            {
                // Handle if content is already a list of objects
                return contentParts;
            }
            
            return content;
        }

        private List<MiniMaxTool>? ConvertTools(List<Tool>? tools)
        {
            if (tools == null || !tools.Any())
                return null;

            var miniMaxTools = new List<MiniMaxTool>();
            foreach (var tool in tools)
            {
                if (tool.Type == "function" && tool.Function != null)
                {
                    miniMaxTools.Add(new MiniMaxTool
                    {
                        Type = "function",
                        Function = new MiniMaxFunctionDefinition
                        {
                            Name = tool.Function.Name,
                            Description = tool.Function.Description,
                            Parameters = tool.Function.Parameters
                        }
                    });
                }
            }

            return miniMaxTools.Any() ? miniMaxTools : null;
        }

        private object? ConvertToolChoice(ToolChoice? toolChoice)
        {
            if (toolChoice == null)
                return null;

            // Get the serialized value from ToolChoice
            var serializedValue = toolChoice.GetSerializedValue();
            
            // If it's already a string (like "auto", "none"), return it directly
            if (serializedValue is string stringChoice)
            {
                return stringChoice;
            }
            
            // Otherwise, it's a function choice object, return it as-is
            // MiniMax expects the same format as OpenAI
            return serializedValue;
        }

        private ChatCompletionResponse ConvertToCoreResponse(MiniMaxChatCompletionResponse miniMaxResponse, string modelId)
        {
            Logger.LogDebug("Converting MiniMax response: Id={Id}, ChoiceCount={ChoiceCount}, BaseResp={BaseResp}", 
                miniMaxResponse.Id, miniMaxResponse.Choices?.Count ?? 0, miniMaxResponse.BaseResp?.StatusCode ?? 0);
            
            var response = new ChatCompletionResponse
            {
                Id = miniMaxResponse.Id ?? Guid.NewGuid().ToString(),
                Object = "chat.completion",
                Created = miniMaxResponse.Created ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Model = modelId,
                Choices = new List<Choice>()
            };

            if (miniMaxResponse.Choices != null)
            {
                foreach (var choice in miniMaxResponse.Choices)
                {
                    Logger.LogDebug("MiniMax choice: Index={Index}, Role={Role}, Content={Content}, FinishReason={FinishReason}", 
                        choice.Index, choice.Message?.Role, choice.Message?.Content?.ToString()?.Substring(0, Math.Min(50, choice.Message?.Content?.ToString()?.Length ?? 0)), choice.FinishReason);
                    
                    response.Choices.Add(new Choice
                    {
                        Index = choice.Index,
                        Message = new Message
                        {
                            Role = choice.Message?.Role ?? "assistant",
                            // MiniMax sometimes returns content in ReasoningContent field instead of Content
                            // This appears to be for models that support reasoning tokens (similar to OpenAI o1)
                            // Check if Content is null, empty string, or whitespace
                            Content = !string.IsNullOrWhiteSpace(choice.Message?.Content?.ToString()) 
                                ? choice.Message.Content.ToString()!
                                : (choice.Message?.ReasoningContent ?? string.Empty),
                            ToolCalls = ConvertFunctionCallToToolCalls(choice.Message?.FunctionCall)
                        },
                        FinishReason = choice.FinishReason ?? "stop"
                    });
                }
            }

            if (miniMaxResponse.Usage != null)
            {
                response.Usage = ConvertUsage(miniMaxResponse.Usage);
            }

            return response;
        }

        private static void ValidateChatUsage(MiniMaxUsage? usage, System.Text.Json.JsonElement? error)
        {
            // Input, cached input and output have different rates. A total alone
            // cannot establish a charge. Let the gateway retain uncertain spend.
            if (error.HasValue || usage?.PromptTokens is not int input || usage.CompletionTokens is not int output)
            {
                throw new ConduitLLM.Core.Exceptions.LLMCommunicationException(
                    "MiniMax did not return input and output token counts.");
            }

            var sum = (long)input + output;
            var cached = usage.PromptTokensDetails?.CachedTokens ?? 0;
            if (input < 0 || output < 0 || sum > int.MaxValue || cached < 0 || cached > input ||
                (usage.TotalTokens is int total && total != sum))
            {
                throw new ConduitLLM.Core.Exceptions.LLMCommunicationException(
                    "MiniMax did not return consistent input and output token counts.");
            }
        }

        private static Usage ConvertUsage(MiniMaxUsage usage) => new()
        {
            PromptTokens = usage.PromptTokens,
            CompletionTokens = usage.CompletionTokens,
            TotalTokens = usage.TotalTokens,
            CachedInputTokens = usage.PromptTokensDetails?.CachedTokens,
            CachedInputTokensIncludedInPrompt = true
        };

        private List<ToolCall>? ConvertFunctionCallToToolCalls(MiniMaxFunctionCall? functionCall)
        {
            if (functionCall == null)
                return null;

            return new List<ToolCall>
            {
                new ToolCall
                {
                    Id = Guid.NewGuid().ToString(),
                    Type = "function",
                    Function = new FunctionCall
                    {
                        Name = functionCall.Name,
                        Arguments = functionCall.Arguments
                    }
                }
            };
        }

        private string ValidateMediaUrl(string url)
        {
            if (MediaRecoveryDestination.IsValidUrl(url))
                return url;

            // A local provider fixture can serve its own artifacts only on its configured origin.
            if (Uri.TryCreate(url, UriKind.Absolute, out var media) && media.IsLoopback &&
                media.Scheme is "http" or "https" && string.IsNullOrEmpty(media.UserInfo) &&
                string.IsNullOrEmpty(media.Fragment) && Uri.TryCreate(_baseUrl, UriKind.Absolute, out var origin) &&
                media.GetLeftPart(UriPartial.Authority) == origin.GetLeftPart(UriPartial.Authority))
                return url;

            throw new LLMCommunicationException("MiniMax returned an invalid media URL.");
        }

        private async Task<byte[]?> DownloadMediaAsync(string url, string clientName, CancellationToken cancellationToken)
        {
            // Only the API client may carry the provider's bearer token. The CDN URL is already signed.
            // Resolve and pin public addresses on connect. Do not follow redirects or log signed URLs.
            using var client = HttpClientFactory!.CreateClient(
                new Uri(url).IsLoopback ? clientName : MediaRecoveryDestination.ClientName);
            client.DefaultRequestHeaders.Authorization = null;
            try
            {
                return await client.GetByteArrayAsync(url, cancellationToken);
            }
            catch (HttpRequestException)
            {
                Logger.LogWarning("MiniMax media download failed. Returning the supplied URL.");
                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Logger.LogWarning("MiniMax media download timed out. Returning the supplied URL.");
                return null;
            }
        }

        private static string MapSizeToAspectRatio(string? size)
        {
            return size switch
            {
                "1792x1024" => "16:9",
                "1024x1792" => "9:16",
                "1024x1024" => "1:1",
                "512x512" => "1:1",
                "2048x2048" => "1:1",
                _ => "1:1" // Default to square
            };
        }
    }
}
