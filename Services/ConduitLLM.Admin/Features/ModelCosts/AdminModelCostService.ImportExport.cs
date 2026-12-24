using ConduitLLM.Core.Extensions;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Utilities;

namespace ConduitLLM.Admin.Services
{
    /// <summary>
    /// Service implementation for managing model costs - Import/Export functionality
    /// </summary>
    public partial class AdminModelCostService
    {
        /// <inheritdoc />
        public Task<BulkImportResult> ImportModelCostsAsync(IEnumerable<CreateModelCostDto> modelCosts, bool snapshot = false)
        {
            ArgumentNullException.ThrowIfNull(modelCosts);
            return ImportRowsAsync(modelCosts.Select(dto => new ImportRow(dto)), snapshot);
        }

        // Ordinary DTO imports preserve unspecified optional fields. File snapshots also
        // carry explicit nulls so a provider default can replace an old override.
        private sealed record ImportRow(CreateModelCostDto Cost, bool HasMultiplier = false,
            bool HasCacheRead = false, bool HasCacheWrite = false, bool HasReasoning = false);

        private async Task<BulkImportResult> ImportRowsAsync(IEnumerable<ImportRow> rows, bool snapshot = false)
        {
            var result = new BulkImportResult();
            int totalCount = 0;
            foreach (var row in rows)
            {
                totalCount++;
                var modelCost = row.Cost;
                try
                {
                    ModelPricingConfigurationValidator.Validate(
                        modelCost.PricingModel,
                        StructuredJson.SerializeObject(modelCost.PricingConfiguration));

                    // Check if a model cost with the same name already exists
                    var existingModelCost = await _modelCostRepository.GetByCostNameAsync(modelCost.CostName);

                    var associations = modelCost.ModelProviderTypeAssociationIds is { Count: > 0 } ids ? ids : null;
                    if (snapshot && associations is null)
                        throw new ArgumentException("A price snapshot needs at least one provider identifier.");

                    if (existingModelCost != null && snapshot)
                    {
                        ValidateBatchPrice(modelCost);
                        // Keep identity and scheduling outside the imported pricing snapshot.
                        var replacement = modelCost.ToEntity();
                        replacement.Id = existingModelCost.Id;
                        replacement.CreatedAt = existingModelCost.CreatedAt;
                        replacement.EffectiveDate = existingModelCost.EffectiveDate;
                        replacement.ExpiryDate = existingModelCost.ExpiryDate;
                        await SavePriceAsync(existingModelCost, replacement, associations, ["ImportUpdated"]);
                    }
                    else if (existingModelCost != null)
                    {
                        // Older WebAdmin rows have assignments but no formula. Admin's separate
                        // CSV/JSON file formats include the formula and omit assignments.
                        if (associations is not null && modelCost.PricingModel == PricingModel.Standard &&
                            existingModelCost.PricingModel != PricingModel.Standard)
                            throw new ArgumentException("Use a complete price snapshot or the pricing editor to change the pricing model.");
                        ValidateBatchPrice(modelCost.SupportsBatchProcessing,
                            row.HasMultiplier ? modelCost.BatchProcessingMultiplier : modelCost.BatchProcessingMultiplier ?? existingModelCost.BatchProcessingMultiplier,
                            modelCost.PricingModel, existingModelCost.ModelType, modelCost.InputCostPerMillionTokens, modelCost.OutputCostPerMillionTokens,
                            row.HasCacheRead ? modelCost.CachedInputCostPerMillionTokens : modelCost.CachedInputCostPerMillionTokens ?? existingModelCost.CachedInputCostPerMillionTokens,
                            row.HasCacheWrite ? modelCost.CachedInputWriteCostPerMillionTokens : modelCost.CachedInputWriteCostPerMillionTokens ?? existingModelCost.CachedInputWriteCostPerMillionTokens,
                            row.HasReasoning ? modelCost.ReasoningCostPerMillionTokens : modelCost.ReasoningCostPerMillionTokens ?? existingModelCost.ReasoningCostPerMillionTokens);
                        // Update existing model cost
                        var updateDto = new UpdateModelCostDto
                        {
                            CostName = modelCost.CostName,
                            PricingModel = modelCost.PricingModel,
                            PricingConfiguration = modelCost.PricingConfiguration,
                            InputCostPerMillionTokens = modelCost.InputCostPerMillionTokens,
                            OutputCostPerMillionTokens = modelCost.OutputCostPerMillionTokens,
                            ReasoningCostPerMillionTokens = modelCost.ReasoningCostPerMillionTokens,
                            EmbeddingCostPerMillionTokens = modelCost.EmbeddingCostPerMillionTokens,
                            BatchProcessingMultiplier = modelCost.BatchProcessingMultiplier,
                            SupportsBatchProcessing = modelCost.SupportsBatchProcessing,
                            CostPerSearchUnit = modelCost.CostPerSearchUnit,
                            CachedInputCostPerMillionTokens = modelCost.CachedInputCostPerMillionTokens,
                            CachedInputWriteCostPerMillionTokens = modelCost.CachedInputWriteCostPerMillionTokens
                        };

                        var original = existingModelCost.CopyScalarValues();
                        existingModelCost.UpdateFrom(updateDto);
                        if (row.HasMultiplier) existingModelCost.BatchProcessingMultiplier = modelCost.BatchProcessingMultiplier;
                        if (row.HasCacheRead) existingModelCost.CachedInputCostPerMillionTokens = modelCost.CachedInputCostPerMillionTokens;
                        if (row.HasCacheWrite) existingModelCost.CachedInputWriteCostPerMillionTokens = modelCost.CachedInputWriteCostPerMillionTokens;
                        if (row.HasReasoning) existingModelCost.ReasoningCostPerMillionTokens = modelCost.ReasoningCostPerMillionTokens;
                        await SavePriceAsync(original, existingModelCost, associations, ["ImportUpdated"]);
                    }
                    else
                    {
                        ValidateBatchPrice(modelCost);
                        await SavePriceAsync(null, modelCost.ToEntity(), associations, ["ImportCreated"]);
                    }

                    result.SuccessCount++;
                }
                catch (Exception ex)
                {
                    result.FailureCount++;
                    result.Errors.Add($"Failed to import model cost '{modelCost.CostName}': {ex.Message}");
                    _logger.LogWarning(ex,
                        "Error importing model cost with name '{CostName}'",
                        LoggingSanitizer.S(modelCost.CostName));
                    // Continue with next model cost
                }
            }

            _logger.LogInformation("Imported {Imported} model costs ({Failed} failed out of {Total})",
                result.SuccessCount, result.FailureCount, totalCount);
            return result;
        }

