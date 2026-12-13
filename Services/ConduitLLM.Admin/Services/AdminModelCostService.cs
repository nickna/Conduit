using System.Data.Common;

using ConduitLLM.Core.Extensions;
using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Utilities;

using ConduitLLM.Configuration.Messaging;

namespace ConduitLLM.Admin.Services
{
    /// <summary>
    /// Service implementation for managing model costs through the Admin API
    /// </summary>
    public partial class AdminModelCostService : EventPublishingServiceBase, IAdminModelCostService
    {
        private readonly IModelCostRepository _modelCostRepository;
        private readonly IRequestLogRepository _requestLogRepository;
        private readonly ILogger<AdminModelCostService> _logger;
        private readonly IModelCostChangeOutbox? _outbox;

        /// <summary>
        /// Initializes a new instance of the AdminModelCostService
        /// </summary>
        /// <param name="modelCostRepository">The model cost repository</param>
        /// <param name="requestLogRepository">The request log repository</param>
        /// <param name="eventBus">Optional event bus (null if not configured)</param>
        /// <param name="logger">The logger</param>
        /// <param name="outbox">Durable price invalidation for PostgreSQL messaging.</param>
        public AdminModelCostService(
            IModelCostRepository modelCostRepository,
            IRequestLogRepository requestLogRepository,
            ILogger<AdminModelCostService> logger,
            IEventBus? eventBus = null,
            IModelCostChangeOutbox? outbox = null)
            : base(eventBus, logger)
        {
            _modelCostRepository = modelCostRepository ?? throw new ArgumentNullException(nameof(modelCostRepository));
            _requestLogRepository = requestLogRepository ?? throw new ArgumentNullException(nameof(requestLogRepository));
            _outbox = outbox;
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        private static bool UsesNativeBatchPrices(bool enabled, PricingModel pricingModel, string modelType) =>
            enabled && pricingModel == PricingModel.Standard && ModelCost.IsChatPriceType(modelType);

        internal static void ValidateBatchPrice(bool enabled, decimal? multiplier, PricingModel pricingModel,
            string modelType, decimal input, decimal output, decimal? cached, decimal? write, decimal? reasoning)
        {
            if (multiplier is { } value && (value <= 0 || value >= 1 || decimal.Round(value, 4) != value))
                throw new ArgumentException("Batch multiplier must be greater than zero and less than one with at most four decimal places.");
            // Older non-chat cost records can carry batch metadata. They remain importable
            // and editable but cannot be selected by the native chat batch resolver.
            static bool Storable(decimal? n) => n is null || n >= 0m && n < 100_000_000m && decimal.Round(n.Value, 10) == n;
            if (UsesNativeBatchPrices(enabled, pricingModel, modelType) &&
                (input <= 0 || output <= 0 || !Storable(input) || !Storable(output) || !Storable(cached) || !Storable(write) || !Storable(reasoning)))
                throw new ArgumentException("Native chat batches require positive input and output rates. All token rates must be nonnegative, below 100000000 and have at most ten decimal places.");
        }

        private static void ValidateBatchPrice(CreateModelCostDto dto) =>
            ValidateBatchPrice(dto.SupportsBatchProcessing, dto.BatchProcessingMultiplier, dto.PricingModel, dto.ModelType,
                dto.InputCostPerMillionTokens, dto.OutputCostPerMillionTokens, dto.CachedInputCostPerMillionTokens,
                dto.CachedInputWriteCostPerMillionTokens, dto.ReasoningCostPerMillionTokens);

        /// <inheritdoc />
        public async Task<ModelCostDto> CreateModelCostAsync(CreateModelCostDto modelCost)
        {
            if (modelCost == null)
            {
                throw new ArgumentNullException(nameof(modelCost));
            }

            ValidateBatchPrice(modelCost);
            ModelPricingConfigurationValidator.Validate(
                modelCost.PricingModel,
                StructuredJson.SerializeObject(modelCost.PricingConfiguration));

            // Check if a model cost with the same name already exists
            var existingModelCost = await _modelCostRepository.GetByCostNameAsync(modelCost.CostName);
            if (existingModelCost != null)
            {
                throw new InvalidOperationException($"A model cost with name '{modelCost.CostName}' already exists");
            }

            var id = await SavePriceAsync(null, modelCost.ToEntity(), modelCost.ModelProviderTypeAssociationIds, ["Created"]);

            // Get the created model cost with mappings
            var createdModelCost = ConduitLLM.Core.Utilities.ReadBackGuard.RequireCreated(
                await _modelCostRepository.GetByIdAsync(id),
                "model cost",
                id);

            _logger.LogInformation("Created model cost with name '{CostName}'", LoggingSanitizer.S(modelCost.CostName));
            return createdModelCost.ToDto();
        }

        /// <inheritdoc />
        public async Task<bool> DeleteModelCostAsync(int id)
        {
            var original = await _modelCostRepository.GetByIdAsync(id);
            if (original is null)
            {
                _logger.LogWarning("Model cost with ID {Id} not found for deletion", id);
                return false;
            }

            await SavePriceAsync(original, null, null, ["Deleted"]);
            _logger.LogInformation("Deleted model cost with ID {Id}", id);
            return true;
        }

        /// <inheritdoc />
        public async Task<IEnumerable<ModelCostDto>> GetAllModelCostsAsync()
        {
            var modelCosts = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _modelCostRepository.GetPaginatedAsync);
            return modelCosts.Select(mc => mc.ToDto()).ToList();
        }

