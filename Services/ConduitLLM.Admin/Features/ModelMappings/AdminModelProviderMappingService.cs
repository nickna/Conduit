using ConduitLLM.Core.Extensions;
using System.Text.Json;
using System.Text.Json.Nodes;

using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Utilities;
using Microsoft.EntityFrameworkCore;

using ConduitLLM.Configuration.Messaging;
namespace ConduitLLM.Admin.Services;

/// <summary>
/// Service for managing model provider mappings through the Admin API
/// </summary>
public class AdminModelProviderMappingService : EventPublishingServiceBase, IAdminModelProviderMappingService
{
    private const string AliasProviderIndex = "IX_ModelProviderMappings_ModelAlias_ProviderId";
    private readonly IModelProviderMappingRepository _mappingRepository;
    private readonly IProviderRepository _providerRepository;
    private readonly IModelRepository _modelRepository;
    private readonly ILogger<AdminModelProviderMappingService> _logger;

    /// <summary>
    /// Initializes a new instance of the AdminModelProviderMappingService class
    /// </summary>
    /// <param name="mappingRepository">The model provider mapping repository</param>
    /// <param name="providerRepository">The provider repository</param>
    /// <param name="modelRepository">The model repository</param>
    /// <param name="eventBus">Optional event bus (null if not configured)</param>
    /// <param name="logger">The logger</param>
    public AdminModelProviderMappingService(
        IModelProviderMappingRepository mappingRepository,
        IProviderRepository providerRepository,
        IModelRepository modelRepository,
        ILogger<AdminModelProviderMappingService> logger,
        IEventBus? eventBus = null)
        : base(eventBus, logger)
    {
        _mappingRepository = mappingRepository ?? throw new ArgumentNullException(nameof(mappingRepository));
        _providerRepository = providerRepository ?? throw new ArgumentNullException(nameof(providerRepository));
        _modelRepository = modelRepository ?? throw new ArgumentNullException(nameof(modelRepository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        
        LogEventPublishingConfiguration(nameof(AdminModelProviderMappingService));
    }

    /// <inheritdoc />
    public async Task<IEnumerable<ModelProviderMapping>> GetAllMappingsAsync()
    {
        _logger.LogDebug("Getting all model provider mappings");
        return await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
            _mappingRepository.GetPaginatedAsync);
    }

    /// <inheritdoc />
    public async Task<ModelProviderMapping?> GetMappingByIdAsync(int id)
    {
        _logger.LogDebug("Getting model provider mapping with ID: {Id}", id);
        return await _mappingRepository.GetByIdAsync(id);
    }

    /// <inheritdoc />
    public async Task<ModelProviderMapping?> GetMappingByModelIdAsync(int modelId)
    {
        _logger.LogDebug("Getting model provider mapping for model ID: {ModelId}", modelId);
        var mappings = await _mappingRepository.GetByModelIdAsync(modelId);
        return mappings.FirstOrDefault();
    }

    /// <inheritdoc />
    public async Task<IEnumerable<ModelProviderMapping>> GetMappingsByModelIdAsync(int modelId)
    {
        _logger.LogDebug("Getting all model provider mappings for model ID: {ModelId}", modelId);
        return await _mappingRepository.GetByModelIdAsync(modelId);
    }

    /// <inheritdoc />
    public async Task<ModelMappingWriteResult> AddMappingAsync(ModelProviderMapping mapping, int? modelId = null)
    {
        if (modelId.HasValue && !await _modelRepository.ExistsAsync(modelId.Value))
            return MissingModel(modelId.Value);

        return await SaveMappingAsync(mapping, modelId, expected: null);
    }

    /// <inheritdoc />
    public async Task<ModelMappingWriteResult> UpdateMappingAsync(
        int id, ModelProviderMappingPatch patch, int? modelId = null)
    {
        var current = await FindForWriteAsync(id, modelId);
        if (current.Mapping is not { } mapping)
            return current;

        return await ApplyAndSaveAsync(mapping, patch, modelId);
    }

    public Task<ModelMappingWriteResult> DisableMappingAsync(ModelProviderMapping reviewed) =>
        ApplyAndSaveAsync(reviewed, DisableOnly, reviewed.ModelProviderTypeAssociation.ModelId);

    private async Task<ModelMappingWriteResult> ApplyAndSaveAsync(
        ModelProviderMapping mapping, ModelProviderMappingPatch patch, int? modelId)
    {
        // The conditional save must compare against the exact row used for the merge.
        var expected = ModelProviderMappingSnapshot.Capture(mapping);
        try
        {
            ApplyPatch(mapping, patch);
        }
        catch (InvalidOperationException exception)
        {
            return Invalid(exception.Message);
        }
        return await SaveMappingAsync(mapping, modelId, expected, patch == DisableOnly);
    }

    private static readonly ModelProviderMappingPatch DisableOnly = new() { IsEnabled = false };

    private static void ApplyPatch(ModelProviderMapping mapping, ModelProviderMappingPatch patch)
    {
        if (patch.ModelAlias.IsDefined)
            mapping.ModelAlias = RequireText(patch.ModelAlias.Value, "modelAlias");
        if (patch.ProviderModelId.IsDefined)
            mapping.ProviderModelId = RequireText(patch.ProviderModelId.Value, "providerModelId");
        mapping.ProviderId = Required(patch.ProviderId, mapping.ProviderId, "providerId");
        mapping.ModelProviderTypeAssociationId = Required(patch.ModelProviderTypeAssociationId,
            mapping.ModelProviderTypeAssociationId, "modelProviderTypeAssociationId");
        mapping.IsEnabled = Required(patch.IsEnabled, mapping.IsEnabled, "isEnabled");
        mapping.RoutingPriority = Required(patch.Priority, mapping.RoutingPriority, "priority");
        mapping.RoutingWeight = Required(patch.Weight, mapping.RoutingWeight, "weight");
        if (patch.ProviderOptions.IsDefined)
            mapping.ProviderOptions = MergeProviderOptions(mapping.ProviderOptions, patch.ProviderOptions.Value);

        static string RequireText(string? value, string name) => string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"{name} cannot be null or empty.")
            : value;

        static T Required<T>(PatchField<T?> field, T current, string name) where T : struct =>
            field.IsDefined ? field.Value ?? throw new InvalidOperationException($"{name} cannot be null.") : current;
    }

