using ConduitLLM.Admin.Extensions;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Services;

namespace ConduitLLM.Admin.Services
{
    /// <summary>
    /// Service for managing global settings through the Admin API
    /// </summary>
    public class AdminGlobalSettingService : EventPublishingServiceBase, IAdminGlobalSettingService
    {
        private readonly IGlobalSettingRepository _globalSettingRepository;
        private readonly ILogger<AdminGlobalSettingService> _logger;
        private readonly IGlobalSettingsCacheService? _cache;

        /// <summary>
        /// Initializes a new instance of the AdminGlobalSettingService
        /// </summary>
        /// <param name="globalSettingRepository">The global setting repository</param>
        /// <param name="eventBus">Optional event bus (null if not configured)</param>
        /// <param name="logger">The logger</param>
        /// <param name="cache">Reload fallback if the event bus is unavailable.</param>
        public AdminGlobalSettingService(
            IGlobalSettingRepository globalSettingRepository,
            ILogger<AdminGlobalSettingService> logger,
            IEventBus? eventBus = null,
            IGlobalSettingsCacheService? cache = null)
            : base(eventBus, logger)
        {
            _cache = cache;
            _globalSettingRepository = globalSettingRepository ?? throw new ArgumentNullException(nameof(globalSettingRepository));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            // Log event publishing configuration status
            LogEventPublishingConfiguration(nameof(AdminGlobalSettingService));
        }

        /// <inheritdoc />
        public async Task<RoutingDefaultsDto> GetRoutingDefaultsAsync(CancellationToken cancellationToken)
        {
            // One query prevents reading the policy and switch on opposite sides of a commit.
            var snapshot = await _globalSettingRepository.GetValuesByKeysAsync(
                [RoutingDefaultsDto.DefaultsKey, RoutingDefaultsDto.SwitchKey], cancellationToken);
            var json = snapshot.GetValueOrDefault(RoutingDefaultsDto.DefaultsKey);
            var enabled = snapshot.GetValueOrDefault(RoutingDefaultsDto.SwitchKey);
            var defaults = RoutingDefaultsDto.Read(json, enabled, out var error);
            if (error is not null)
                _logger.LogWarning("Invalid Routing.Defaults configuration, using built-in defaults. {Error}", error);
            return defaults;
        }

        /// <inheritdoc />
        public async Task UpdateRoutingDefaultsAsync(RoutingDefaultsDto defaults, CancellationToken cancellationToken)
        {
            if (defaults.ValidationError() is { } error)
                throw new ArgumentException(error, nameof(defaults));

            await UpsertSettingsAsync(
            [
                new(RoutingDefaultsDto.DefaultsKey, defaults.SerializePolicy(), "Default provider-aware chat routing policy"),
                new(RoutingDefaultsDto.SwitchKey, defaults.ChatRoutingEnabled.ToString(), "Emergency provider-aware chat routing switch")
            ], cancellationToken);
        }

        /// <inheritdoc />
        public async Task<IEnumerable<GlobalSettingDto>> GetAllSettingsAsync()
        {
            _logger.LogDebug("Getting all global settings");

            var settings = await _globalSettingRepository.ListAsync();
            return settings
                .Where(setting => !setting.Key.Equals(
                    GlobalSettingDefinitionRegistry.ProtectedWebAdminKey,
                    StringComparison.Ordinal))
                .Select(s => s.ToDto())
                .ToList();
        }

        /// <inheritdoc />
        public async Task<GlobalSettingDto?> GetSettingByIdAsync(int id)
        {
            _logger.LogDebug("Getting global setting with ID: {Id}", id);

            var setting = await _globalSettingRepository.GetByIdAsync(id);
            return setting?.ToDto();
        }

        /// <inheritdoc />
        public async Task<GlobalSettingDto?> GetSettingByKeyAsync(string key)
        {
            _logger.LogDebug("Getting global setting with key: {Key}", LoggingSanitizer.S(key));

            var setting = await _globalSettingRepository.GetByKeyAsync(key);
            return setting?.ToDto();
        }

