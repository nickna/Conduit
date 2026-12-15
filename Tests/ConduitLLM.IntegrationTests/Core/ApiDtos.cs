using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConduitLLM.IntegrationTests.Core;

// =====================================================
// Provider Management DTOs
// =====================================================

public class CreateProviderRequest
{
    public string ProviderType { get; set; } = "";  // Enum name (Admin API requires string enums)
    public string ProviderName { get; set; } = "";
    public string? BaseUrl { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public class CreateProviderResponse
{
    public int Id { get; set; }
    public string ProviderName { get; set; } = "";
    public string ProviderType { get; set; } = "";
    public bool IsEnabled { get; set; }
}

// =====================================================
// Provider Key DTOs
// =====================================================

public class CreateProviderKeyRequest
{
    public string ApiKey { get; set; } = "";
    public string KeyName { get; set; } = "";
    public string? BaseUrl { get; set; }
    public bool IsPrimary { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public int? ProviderAccountGroup { get; set; }
}

public class CreateProviderKeyResponse
{
    public int Id { get; set; }
    public int ProviderId { get; set; }
    public string KeyName { get; set; } = "";
    public bool IsPrimary { get; set; }
    public bool IsEnabled { get; set; }
    public string ApiKey { get; set; } = "";  // Masked version
}

// =====================================================
// Model Catalog Resolution DTOs
// The bulk mapping preview resolves any existing provider identifier.
// =====================================================

public class BulkMappingPreviewRequest
{
    public List<BulkMappingItem> Mappings { get; set; } = new();
}

public class BulkMappingItem
{
    public string ModelAlias { get; set; } = "";
    public int ProviderId { get; set; }
    public string ProviderModelId { get; set; } = "";
}

public class BulkMappingPreviewResponse
{
    public List<BulkMappingResolution> Items { get; set; } = new();
    public int TotalProcessed { get; set; }
    public int ConflictCount { get; set; }
}

public class BulkMappingResolution
{
    public int Index { get; set; }
    public string ModelAlias { get; set; } = "";
    public int? ModelProviderTypeAssociationId { get; set; }
    public bool HasConflict { get; set; }
    public string? ErrorType { get; set; }
    public string? ErrorMessage { get; set; }
}

// =====================================================
// Model Mapping DTOs
// =====================================================

public class CreateModelMappingRequest
{
    public string ModelAlias { get; set; } = "";  // Model alias
    public string ProviderModelId { get; set; } = "";  // Actual model name
    public int ProviderId { get; set; }
    public int ModelProviderTypeAssociationId { get; set; }
    public int Priority { get; set; } = 0;
    public bool IsEnabled { get; set; } = true;
}

public class CreateModelMappingResponse
{
    public int Id { get; set; }
    public string ModelAlias { get; set; } = "";
    public string ProviderModelId { get; set; } = "";
    public int ProviderId { get; set; }
}

// =====================================================
// Model Cost DTOs
// =====================================================

public class CreateModelCostRequest
{
    public string CostName { get; set; } = "";
    public string PricingModel { get; set; } = "standard"; // Enum name (Admin API requires string enums)
    public List<int> ModelProviderTypeAssociationIds { get; set; } = new();
    public string ModelType { get; set; } = "chat";
    public int Priority { get; set; } = 0;
    public string? Description { get; set; }
    public decimal InputCostPerMillionTokens { get; set; }
    public decimal OutputCostPerMillionTokens { get; set; }
}

public class CreateModelCostResponse
{
    public int Id { get; set; }
    public string CostName { get; set; } = "";
    public decimal InputCostPerMillionTokens { get; set; }
    public decimal OutputCostPerMillionTokens { get; set; }
}

// =====================================================
// Virtual Key Group DTOs
// =====================================================

public class CreateVirtualKeyGroupRequest
{
    public string GroupName { get; set; } = "";
    public string? ExternalGroupId { get; set; }
    public decimal? InitialBalance { get; set; }
}

public class CreateVirtualKeyGroupResponse
{
    public int Id { get; set; }
    public string GroupName { get; set; } = "";
    public decimal Balance { get; set; }  // Current balance (not InitialBalance)
    public decimal LifetimeCreditsAdded { get; set; }
    public decimal LifetimeSpent { get; set; }
}

// =====================================================
// Virtual Key DTOs
// =====================================================

public class CreateVirtualKeyRequest
{
    public string KeyName { get; set; } = "";
    public List<string>? AllowedModels { get; set; }
    public int VirtualKeyGroupId { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public Dictionary<string, object>? Metadata { get; set; }
    public int? RateLimitRpm { get; set; }
    public int? RateLimitRpd { get; set; }
}

public class CreateVirtualKeyResponse
{
    public KeyInfo KeyInfo { get; set; } = new();
    public string VirtualKey { get; set; } = "";
}

public class KeyInfo
{
    public int Id { get; set; }
    public string KeyName { get; set; } = "";
    public int VirtualKeyGroupId { get; set; }
}

public class GetVirtualKeyResponse
{
    public string VirtualKey { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal TotalSpend { get; set; }
    public decimal RemainingCredit { get; set; }
}

// =====================================================
// Chat Completion DTOs
// =====================================================

public class ChatCompletionRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = "";
    
    [JsonPropertyName("messages")]
    public List<ChatMessage> Messages { get; set; } = new();
    
    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = false;
}

public class ChatMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "";
    
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? Content { get; set; }  // Can be string or List<ContentPart>
}

public class ContentPart
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";  // "text" or "image_url"
    
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
    
    [JsonPropertyName("image_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImageUrl? ImageUrl { get; set; }
}

public class ImageUrl
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = "";  // Base64 data URL or HTTP URL
}

public class ChatCompletionResponse
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    
    [JsonPropertyName("object")]
    public string Object { get; set; } = "";
    
    [JsonPropertyName("created")]
    public long Created { get; set; }
    
    [JsonPropertyName("model")]
    public string Model { get; set; } = "";
    
    [JsonPropertyName("choices")]
    public List<ChatChoice> Choices { get; set; } = new();
    
    [JsonPropertyName("usage")]
    public ChatUsage? Usage { get; set; }
}

public class ChatChoice
{
    [JsonPropertyName("index")]
    public int Index { get; set; }
    
    [JsonPropertyName("message")]
    public ResponseMessage Message { get; set; } = new();
    
    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; set; }
}

public class ResponseMessage
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "";
    
    [JsonPropertyName("content")]
    public string Content { get; set; } = "";  // Response is always string
}

public class ChatUsage
{
    [JsonPropertyName("prompt_tokens")]
    public int PromptTokens { get; set; }
    
    [JsonPropertyName("completion_tokens")]
    public int CompletionTokens { get; set; }
    
    [JsonPropertyName("total_tokens")]
    public int TotalTokens { get; set; }
    
    // Capture any additional provider-specific fields (e.g., SambaNova performance metrics)
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