        /// <inheritdoc />
        public async Task<ModelCostDto?> GetModelCostByIdAsync(int id)
        {
            var modelCost = await _modelCostRepository.GetByIdAsync(id);
            return modelCost?.ToDto();
        }

        /// <inheritdoc />
        public async Task<ModelCostDto?> GetModelCostByCostNameAsync(string costName)
        {
            if (string.IsNullOrWhiteSpace(costName))
            {
                throw new ArgumentException("Cost name cannot be null or empty", nameof(costName));
            }

            var modelCost = await _modelCostRepository.GetByCostNameAsync(costName);
            return modelCost?.ToDto();
        }

        /// <inheritdoc />
        public async Task<IEnumerable<ModelCostOverviewDto>> GetModelCostOverviewAsync(DateTime startDate, DateTime endDate)
        {
            if (startDate > endDate)
            {
                throw new ArgumentException("Start date cannot be after end date", nameof(startDate));
            }

            // Use database-level aggregation instead of loading all logs into memory
            var modelAggregations = await _requestLogRepository.GetAggregatedByModelAsync(startDate, endDate);
            if (modelAggregations.Count == 0)
            {
                return Enumerable.Empty<ModelCostOverviewDto>();
            }

            return modelAggregations
                .Where(m => !string.IsNullOrEmpty(m.ModelName))
                .Select(m => new ModelCostOverviewDto
                {
                    Model = m.ModelName,
                    RequestCount = m.RequestCount,
                    TotalCost = m.TotalCost,
                    InputTokens = (int)Math.Min(m.InputTokens, int.MaxValue),
                    OutputTokens = (int)Math.Min(m.OutputTokens, int.MaxValue)
                })
                .ToList();
        }

        /// <inheritdoc />
        public async Task<IEnumerable<ModelCostDto>> GetModelCostsByProviderAsync(int providerId)
        {
            var modelCosts = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _modelCostRepository.GetByProviderPaginatedAsync, providerId);
            return modelCosts.Select(mc => mc.ToDto()).ToList();
        }