        /// <inheritdoc />
        public async Task<GlobalSettingDto> CreateSettingAsync(CreateGlobalSettingDto setting)
        {
            _logger.LogDebug("Creating new global setting with key: {Key}", LoggingSanitizer.S(setting.Key));

            if (setting.Key.Equals(
                GlobalSettingDefinitionRegistry.ProtectedWebAdminKey,
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "WebAdmin_VirtualKey can only be managed through the explicit by-key bootstrap API.");
            }

            // Check if a setting with the same key already exists
            var existingSetting = await _globalSettingRepository.GetByKeyAsync(setting.Key);
            if (existingSetting != null)
            {
                throw new InvalidOperationException($"A global setting with key '{setting.Key}' already exists");
            }

            await ValidateValueAsync(setting.Key, setting.Value);

            // Convert to entity
            var entity = setting.ToEntity();

            // Save to database
            var id = await _globalSettingRepository.CreateAsync(entity);

            // Get the created setting
            var createdSetting = ConduitLLM.Core.Utilities.ReadBackGuard.RequireCreated(
                await _globalSettingRepository.GetByIdAsync(id),
                "global setting",
                id);

            await NotifyUpsertAsync(new GlobalSettingChange(createdSetting.Id, createdSetting.Key, true));

            return createdSetting.ToDto();
        }

        /// <inheritdoc />
        public Task<bool> UpdateSettingAsync(int id, UpdateGlobalSettingDto setting) =>
            PatchSettingAsync(id, MergePatch<UpdateGlobalSettingDto>.FromValue(setting));

        public async Task<bool> PatchSettingAsync(int id, MergePatch<UpdateGlobalSettingDto> patch)
        {
            _logger.LogDebug("Updating global setting with ID: {Id}", id);

            // Get the existing setting
            var existingSetting = await _globalSettingRepository.GetByIdAsync(id);
            if (existingSetting == null)
            {
                _logger.LogWarning("Global setting with ID {Id} not found", id);
                return false;
            }

            if (existingSetting.Key.Equals(
                GlobalSettingDefinitionRegistry.ProtectedWebAdminKey,
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "WebAdmin_VirtualKey can only be managed through the explicit by-key bootstrap API.");
            }

            var setting = patch.Value;
            var valueDefined = patch.IsDefined(nameof(setting.Value));
            var descriptionDefined = patch.IsDefined(nameof(setting.Description));
            if (valueDefined && setting.Value is null)
            {
                throw new InvalidOperationException("Global setting value cannot be null.");
            }
            if (valueDefined)
            {
                await ValidateValueAsync(existingSetting.Key, setting.Value!);
            }

            // Track changed properties for event publishing
            var changedProperties = new List<string>();
            var originalKey = existingSetting.Key;

            // Check what properties will change
            if (valueDefined && existingSetting.Value != setting.Value)
            {
                changedProperties.Add(nameof(existingSetting.Value));
            }

            if (descriptionDefined && existingSetting.Description != setting.Description)
            {
                changedProperties.Add(nameof(existingSetting.Description));
            }

            // Only proceed if there are actual changes
            if (!changedProperties.Any())
            {
                _logger.LogDebug("No changes detected for global setting {Id} - skipping update", id);
                return true;
            }

            // Update the entity
            if (valueDefined)
                existingSetting.Value = setting.Value!;
            if (descriptionDefined)
                existingSetting.Description = setting.Description;
            existingSetting.UpdatedAt = DateTime.UtcNow;

            // Save changes
            var result = await _globalSettingRepository.UpdateAsync(existingSetting);

            if (result)
            {
                await NotifyChangeAsync(existingSetting.Id, originalKey, "Updated", changedProperties.ToArray());
            }

            return result;
        }

        public Task<bool> UpdateSettingAsync(UpdateGlobalSettingDto setting) =>
            UpdateSettingAsync(setting.Id, setting);

        /// <inheritdoc />
        public async Task<bool> UpdateSettingByKeyAsync(UpdateGlobalSettingByKeyDto setting)
        {
            _logger.LogDebug("Updating global setting with key: {Key}", LoggingSanitizer.S(setting.Key));

            await ValidateValueAsync(setting.Key, setting.Value);
            await UpsertSettingsAsync([new(setting.Key, setting.Value, setting.Description)], CancellationToken.None);
            return true;
        }