    private static string? MergeProviderOptions(string? current, Dictionary<string, JsonElement>? changes)
    {
        if (changes is null)
            return null;

        // Preserve the caller's exact option names, including nested keys that differ only by case.
        var patch = JsonNode.Parse(StructuredJson.SerializeObject(changes)!);
        return JsonMerge.ApplyObject(StructuredJson.ParseObject(current), patch)?.ToJsonString();
    }

    private async Task<ModelMappingWriteResult> FindForWriteAsync(int id, int? modelId)
    {
        if (modelId.HasValue && !await _modelRepository.ExistsAsync(modelId.Value))
            return MissingModel(modelId.Value);

        var mapping = await _mappingRepository.GetByIdAsync(id);
        if (mapping is null)
            return MissingMapping(id);

        if (modelId.HasValue && mapping.ModelProviderTypeAssociation?.ModelId != modelId)
            return Invalid($"Mapping with ID {id} does not belong to model with ID {modelId}");

        return new(ModelMappingWriteStatus.Success, mapping);
    }

    private async Task<ModelMappingWriteResult> SaveMappingAsync(
        ModelProviderMapping mapping, int? modelId, ModelProviderMappingSnapshot? expected, bool disableOnly = false)
    {
        var creating = expected is null;
        var validation = await ValidateMappingAsync(mapping, modelId, creating, disableOnly);
        if (validation is not null)
            return validation;

        ModelProviderMapping? saved;
        try
        {
            saved = expected is { } original
                ? await _mappingRepository.SaveIfUnchangedAsync(mapping, original)
                : await _mappingRepository.SaveWithDetailsAsync(mapping, creating: true);
            if (saved is null)
                return MissingMapping(mapping.Id);
        }
        catch (MappingAliasModelConflictException ex)
        {
            return Conflict(ex.Message);
        }
        catch (DbUpdateConcurrencyException ex) when (!creating && ex.InnerException is null)
        {
            return Conflict("The mapping changed while it was being updated. Fetch the latest mapping and retry.");
        }
        catch (Exception ex) when (DbUpdateExceptions.IsUniqueViolation(ex, AliasProviderIndex))
        {
            // Another writer may have claimed the alias/provider after validation.
            return DuplicateAlias(mapping);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving model provider mapping during {Operation}", creating ? "create" : "update");
            return new(ModelMappingWriteStatus.Failed);
        }

        mapping.Id = saved.Id;
        await PublishMappingChangedAsync(saved, creating ? "Created" : "Updated");
        return new(ModelMappingWriteStatus.Success, saved);
    }

