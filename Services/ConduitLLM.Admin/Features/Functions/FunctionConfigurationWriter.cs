using System.Text.Json;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Utilities;

namespace ConduitLLM.Admin.Services;

/// <summary>Persists function configuration changes and reports the resulting discovery invalidation.</summary>
public sealed class FunctionConfigurationWriter(
    IFunctionConfigurationRepository repository,
    IEventPublisher publisher,
    IHttpContextAccessor http,
    ILogger<FunctionConfigurationWriter> logger)
{
    private enum Change { Created, Updated, Deleted }

    public async Task<FunctionConfiguration?> CreateAsync(CreateFunctionConfigurationRequest request)
    {
        var configuration = new FunctionConfiguration
        {
            ProviderType = request.ProviderType,
            ConfigurationName = request.ConfigurationName,
            Purpose = request.Purpose,
            DefaultExecutionMode = request.DefaultExecutionMode,
            BaseUrl = request.BaseUrl,
            IsEnabled = request.IsEnabled,
            CacheTtlMinutes = request.CacheTtlMinutes,
            TimeoutSeconds = request.TimeoutSeconds,
            MaxRetries = request.MaxRetries,
            ProviderSettings = StructuredJson.SerializeObject(request.ProviderSettings),
            ParameterSchema = StructuredJson.SerializeObject(request.ParameterSchema),
            Description = request.Description
        };
        var id = await repository.CreateAsync(configuration);
        var created = await repository.GetByIdAsync(id);
        if (created != null)
            RecordChange(created, Change.Created);
        return created;
    }

    public async Task<FunctionConfiguration?> UpdateAsync(
        FunctionConfiguration existing, MergePatch<UpdateFunctionConfigurationRequest> patch)
    {
        var changed = ApplyPatch(existing, patch);
        await repository.UpdateAsync(existing);
        var updated = await repository.GetByIdAsync(existing.Id);
        if (updated != null)
            RecordChange(updated, Change.Updated, changed);
        return updated;
    }

    public async Task<bool> DeleteAsync(FunctionConfiguration configuration)
    {
        if (!await repository.DeleteAsync(configuration.Id))
            return false;
        RecordChange(configuration, Change.Deleted);
        return true;
    }

    private void RecordChange(FunctionConfiguration configuration, Change change, string[]? changed = null)
    {
        var operation = change switch
        {
            Change.Created => "create",
            Change.Updated => "update",
            Change.Deleted => "delete",
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
        var changeType = change.ToString();
        changed ??= [changeType];
        var detail = change == Change.Updated
            ? (changed.Length > 0 ? $"Changed: {string.Join(", ", changed)}" : null)
            : $"Name: {LoggingSanitizer.S(configuration.ConfigurationName)}";
        AdminAudit.Log(http.HttpContext!, logger, changeType, "FunctionConfiguration", configuration.Id, detail);
        AdminOperationsMetricsService.RecordConfigurationChange("functionconfiguration", operation);

        // A no-op patch is still audited, but should not invalidate the discovery caches.
        if (changed.Length == 0) return;

        publisher.PublishFireAndForget(new FunctionConfigurationChanged
        {
            FunctionConfigurationId = configuration.Id,
            ConfigurationName = configuration.ConfigurationName,
            ProviderType = configuration.ProviderType.ToString(),
            Purpose = configuration.Purpose.ToString(),
            ChangeType = changeType,
            ChangedProperties = changed,
            IsEnabledChanged = changed.Contains(nameof(configuration.IsEnabled)),
            CacheTtlChanged = changed.Contains(nameof(configuration.CacheTtlMinutes)),
            CorrelationId = Guid.NewGuid().ToString()
        }, $"{operation} function configuration", change == Change.Updated
            ? new { ConfigName = configuration.ConfigurationName, ConfigId = configuration.Id, ChangedProps = string.Join(", ", changed) }
            : new { ConfigName = configuration.ConfigurationName, ConfigId = configuration.Id });
    }

    private static string[] ApplyPatch(FunctionConfiguration existing, MergePatch<UpdateFunctionConfigurationRequest> patch)
    {
        var changed = new List<string>();

        void Field<T>(string property, T current, Action<T> set)
        {
            if (patch.TryGetPatchedProperty(property, current, out var value) &&
                !EqualityComparer<T>.Default.Equals(value, current))
            {
                set(value);
                changed.Add(property);
            }
        }

        void JsonField(string property, string? current, Action<string?> set)
        {
            if (!patch.TryGetPatchedProperty(property, StructuredJson.ParseObject(current),
                    out Dictionary<string, JsonElement>? value))
                return;

            var serialized = StructuredJson.SerializeObject(value);
            if (serialized != current)
            {
                set(serialized);
                changed.Add(property);
            }
        }

        Field(nameof(existing.ConfigurationName), existing.ConfigurationName, value =>
            existing.ConfigurationName = value ?? throw new InvalidOperationException("configurationName cannot be null."));
        Field(nameof(existing.Purpose), existing.Purpose, value => existing.Purpose = value);
        Field(nameof(existing.DefaultExecutionMode), existing.DefaultExecutionMode, value => existing.DefaultExecutionMode = value);
        Field(nameof(existing.BaseUrl), existing.BaseUrl, value => existing.BaseUrl = value);
        Field(nameof(existing.IsEnabled), existing.IsEnabled, value => existing.IsEnabled = value);
        Field(nameof(existing.CacheTtlMinutes), existing.CacheTtlMinutes, value => existing.CacheTtlMinutes = value);
        Field(nameof(existing.TimeoutSeconds), existing.TimeoutSeconds, value => existing.TimeoutSeconds = value);
        Field(nameof(existing.MaxRetries), existing.MaxRetries, value => existing.MaxRetries = value);
        JsonField(nameof(existing.ProviderSettings), existing.ProviderSettings, value => existing.ProviderSettings = value);
        JsonField(nameof(existing.ParameterSchema), existing.ParameterSchema, value => existing.ParameterSchema = value);
        Field(nameof(existing.Description), existing.Description, value => existing.Description = value);
        existing.UpdatedAt = DateTime.UtcNow;
        return changed.ToArray();
    }
}