        /// <inheritdoc />
        public async Task<bool> DeleteSettingAsync(int id)
        {
            _logger.LogDebug("Deleting global setting with ID: {Id}", id);

            // Get the setting before deleting for event publishing
            var setting = await _globalSettingRepository.GetByIdAsync(id);
            if (setting == null)
            {
                _logger.LogWarning("Global setting with ID {Id} not found", id);
                return false;
            }

            if (setting.Key.Equals(
                GlobalSettingDefinitionRegistry.ProtectedWebAdminKey,
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "WebAdmin_VirtualKey can only be managed through the explicit by-key bootstrap API.");
            }

            var result = await _globalSettingRepository.DeleteAsync(id);

            if (result)
            {
                await NotifyChangeAsync(setting.Id, setting.Key, "Deleted", ["Deleted"]);
            }

            return result;
        }

        /// <inheritdoc />
        public async Task<bool> DeleteSettingByKeyAsync(string key)
        {
            _logger.LogDebug("Deleting global setting with key: {Key}", LoggingSanitizer.S(key));

            if (key.Equals(
                GlobalSettingDefinitionRegistry.ProtectedWebAdminKey,
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "WebAdmin_VirtualKey cannot be deleted through global settings APIs.");
            }

            // Get the setting before deleting for event publishing
            var setting = await _globalSettingRepository.GetByKeyAsync(key);
            if (setting == null)
            {
                _logger.LogWarning("Global setting with key {Key} not found", LoggingSanitizer.S(key));
                return false;
            }

            var result = await _globalSettingRepository.DeleteByKeyAsync(key);

            if (result)
            {
                await NotifyChangeAsync(setting.Id, setting.Key, "Deleted", ["Deleted"]);
            }

            return result;
        }

        private async Task UpsertSettingsAsync(IReadOnlyList<GlobalSettingWrite> settings, CancellationToken cancellationToken)
        {
            // Use the committed IDs, independent of read-replica lag.
            var changes = await _globalSettingRepository.UpsertManyAsync(settings, cancellationToken);
            if (changes.Count != settings.Count)
                throw new InvalidOperationException("The settings repository did not confirm every requested write.");

            var correlationId = Guid.NewGuid().ToString();
            Guid? commitId = changes.Count > 1 ? Guid.NewGuid() : null;
            foreach (var change in changes)
                await NotifyUpsertAsync(change, correlationId, commitId);
        }

        private Task NotifyUpsertAsync(GlobalSettingChange change, string? correlationId = null, Guid? commitId = null) =>
            NotifyChangeAsync(change.Id, change.Key, change.Created ? "Created" : "Updated",
                change.Created ? ["Created"] : ["Value", "Description"], correlationId, commitId);

        private async Task NotifyChangeAsync(int id, string key, string changeType, string[] properties,
            string? correlationId = null, Guid? commitId = null)
        {
            var message = new GlobalSettingChanged
            {
                SettingId = id,
                SettingKey = key,
                ChangeType = changeType,
                ChangedProperties = properties,
                CommitId = commitId,
                CorrelationId = correlationId ?? Guid.NewGuid().ToString()
            };

            if (!await TryPublishEventAsync(message, "notify global setting change") && _cache is not null)
                await _cache.PublishReloadAsync(message.ReloadRequestId);
        }

        private async Task ValidateValueAsync(string key, string value)
        {
            GlobalSettingDefinitionRegistry.ValidateValue(key, value);

            if (key is not ("Agentic.MinIterations" or "Agentic.MaxIterations"))
            {
                return;
            }

            var otherKey = key == "Agentic.MinIterations"
                ? "Agentic.MaxIterations"
                : "Agentic.MinIterations";
            var other = await _globalSettingRepository.GetByKeyAsync(otherKey);
            var otherDefault = otherKey == "Agentic.MaxIterations" ? 5 : 1;
            var otherValue = int.TryParse(other?.Value, out var parsedOther)
                ? parsedOther
                : otherDefault;
            var candidate = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            var minimum = key == "Agentic.MinIterations" ? candidate : otherValue;
            var maximum = key == "Agentic.MaxIterations" ? candidate : otherValue;

            if (minimum > maximum)
            {
                throw new ArgumentException(
                    "Agentic.MinIterations cannot be greater than Agentic.MaxIterations.",
                    nameof(value));
            }
        }
    }
}