    private async Task<ModelMappingWriteResult?> ValidateMappingAsync(
        ModelProviderMapping mapping, int? modelId, bool creating, bool disableOnly)
    {
        if (string.IsNullOrWhiteSpace(mapping.ModelAlias))
            return Invalid("Model alias is required.");
        if (ValidateLookupText(mapping.ModelAlias, mapping.ProviderModelId) is { } textError)
            return Invalid(textError);
        if (mapping.RoutingWeight is < 0.1m or > 2.0m)
            return Invalid("Weight must be between 0.1 and 2.");
        if (ValidateProviderOptions(mapping, disableOnly) is { } optionsError)
            return Invalid(optionsError);

        var provider = await _providerRepository.GetByIdAsync(mapping.ProviderId);
        if (provider is null)
            return Invalid($"Provider with ID {mapping.ProviderId} not found");

        var association = await _modelRepository.GetProviderTypeAssociationByIdAsync(
            mapping.ModelProviderTypeAssociationId);
        if (association is not { IsEnabled: true } ||
            association.Provider != provider.ProviderType ||
            !association.Identifier.Equals(mapping.ProviderModelId, StringComparison.OrdinalIgnoreCase))
            return Invalid("The model association is disabled or does not match the provider and model identifier.");

        if (modelId.HasValue && association.ModelId != modelId)
            return Invalid($"The provider association does not belong to model with ID {modelId}");

        var aliases = await _mappingRepository.GetAliasAssignmentsForWriteAsync(mapping.ModelAlias);
        if (aliases.Any(other => (creating || other.Id != mapping.Id) && other.ProviderId == mapping.ProviderId))
            return DuplicateAlias(mapping);
        if (aliases.Any(other => (creating || other.Id != mapping.Id) && other.ModelId != association.ModelId))
            return Invalid("The alias is already assigned to a different canonical model.");

        // The model-scoped create route also rejects a second mapping for the same
        // model/provider pair, even under a different alias.
        if (creating && modelId.HasValue &&
            (await _mappingRepository.GetByModelIdAsync(modelId.Value)).Any(other => other.ProviderId == mapping.ProviderId))
            return Conflict($"A mapping for model ID {modelId} with provider ID {mapping.ProviderId} already exists");

        return null;
    }

