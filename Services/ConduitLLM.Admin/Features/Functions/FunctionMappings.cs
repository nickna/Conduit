using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Extensions;
using ConduitLLM.Functions.Utilities;

namespace ConduitLLM.Admin.Extensions
{
    public static class FunctionMappings
    {
        /// <summary>
        /// Maps a FunctionExecution entity to its Admin execution resource.
        /// </summary>
        public static AdminFunctionExecutionDto ToDto(this FunctionExecution entity) => entity.ToAdminDto();

        /// <summary>
        /// Maps a FunctionCost entity to a FunctionCostDto
        /// </summary>
        public static FunctionCostDto ToDto(this FunctionCost entity)
        {
            return new FunctionCostDto
            {
                Id = entity.Id,
                CostName = entity.CostName,
                ProviderType = entity.ProviderType,
                Purpose = entity.Purpose,
                Description = entity.Description,
                BaseCost = entity.BaseCost,
                PricingModel = entity.PricingModel,
                CostPerExecution = entity.CostPerExecution,
                CostPerResult = entity.CostPerResult,
                CostPerToken = entity.CostPerToken,
                CostPerMinute = entity.CostPerMinute,
                TieredPricing = StructuredJson.ParseObject(entity.TieredPricing),
                PricingConfiguration = StructuredJson.ParseObject(entity.PricingConfiguration),
                FunctionConfigurationIds = entity.FunctionMappings
                    .Where(mapping => mapping.IsActive)
                    .Select(mapping => mapping.FunctionConfigurationId)
                    .Order()
                    .ToArray(),
                IsActive = entity.IsActive,
                EffectiveDate = entity.EffectiveDate,
                ExpiryDate = entity.ExpiryDate,
                Priority = entity.Priority,
                CreatedAt = entity.CreatedAt,
                UpdatedAt = entity.UpdatedAt
            };
        }
    }
}