        /// <inheritdoc />
        public async Task<ModelCostDto?> UpdateModelCostAsync(int id, UpdateModelCostDto modelCost)
        {
            if (modelCost == null)
            {
                throw new ArgumentNullException(nameof(modelCost));
            }

            // Get existing model cost
            var existingModelCost = await _modelCostRepository.GetByIdAsync(id);
            if (existingModelCost == null)
            {
                _logger.LogWarning("Model cost with ID {Id} not found",
            id);
                return null;
            }

            JsonMergePatchState.TryGetPatchedProperty(
                modelCost,
                nameof(modelCost.PricingModel),
                existingModelCost.PricingModel,
                out var effectivePricingModel);
            JsonMergePatchState.TryGetPatchedProperty(
                modelCost,
                nameof(modelCost.PricingConfiguration),
                StructuredJson.ParseObject(existingModelCost.PricingConfiguration),
                out Dictionary<string, System.Text.Json.JsonElement>? effectivePricingConfigurationObject);
            var effectivePricingConfiguration =
                StructuredJson.SerializeObject(effectivePricingConfigurationObject);
            ModelPricingConfigurationValidator.Validate(
                effectivePricingModel,
                effectivePricingConfiguration);

            // Check if the cost name is being changed and a model cost with the new name already exists
            JsonMergePatchState.TryGetPatchedProperty(
                modelCost,
                nameof(modelCost.CostName),
                existingModelCost.CostName,
                out var effectiveCostName);
            if (string.IsNullOrWhiteSpace(effectiveCostName))
            {
                throw new InvalidOperationException("costName cannot be null or empty.");
            }
            JsonMergePatchState.TryGetPatchedProperty(
                modelCost,
                nameof(modelCost.ModelType),
                existingModelCost.ModelType,
                out var effectiveModelType);
            if (string.IsNullOrWhiteSpace(effectiveModelType))
            {
                throw new InvalidOperationException("modelType cannot be null or empty.");
            }
            if (existingModelCost.CostName != effectiveCostName)
            {
                var nameExists = await _modelCostRepository.GetByCostNameAsync(effectiveCostName);
                if (nameExists != null && nameExists.Id != id)
                {
                    throw new InvalidOperationException($"Another model cost with name '{effectiveCostName}' already exists");
                }
            }

            T Effective<T>(string property, T current)
            {
                JsonMergePatchState.TryGetPatchedProperty(modelCost, property, current, out var value);
                return value;
            }
            var batchEnabled = Effective(nameof(modelCost.SupportsBatchProcessing), existingModelCost.SupportsBatchProcessing);
            var multiplier = Effective(nameof(modelCost.BatchProcessingMultiplier), existingModelCost.BatchProcessingMultiplier);
            // Older Admin versions accepted unused overrides outside the native range.
            // Allow unrelated edits to a record that remains ineligible without changing that stored value.
            var validateOverride = JsonMergePatchState.IsDefined(modelCost, nameof(modelCost.BatchProcessingMultiplier)) ||
                UsesNativeBatchPrices(existingModelCost.SupportsBatchProcessing, existingModelCost.PricingModel, existingModelCost.ModelType) ||
                UsesNativeBatchPrices(batchEnabled, effectivePricingModel, effectiveModelType);
            ValidateBatchPrice(batchEnabled, validateOverride ? multiplier : null,
                effectivePricingModel, effectiveModelType,
                Effective(nameof(modelCost.InputCostPerMillionTokens), existingModelCost.InputCostPerMillionTokens),
                Effective(nameof(modelCost.OutputCostPerMillionTokens), existingModelCost.OutputCostPerMillionTokens),
                Effective(nameof(modelCost.CachedInputCostPerMillionTokens), existingModelCost.CachedInputCostPerMillionTokens),
                Effective(nameof(modelCost.CachedInputWriteCostPerMillionTokens), existingModelCost.CachedInputWriteCostPerMillionTokens),
                Effective(nameof(modelCost.ReasoningCostPerMillionTokens), existingModelCost.ReasoningCostPerMillionTokens));

            var original = existingModelCost.CopyScalarValues();
            var changedProperties = new List<string>();
            ApplyPatch(modelCost, nameof(modelCost.CostName), existingModelCost.CostName,
                value => existingModelCost.CostName = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.PricingModel), existingModelCost.PricingModel,
                value => existingModelCost.PricingModel = value, changedProperties);
            if (JsonMergePatchState.IsDefined(modelCost, nameof(modelCost.PricingConfiguration)))
            {
                SetPatchedValue(
                    nameof(modelCost.PricingConfiguration),
                    existingModelCost.PricingConfiguration,
                    effectivePricingConfiguration,
                    value => existingModelCost.PricingConfiguration = value,
                    changedProperties);
            }
            ApplyPatch(modelCost, nameof(modelCost.ModelType), existingModelCost.ModelType,
                value => existingModelCost.ModelType = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.IsActive), existingModelCost.IsActive,
                value => existingModelCost.IsActive = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.Priority), existingModelCost.Priority,
                value => existingModelCost.Priority = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.Description), existingModelCost.Description,
                value => existingModelCost.Description = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.InputCostPerMillionTokens), existingModelCost.InputCostPerMillionTokens,
                value => existingModelCost.InputCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.OutputCostPerMillionTokens), existingModelCost.OutputCostPerMillionTokens,
                value => existingModelCost.OutputCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.ReasoningCostPerMillionTokens), existingModelCost.ReasoningCostPerMillionTokens,
                value => existingModelCost.ReasoningCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.EmbeddingCostPerMillionTokens), existingModelCost.EmbeddingCostPerMillionTokens,
                value => existingModelCost.EmbeddingCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.BatchProcessingMultiplier), existingModelCost.BatchProcessingMultiplier,
                value => existingModelCost.BatchProcessingMultiplier = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.SupportsBatchProcessing), existingModelCost.SupportsBatchProcessing,
                value => existingModelCost.SupportsBatchProcessing = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.CachedInputCostPerMillionTokens), existingModelCost.CachedInputCostPerMillionTokens,
                value => existingModelCost.CachedInputCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.CachedInputWriteCostPerMillionTokens), existingModelCost.CachedInputWriteCostPerMillionTokens,
                value => existingModelCost.CachedInputWriteCostPerMillionTokens = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.CostPerSearchUnit), existingModelCost.CostPerSearchUnit,
                value => existingModelCost.CostPerSearchUnit = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.AudioCostPerMinute), existingModelCost.AudioCostPerMinute,
                value => existingModelCost.AudioCostPerMinute = value, changedProperties);
            ApplyPatch(modelCost, nameof(modelCost.AudioCostPerThousandCharacters), existingModelCost.AudioCostPerThousandCharacters,
                value => existingModelCost.AudioCostPerThousandCharacters = value, changedProperties);
            var associationIds = JsonMergePatchState.IsDefined(modelCost, nameof(modelCost.ModelProviderTypeAssociationIds))
                ? modelCost.ModelProviderTypeAssociationIds ?? []
                : null;
            await SavePriceAsync(original, existingModelCost, associationIds, changedProperties);
            _logger.LogInformation("Updated model cost with ID {Id}", id);
            return await GetModelCostByIdAsync(id);
        }

        private async Task<int> SavePriceAsync(ModelCost? original, ModelCost? replacement,
            IReadOnlyCollection<int>? associationIds, IReadOnlyCollection<string> properties)
        {
            var changeType = original is null ? "Created" : replacement is null ? "Deleted" : "Updated";
            ModelCostChanged? Change(int id, bool linksChanged) =>
                properties.Count == 0 && !linksChanged ? null : new ModelCostChanged
                {
                    ModelCostId = id,
                    CostName = (replacement ?? original!).CostName,
                    ChangeType = changeType,
                    ChangedProperties = linksChanged && original is not null
                        ? [.. properties, nameof(ModelCost.ModelProviderTypeAssociations)]
                        : [.. properties],
                    CorrelationId = Guid.NewGuid().ToString()
                };

            Func<Task>? dispatch = null;
            async Task EnlistAsync(DbTransaction transaction, int id, bool linksChanged)
            {
                if (Change(id, linksChanged) is { } change)
                    dispatch = await _outbox!.EnlistAsync(transaction, change);
            }

            var saved = await _modelCostRepository.SaveWithAssociationsAsync(
                original, replacement, associationIds, _outbox is null ? null : EnlistAsync);
            if (dispatch is not null)
            {
                try { await dispatch(); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Immediate invalidation failed for price {Id}. The durable outbox will retry.", saved.Id);
                }
            }
            else if (_outbox is null && Change(saved.Id, saved.AssociationsChanged) is { } change)
            {
                // Local in-memory messaging (dev/CI) has no persistent transport.
                await PublishEventAsync(change, "SaveModelCost");
            }
            return saved.Id;
        }

        private static void ApplyPatch<T>(
            UpdateModelCostDto request,
            string propertyName,
            T currentValue,
            Action<T> setter,
            List<string> changedProperties)
        {
            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    propertyName,
                    currentValue,
                    out T patchedValue))
            {
                SetPatchedValue(propertyName, currentValue, patchedValue, setter, changedProperties);
            }
        }

        private static void SetPatchedValue<T>(
            string propertyName,
            T currentValue,
            T patchedValue,
            Action<T> setter,
            List<string> changedProperties)
        {
            if (!EqualityComparer<T>.Default.Equals(currentValue, patchedValue))
            {
                changedProperties.Add(propertyName);
            }
            setter(patchedValue);
        }

    }
}