    private static readonly HashSet<string> ReservedProviderOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "model", "messages", "stream", "stream_options"
    };

    private static string? ValidateProviderOptions(ModelProviderMapping mapping, bool disableOnly)
    {
        if (mapping.ProviderOptions is null)
            return null;

        try
        {
            using var json = JsonDocument.Parse(mapping.ProviderOptions);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                return "ProviderOptions must be a JSON object.";

            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (ReservedProviderOptions.Contains(property.Name))
                {
                    // Older scoped creates allowed reserved keys. Operators must still be able
                    // to take these mappings out of rotation without editing their options.
                    if (!mapping.IsEnabled && disableOnly)
                        return null;
                    return $"ProviderOptions may not contain the reserved key '{property.Name}'.";
                }
            }
            return null;
        }
        catch (JsonException)
        {
            return "ProviderOptions must be a JSON object.";
        }
    }

    /// <inheritdoc />
    public async Task<ModelMappingWriteResult> DeleteMappingAsync(int id, int? modelId = null)
    {
        var current = await FindForWriteAsync(id, modelId);
        if (current.Mapping is not { } mapping)
            return current;

        if (!await _mappingRepository.DeleteAsync(id))
            return MissingMapping(id);

        await PublishMappingChangedAsync(mapping, "Deleted");
        return current;
    }

    private static ModelMappingWriteResult MissingModel(int id) =>
        new(ModelMappingWriteStatus.Missing, Error: $"Model with ID {id} not found");

    private static ModelMappingWriteResult MissingMapping(int id) =>
        new(ModelMappingWriteStatus.Missing, Error: $"Provider mapping with ID {id} not found");

    private static ModelMappingWriteResult Invalid(string message) =>
        new(ModelMappingWriteStatus.Invalid, Error: message);

    private static ModelMappingWriteResult Conflict(string message) =>
        new(ModelMappingWriteStatus.Conflict, Error: message);

    private static ModelMappingWriteResult DuplicateAlias(ModelProviderMapping mapping) =>
        Conflict($"A mapping for alias '{mapping.ModelAlias}' and provider {mapping.ProviderId} already exists");

    /// <inheritdoc />
    public async Task<IEnumerable<Provider>> GetProvidersAsync()
    {
        try
        {
            _logger.LogDebug("Getting all providers");
            return await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _providerRepository.GetPaginatedAsync);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting providers");
            return Enumerable.Empty<Provider>();
        }
    }

    /// <inheritdoc />
    public async Task<BulkModelMappingPreviewResponse> PreviewBulkMappingsAsync(
        BulkModelMappingPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var context = await BuildBulkResolutionContextAsync(request.Mappings, cancellationToken);
        var seen = new HashSet<MappingIdentity>();
        var items = request.Mappings
            .Select((item, index) => ResolveBulkItem(item, index, context, seen).Result)
            .ToList();

        return new BulkModelMappingPreviewResponse
        {
            Items = items,
            TotalProcessed = items.Count,
            ConflictCount = items.Count(item => item.HasConflict)
        };
    }

    /// <inheritdoc />
    public async Task<BulkModelMappingCreateResponse> CreateBulkMappingsAsync(
        BulkModelMappingCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        _logger.LogDebug("Creating {Count} resolved model provider mappings", request.Mappings.Count);
        var response = new BulkModelMappingCreateResponse { TotalProcessed = request.Mappings.Count };
        var context = await BuildBulkResolutionContextAsync(request.Mappings, cancellationToken);

        for (var index = 0; index < request.Mappings.Count; index++)
        {
            var item = request.Mappings[index];
            var resolved = ResolveBulkItem(item, index, context);

            if (resolved.Result.ErrorType != null || resolved.Association == null || resolved.Provider == null)
            {
                RecordBulkConflict(response, resolved.Result);
                continue;
            }

            var now = DateTime.UtcNow;
            var mapping = new ModelProviderMapping
            {
                ModelAlias = item.ModelAlias.Trim(),
                ProviderId = item.ProviderId,
                ProviderModelId = item.ProviderModelId.Trim(),
                ModelProviderTypeAssociationId = resolved.Association.Id,
                RoutingPriority = request.Priority,
                RoutingWeight = request.Weight,
                IsEnabled = request.IsEnabled,
                CreatedAt = now,
                UpdatedAt = now
            };

            try
            {
                mapping.Id = await _mappingRepository.CreateAsync(mapping, cancellationToken);

                // Resolution queries are intentionally no-tracking and use repository-owned
                // DbContexts. Passing those detached navigation objects to CreateAsync causes
                // EF Core's Add graph traversal to mark the existing provider and association
                // as Added, resulting in duplicate primary-key inserts. Persist foreign keys
                // only, then restore the resolved objects for response projection and the
                // in-memory bulk conflict context.
                mapping.ModelProviderTypeAssociation = resolved.Association;
                mapping.Provider = resolved.Provider;

                response.Created.Add(mapping.ToDto());
                context.Add(mapping, context.Keys[mapping.ModelAlias]);
                await PublishMappingChangedAsync(mapping, "Created");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (MappingAliasModelConflictException ex)
            {
                response.Failed.Add(Fail(item, index, BulkModelMappingErrorType.CanonicalModelMismatch,
                    ex.Message, resolved.Association.Id));
            }
            catch (Exception ex)
            {
                if (DbUpdateExceptions.IsUniqueViolation(ex, AliasProviderIndex) &&
                    await FindConcurrentMappingAsync(mapping, index, cancellationToken) is { } winner)
                {
                    // Apply the same rules as a retry that saw the row during validation.
                    context.Add(winner, context.Keys[mapping.ModelAlias]);
                    RecordBulkConflict(response, ResolveBulkItem(item, index, context).Result);
                    continue;
                }

                _logger.LogError(
                    ex,
                    "Error processing bulk mapping at index {Index} for alias {ModelAlias} and provider {ProviderId}",
                    index,
                    LoggingSanitizer.S(item.ModelAlias),
                    item.ProviderId);
                response.Failed.Add(Fail(
                    item,
                    index,
                    BulkModelMappingErrorType.SystemError,
                    "The mapping could not be created.",
                    resolved.Association.Id));
            }
        }

        response.CreatedCount = response.Created.Count;
        response.ExistingCount = response.Existing.Count;
        response.SuccessCount = response.CreatedCount + response.ExistingCount;
        response.FailureCount = response.Failed.Count;
        response.IsSuccess = response.FailureCount == 0;
        response.IsPartialSuccess = response.SuccessCount > 0 && response.FailureCount > 0;

        _logger.LogInformation(
            "Bulk mapping operation completed. Created: {Created}, Existing: {Existing}, Failed: {Failed}",
            response.CreatedCount,
            response.ExistingCount,
            response.FailureCount);

        return response;
    }

    private static void RecordBulkConflict(BulkModelMappingCreateResponse response, BulkModelMappingResolutionDto result)
    {
        if (result.ErrorType == BulkModelMappingErrorType.ExistingMapping && result.ExistingMapping is { } existing)
            response.Existing.Add(existing);
        else
            response.Failed.Add(result);
    }

    private async Task<ModelProviderMapping?> FindConcurrentMappingAsync(
        ModelProviderMapping mapping, int index, CancellationToken cancellationToken)
    {
        try
        {
            var (_, matches) = await _mappingRepository.GetMappingsForAliasesAsync([mapping.ModelAlias], cancellationToken);
            return matches.SingleOrDefault(m => m.ProviderId == mapping.ProviderId);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException or
            Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException)
        {
            _logger.LogWarning(ex, "Could not check for a concurrent bulk mapping retry at index {Index}", index);
            return null;
        }
    }

    private static string? ValidateLookupText(string? alias, string? providerModelId)
    {
        if (alias?.Contains('\0') == true)
            return "Model alias cannot contain a NUL character.";
        if (providerModelId?.Contains('\0') == true)
            return "Provider model ID cannot contain a NUL character.";
        return null;
    }

    private static string? ValidateBulkInput(BulkModelMappingItemDto item)
    {
        if (string.IsNullOrWhiteSpace(item.ModelAlias) || string.IsNullOrWhiteSpace(item.ProviderModelId) ||
            item.ProviderId <= 0)
            return "Model alias, provider ID, and provider model ID are required.";

        return ValidateLookupText(item.ModelAlias, item.ProviderModelId);
    }

    private async Task<BulkResolutionContext> BuildBulkResolutionContextAsync(
        IReadOnlyCollection<BulkModelMappingItemDto> items,
        CancellationToken cancellationToken)
    {
        var providers = (await _providerRepository.ListAsync(cancellationToken))
            .ToDictionary(provider => provider.Id);
        // PostgreSQL rejects the entire text array if even one element contains NUL.
        // Keep invalid items in the request for per-item errors, out of both lookups.
        var validItems = items.Where(item => ValidateBulkInput(item) is null).ToArray();
        var aliases = validItems.Select(item => item.ModelAlias.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var (keys, existingMappings) = await _mappingRepository.GetMappingsForAliasesAsync(aliases, cancellationToken);
        var identifiers = validItems
            .Select(item => item.ProviderModelId.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var associations = await _modelRepository.GetProviderTypeAssociationsByIdentifiersAsync(
            identifiers,
            cancellationToken);

        return new BulkResolutionContext(providers, associations, keys, existingMappings);
    }

    private static ResolvedBulkItem ResolveBulkItem(
        BulkModelMappingItemDto item,
        int index,
        BulkResolutionContext context,
        HashSet<MappingIdentity>? seen = null)
    {
        if (ValidateBulkInput(item) is { } error)
        {
            return new ResolvedBulkItem(Fail(item, index, BulkModelMappingErrorType.Validation, error));
        }

        if (!context.Providers.TryGetValue(item.ProviderId, out var provider))
        {
            return new ResolvedBulkItem(Fail(
                item,
                index,
                BulkModelMappingErrorType.ProviderNotFound,
                $"Provider {item.ProviderId} was not found."));
        }

        var identifierMatches = context.Associations
            .Where(association => association.Identifier.Equals(
                item.ProviderModelId.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        var providerMatches = identifierMatches
            .Where(association => association.Provider == provider.ProviderType)
            .ToList();

        if (providerMatches.Count == 0)
        {
            var errorType = identifierMatches.Count == 0
                ? BulkModelMappingErrorType.AssociationNotFound
                : BulkModelMappingErrorType.AssociationProviderMismatch;
            var message = identifierMatches.Count == 0
                ? $"No model association exists for provider identifier '{item.ProviderModelId}'."
                : $"Model identifier '{item.ProviderModelId}' is not associated with provider type {provider.ProviderType}.";
            return new ResolvedBulkItem(Fail(item, index, errorType, message), Provider: provider);
        }

        var enabledMatches = providerMatches.Where(association => association.IsEnabled).ToList();
        if (enabledMatches.Count == 0)
        {
            return new ResolvedBulkItem(Fail(
                item,
                index,
                BulkModelMappingErrorType.AssociationDisabled,
                $"The model association for '{item.ProviderModelId}' is disabled."),
                Provider: provider);
        }

        var exactMatches = enabledMatches
            .Where(association => association.Identifier.Equals(
                item.ProviderModelId.Trim(), StringComparison.Ordinal))
            .ToList();
        var candidates = exactMatches.Count > 0 ? exactMatches : enabledMatches;
        if (candidates.Count != 1)
        {
            return new ResolvedBulkItem(Fail(
                item,
                index,
                BulkModelMappingErrorType.AmbiguousAssociation,
                $"Multiple model associations match '{item.ProviderModelId}' for provider type {provider.ProviderType}."),
                Provider: provider);
        }

        var association = candidates[0];
        var identity = new MappingIdentity(context.Keys[item.ModelAlias.Trim()], item.ProviderId);
        if (context.ExistingByIdentity.TryGetValue(identity, out var existingMapping))
        {
            var equivalent = IsEquivalentMapping(existingMapping, item, association);
            return new ResolvedBulkItem(
                Fail(
                    item,
                    index,
                    equivalent
                        ? BulkModelMappingErrorType.ExistingMapping
                        : BulkModelMappingErrorType.ExistingMappingMismatch,
                    equivalent
                        ? $"A mapping for alias '{item.ModelAlias}' and provider {item.ProviderId} already exists."
                        : $"Alias '{item.ModelAlias}' already maps provider {item.ProviderId} to a different model.",
                    association.Id,
                    existingMapping),
                association,
                provider);
        }

        if (context.ExistingByAlias.TryGetValue(identity.Alias, out var aliasMappings) &&
            aliasMappings.Any(existing =>
                existing.ModelProviderTypeAssociation?.ModelId != association.ModelId))
        {
            return new ResolvedBulkItem(Fail(
                item,
                index,
                BulkModelMappingErrorType.CanonicalModelMismatch,
                $"Alias '{item.ModelAlias}' is already assigned to a different canonical model.",
                association.Id),
                association,
                provider);
        }

        if (seen != null && !seen.Add(identity))
        {
            return new ResolvedBulkItem(Fail(
                item,
                index,
                BulkModelMappingErrorType.DuplicateRequest,
                $"Alias '{item.ModelAlias}' and provider {item.ProviderId} appear more than once in this request.",
                association.Id),
                association,
                provider);
        }

        return new ResolvedBulkItem(
            new BulkModelMappingResolutionDto
            {
                Index = index,
                ModelAlias = item.ModelAlias,
                ProviderId = item.ProviderId,
                ProviderModelId = item.ProviderModelId,
                ModelProviderTypeAssociationId = association.Id
            },
            association,
            provider);
    }

    private Task PublishMappingChangedAsync(ModelProviderMapping mapping, string changeType) =>
        PublishEventAsync(
            new ModelMappingChanged
            {
                MappingId = mapping.Id,
                ModelAlias = mapping.ModelAlias,
                ProviderId = mapping.ProviderId,
                IsEnabled = mapping.IsEnabled,
                ChangeType = changeType,
                CorrelationId = Guid.NewGuid().ToString()
            },
            $"{changeType} model mapping {mapping.Id}",
            new { ModelAlias = mapping.ModelAlias, mapping.ProviderId });

    private static bool IsEquivalentMapping(
        ModelProviderMapping mapping,
        BulkModelMappingItemDto item,
        ModelProviderTypeAssociation association) =>
        mapping.ProviderId == item.ProviderId &&
        mapping.ModelProviderTypeAssociationId == association.Id &&
        mapping.ProviderModelId.Equals(item.ProviderModelId.Trim(), StringComparison.OrdinalIgnoreCase);

    private static BulkModelMappingResolutionDto Fail(
        BulkModelMappingItemDto item,
        int index,
        BulkModelMappingErrorType errorType,
        string errorMessage,
        int? associationId = null,
        ModelProviderMapping? existingMapping = null) => new()
        {
            Index = index,
            ModelAlias = item.ModelAlias,
            ProviderId = item.ProviderId,
            ProviderModelId = item.ProviderModelId,
            ModelProviderTypeAssociationId = associationId,
            HasConflict = true,
            ExistingMapping = existingMapping?.ToDto(),
            ErrorType = errorType,
            ErrorMessage = errorMessage
        };

    private readonly record struct MappingIdentity(string Alias, int ProviderId);

    private sealed class BulkResolutionContext
    {
        public BulkResolutionContext(
            Dictionary<int, Provider> providers,
            List<ModelProviderTypeAssociation> associations,
            Dictionary<string, string> keys,
            List<ModelProviderMapping> existingMappings)
        {
            Providers = providers;
            Associations = associations;
            Keys = keys;
            foreach (var mapping in existingMappings)
                Add(mapping, keys[mapping.ModelAlias]);
        }

        public void Add(ModelProviderMapping mapping, string key)
        {
            ExistingByIdentity[new MappingIdentity(key, mapping.ProviderId)] = mapping;
            if (!ExistingByAlias.TryGetValue(key, out var mappings))
                ExistingByAlias[key] = mappings = [];
            mappings.Add(mapping);
        }

        public Dictionary<string, string> Keys { get; }
        public Dictionary<int, Provider> Providers { get; }
        public List<ModelProviderTypeAssociation> Associations { get; }
        public Dictionary<MappingIdentity, ModelProviderMapping> ExistingByIdentity { get; } = [];
        public Dictionary<string, List<ModelProviderMapping>> ExistingByAlias { get; } = [];
    }

    private sealed record ResolvedBulkItem(
        BulkModelMappingResolutionDto Result,
        ModelProviderTypeAssociation? Association = null,
        Provider? Provider = null);
    
}