        /// <inheritdoc />
        public async Task<string> ExportModelCostsAsync(string format, int? providerId = null)
        {
            _logger.LogDebug("Exporting model costs as {Format}{ProviderFilter}",
                format ?? "json",
                providerId.HasValue ? $" for provider {providerId}" : "");

            IEnumerable<ModelCost> modelCosts;
            if (providerId != null)
            {
                modelCosts = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                    _modelCostRepository.GetByProviderPaginatedAsync, providerId.Value);
            }
            else
            {
                modelCosts = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                    _modelCostRepository.GetPaginatedAsync);
            }

            format = format?.ToLowerInvariant() ?? "json";

            return format switch
            {
                "json" => GenerateJsonExport(modelCosts.ToList()),
                "csv" => GenerateCsvExport(modelCosts.ToList()),
                _ => throw new ArgumentException($"Unsupported export format: {format}")
            };
        }

        /// <inheritdoc />
        public async Task<BulkImportResult> ImportModelCostsAsync(string data, string format)
        {
            var result = new BulkImportResult
            {
                SuccessCount = 0,
                FailureCount = 0,
                Errors = new List<string>()
            };

            try
            {
                format = format?.ToLowerInvariant() ?? "json";
                var modelCosts = format switch
                {
                    "json" => ParseJsonImport(data),
                    "csv" => ParseCsvImport(data),
                    _ => throw new ArgumentException($"Unsupported import format: {format}")
                };

                // Keep parsed file imports on the same write and event-publishing path as
                // DTO imports so Gateway model-cost caches are invalidated consistently.
                result = await ImportRowsAsync(modelCosts);
            }
            catch (Exception ex)
            {
                result.FailureCount++;
                result.Errors.Add($"Failed to parse import data: {ex.Message}");
                _logger.LogError(ex, "Failed to parse {Format} import data", format);
            }

            _logger.LogInformation("Model cost {Format} import completed: {Success} succeeded, {Failed} failed",
                format, result.SuccessCount, result.FailureCount);
            return result;
        }
    }
}
