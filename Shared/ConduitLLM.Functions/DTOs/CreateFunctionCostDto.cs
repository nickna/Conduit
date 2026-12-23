using ConduitLLM.Functions.Enums;
using System.Text.Json;

namespace ConduitLLM.Functions.DTOs;

/// <summary>
/// DTO for creating a new function cost configuration
/// </summary>
public class CreateFunctionCostDto
{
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
    /// <summary>Configurations to assign this price to. Unassigned prices do not apply to executions.</summary>
    public int[]? FunctionConfigurationIds { get; set; }
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; } = 1;
    public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiryDate { get; set; }
}
