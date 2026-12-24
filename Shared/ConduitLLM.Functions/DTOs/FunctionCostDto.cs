using ConduitLLM.Functions.Enums;
using System.Text.Json;

namespace ConduitLLM.Functions.DTOs;

/// <summary>
/// DTO for function cost configuration information
/// </summary>
public class FunctionCostDto
{
    public int Id { get; set; }
    public required string CostName { get; set; }
    public FunctionProviderType ProviderType { get; set; }
    public FunctionPurpose? Purpose { get; set; }
    public string? Description { get; set; }
    public decimal? BaseCost { get; set; }
    public FunctionPricingModel PricingModel { get; set; }
    public decimal? CostPerExecution { get; set; }
    public decimal? CostPerResult { get; set; }
    public decimal? CostPerToken { get; set; }
    public decimal? CostPerMinute { get; set; }
    public Dictionary<string, JsonElement>? TieredPricing { get; set; }
    public Dictionary<string, JsonElement>? PricingConfiguration { get; set; }
    /// <summary>IDs of function configurations actively assigned to this price.</summary>
    public int[] FunctionConfigurationIds { get; set; } = [];
    public bool IsActive { get; set; }
    public DateTime EffectiveDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
