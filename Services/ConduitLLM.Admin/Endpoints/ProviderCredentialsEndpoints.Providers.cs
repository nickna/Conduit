using System.Diagnostics.CodeAnalysis;

using ConduitLLM.Core.OpenApi;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Configuration;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Providers;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Configuration.Security;

using Microsoft.AspNetCore.Authorization;
using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.Mvc;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Providers.Configuration;

using ConduitLLM.Configuration.Interfaces;
namespace ConduitLLM.Admin.Endpoints
{
    /// <summary>
    /// Controller for managing provider credentials
    /// </summary>
    public partial class ProviderCredentialsEndpoints : AdminEndpointHandlerBase
    {
        private readonly IProviderRepository _providerRepository;
        private readonly IProviderKeyCredentialRepository _keyRepository;
        private readonly ILLMClientFactory _clientFactory;
        private readonly IProviderSecretProtector _secretProtector;

        /// <summary>
        /// Initializes the Provider Credentials endpoint handler.
        /// </summary>
        public ProviderCredentialsEndpoints(
            IProviderRepository providerRepository,
            IProviderKeyCredentialRepository keyRepository,
            ILLMClientFactory clientFactory,
            IProviderSecretProtector secretProtector,
            IEventPublisher eventPublisher,
            IHttpContextAccessor httpContextAccessor,
            ILogger<ProviderCredentialsEndpoints> logger)
            : base(eventPublisher, httpContextAccessor, logger)
        {
            _providerRepository = providerRepository ?? throw new ArgumentNullException(nameof(providerRepository));
            _keyRepository = keyRepository ?? throw new ArgumentNullException(nameof(keyRepository));
            _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
            _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
        }

        public static IEndpointRouteBuilder MapProviderCredentialsEndpoints(IEndpointRouteBuilder app)
        {
            var group = app.MapGroup("/v1/admin/providers")
                .RequireAuthorization("MasterKeyPolicy")
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Provider Credentials");

            group.MapGet("/", ([FromServices] ProviderCredentialsEndpoints endpoints, int page = 1, int pageSize = 50, CancellationToken cancellationToken = default) =>
                    endpoints.GetAllProviders(page, pageSize, cancellationToken))
                .WithName("ProviderCredentials_GetAll")
                .WithSummary("Gets all provider configurations with pagination")
                .WithParameterDescription("page", "Page number (1-based, default: 1)")
                .WithParameterDescription("pageSize", "Number of items per page (default: 50, max: 100)")
                .Produces<Configuration.DTOs.PagedResult<ProviderDto>>();
            group.MapGet("/settings-schema", () => GetProviderSettingsSchema())
                .WithName("ProviderCredentials_GetSettingsSchema")
                .AsBoundedCollection()
                .WithSummary("List configuration metadata declared per provider type")
                .WithDescription("Returns the configuration and presentation metadata for every configurable provider type in the registry.")
                .Produces<IReadOnlyList<ProviderSettingsSchemaDto>>()
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status429TooManyRequests);
            group.MapGet("/{id:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int id) => endpoints.GetProviderById(id))
                .WithName("ProviderCredentials_GetById")
                .WithSummary("Gets a provider by ID")
                .WithParameterDescription("id", "The ID of the provider").Produces<ProviderDto>().Produces(StatusCodes.Status404NotFound);
            group.MapPost("/", ([FromServices] ProviderCredentialsEndpoints endpoints, CreateProviderRequest request) => endpoints.CreateProvider(request))
                .WithName("ProviderCredentials_Create")
                .WithSummary("Creates a new provider").Produces<ProviderDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest);
            group.MapPatch("/{id:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int id, JsonMergePatch<UpdateProviderRequest> patch) => endpoints.UpdateProvider(id, patch.Value))
                .AcceptsJsonMergePatch<UpdateProviderRequest>()
                .WithName("ProviderCredentials_Update")
                .WithSummary("Updates a provider")
                .WithParameterDescription("id", "The ID of the provider to update").Produces<ProviderDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
            group.MapDelete("/{id:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int id) => endpoints.DeleteProvider(id))
                .WithName("ProviderCredentials_Delete")
                .WithSummary("Deletes a provider")
                .WithParameterDescription("id", "The ID of the provider to delete").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
            group.MapGet("/{providerId:int}/keys", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId) => endpoints.GetProviderKeyCredentials(providerId))
                .WithName("ProviderCredentials_GetKeys")
                .WithCollectionPagination()
                .WithSummary("Gets all key credentials for a specific provider")
                .WithParameterDescription("providerId", "The ID of the provider").Produces<IEnumerable<ProviderKeyCredentialDto>>().Produces(StatusCodes.Status404NotFound);
            group.MapGet("/{providerId:int}/keys/{keyId:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, int keyId) => endpoints.GetProviderKeyCredential(providerId, keyId))
                .WithName("ProviderCredentials_GetKey")
                .WithSummary("Gets a specific key credential")
                .WithParameterDescription("providerId", "The ID of the provider")
                .WithParameterDescription("keyId", "The ID of the key").Produces<ProviderKeyCredentialDto>().Produces(StatusCodes.Status404NotFound);
            group.MapPost("/{providerId:int}/keys", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, CreateKeyRequest request) => endpoints.CreateProviderKeyCredential(providerId, request))
                .WithName("ProviderCredentials_CreateKey")
                .WithSummary("Creates a new key credential for a provider")
                .WithParameterDescription("providerId", "The ID of the provider").Produces<ProviderKeyCredentialDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict);
            group.MapPatch("/{providerId:int}/keys/{keyId:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, int keyId, JsonMergePatch<UpdateKeyRequest> patch) => endpoints.UpdateProviderKeyCredential(providerId, keyId, patch.Value))
                .AcceptsJsonMergePatch<UpdateKeyRequest>()
                .WithName("ProviderCredentials_UpdateKey")
                .WithSummary("Updates a key credential")
                .WithParameterDescription("providerId", "The ID of the provider")
                .WithParameterDescription("keyId", "The ID of the key").Produces<ProviderKeyCredentialDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
            group.MapDelete("/{providerId:int}/keys/{keyId:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, int keyId) => endpoints.DeleteProviderKeyCredential(providerId, keyId))
                .WithName("ProviderCredentials_DeleteKey")
                .WithSummary("Deletes a key credential")
                .WithParameterDescription("providerId", "The ID of the provider")
                .WithParameterDescription("keyId", "The ID of the key to delete").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
            group.MapPost("/{providerId:int}/keys/{keyId:int}/set-primary", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, int keyId) => endpoints.SetPrimaryKey(providerId, keyId))
                .WithName("ProviderCredentials_SetPrimaryKey")
                .WithSummary("Sets a key as the primary key for a provider")
                .WithParameterDescription("providerId", "The ID of the provider")
                .WithParameterDescription("keyId", "The ID of the key to set as primary").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
            group.MapPost("/{id:int}/test", ([FromServices] ProviderCredentialsEndpoints endpoints, int id) => endpoints.TestProviderConnection(id))
                .WithName("ProviderCredentials_Test")
                .WithSummary("Tests the connection to a provider")
                .WithParameterDescription("id", "The ID of the provider to test").Produces<StandardApiKeyTestResponse>().Produces(StatusCodes.Status404NotFound);
            group.MapPost("/test/{id:int}", ([FromServices] ProviderCredentialsEndpoints endpoints, int id) => endpoints.TestProviderConnection(id))
                .ExcludeFromDescription();
            group.MapPost("/test", ([FromServices] ProviderCredentialsEndpoints endpoints, TestProviderRequest request) => endpoints.TestProviderConnectionWithCredentials(request))
                .WithName("ProviderCredentials_TestCredentials")
                .WithSummary("Tests a provider connection without saving").Produces<StandardApiKeyTestResponse>().Produces(StatusCodes.Status400BadRequest);
            group.MapPost("/{providerId:int}/keys/{keyId:int}/test", ([FromServices] ProviderCredentialsEndpoints endpoints, int providerId, int keyId) => endpoints.TestProviderKeyCredential(providerId, keyId))
                .WithName("ProviderCredentials_TestKey")
                .WithSummary("Tests a specific key credential")
                .WithParameterDescription("providerId", "The ID of the provider")
                .WithParameterDescription("keyId", "The ID of the key to test").Produces<StandardApiKeyTestResponse>().Produces(StatusCodes.Status404NotFound);
            return app;
        }

        /// <summary>
        /// Gets all provider configurations with pagination
        /// </summary>
        /// <param name="page">Page number (1-based, default: 1)</param>
        /// <param name="pageSize">Number of items per page (default: 50, max: 100)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Paginated list of providers</returns>
        public async Task<IResult> GetAllProviders(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            (page, pageSize) = Configuration.DTOs.Pagination.Normalize(page, pageSize);

            var (providers, totalCount) = await _providerRepository.GetPaginatedAsync(page, pageSize, cancellationToken);
            var items = providers.Select(ToProviderDto).ToList();

            var result = new Configuration.DTOs.PagedResult<ProviderDto>
            {
                Data = items,
                Pagination = Configuration.DTOs.PaginationMetadata.Create(page, pageSize, totalCount)
            };

            return Ok(result);
        }

        /// <summary>
        /// Gets the configuration metadata every configurable provider type declares.
        /// </summary>
        /// <remarks>
        /// Projected straight from <see cref="ProviderConfigurationRegistry"/> so the C# registry is the
        /// single source of truth for the provider choices, endpoint requirements, help content, and
        /// structured fields administrative UIs render, label and validate. Every configurable type
        /// is returned, including providers with no structured settings.
        /// </remarks>
        /// <returns>The declared settings per provider type.</returns>
        public static IResult GetProviderSettingsSchema()
        {
            var schema = ProviderTypeCatalog.ConfigurableTypes
                .Select(providerType =>
                {
                    var configuration = ProviderConfigurationRegistry.GetConfiguration(providerType)
                        ?? throw new InvalidOperationException(
                            $"No provider configuration is registered for {providerType}.");
                    var adapterDefaults = ProviderAdapterDefaultsRegistry.GetRequired(providerType);

                    return new ProviderSettingsSchemaDto
                    {
                        ProviderType = providerType,
                        ProviderTypeId = (int)providerType,
                        DisplayName = configuration.DisplayName,
                        RequiresApiKey = configuration.AuthenticationStrategy.RequiresApiKey,
                        RequiresEndpoint = adapterDefaults.RequiresBaseUrlOverride,
                        // ResolveBaseUrl honors an explicit Provider.BaseUrl for every registered
                        // adapter, including providers whose default is assembled from settings.
                        SupportsCustomEndpoint = true,
                        DefaultBatchProcessingMultiplier = ConduitLLM.Providers.Batches.BatchProviderRollout.DefaultMultiplier(providerType),
                        BatchUsesStandardInputForCache = ConduitLLM.Providers.Batches.BatchProviderRollout.UniformCache(providerType),
                        HelpUrl = configuration.HelpUrl,
                        HelpText = configuration.HelpText,
                        Settings = configuration.Settings
                            .Select(definition => new ProviderSettingFieldDto
                            {
                                Key = definition.Key,
                                Label = definition.Label,
                                HelpText = definition.HelpText,
                                Placeholder = definition.Placeholder,
                                DefaultValue = definition.DefaultValue,
                                Required = definition.Required,
                                Secret = definition.Secret,
                                ValidationRegex = definition.ValidationRegex
                            })
                            .ToArray()
                    };
                })
                .ToArray();

            return Results.Ok(schema);
        }

        /// <summary>
        /// Gets a provider by ID
        /// </summary>
        /// <param name="id">The ID of the provider</param>
        /// <returns>The provider</returns>
        public async Task<IResult> GetProviderById(int id)
        {
            var provider = await _providerRepository.GetByIdAsync(id);
            if (provider == null)
            {
                return AdminResults.NotFoundEntity("Provider", id);
            }

            return Ok(ToProviderDto(provider));
        }

        /// <summary>
        /// Creates a new provider
        /// </summary>
        /// <returns>The created provider</returns>
        public async Task<IResult> CreateProvider(CreateProviderRequest request)
        {
            if (!ProviderTypeCatalog.IsConfigurable(request.ProviderType))
            {
                return BadRequest("Provider type must identify a configurable provider.");
            }

            var provider = new Provider
            {
                ProviderType = request.ProviderType,
                ProviderName = request.ProviderName,
                BaseUrl = request.BaseUrl,
                Settings = request.Settings,
                IsEnabled = request.IsEnabled,
                TrustProviderReportedCosts = request.TrustProviderReportedCosts,
                ProviderCostMarkupMultiplier = request.ProviderCostMarkupMultiplier,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // Validate that required structured settings resolve (for example a Cloudflare account ID).
            // Reuses the base-URL resolver so a full BaseUrl override is still accepted (dual-read).
            if (!TryValidateProviderSettings(provider, out var settingsError))
            {
                return BadRequest(settingsError);
            }

            var id = await _providerRepository.CreateAsync(provider);
            provider.Id = id;

            // Publish provider created event
            PublishEventFireAndForget(new ProviderCreated
            {
                ProviderId = id,
                ProviderType = provider.ProviderType.ToString(),
                ProviderName = provider.ProviderName,
                BaseUrl = provider.BaseUrl,
                IsEnabled = provider.IsEnabled,
                CreatedAt = provider.CreatedAt,
                CorrelationId = Guid.NewGuid().ToString()
            }, "create provider");

            LogAdminAudit("Created", "Provider", id, $"Type: {provider.ProviderType}, Name: {LoggingSanitizer.S(provider.ProviderName)}");
            AdminOperationsMetricsService.RecordProviderOperation("create", provider.ProviderType.ToString(), "success");
            AdminOperationsMetricsService.RecordConfigurationChange("provider", "create");

            return Results.Created($"/v1/admin/providers/{provider.Id}", ToProviderDto(provider));
        }

        /// <summary>
        /// Updates a provider
        /// </summary>
        /// <param name="id">The ID of the provider to update</param>
        /// <param name="request">The update request containing new provider values</param>
        /// <returns>No content if successful</returns>
        public async Task<IResult> UpdateProvider(int id, UpdateProviderRequest request)
        {
            var provider = await _providerRepository.GetByIdAsync(id);
            if (provider == null)
            {
                return AdminResults.NotFoundEntity("Provider", id);
            }

            var changes = new List<(string Property, string? OldValue, string? NewValue)>();

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.ProviderName),
                    provider.ProviderName,
                    out var providerName))
            {
                if (string.IsNullOrWhiteSpace(providerName))
                {
                    throw new InvalidOperationException("providerName cannot be null or empty.");
                }
                if (provider.ProviderName != providerName)
                {
                    changes.Add(("ProviderName", provider.ProviderName, providerName));
                    provider.ProviderName = providerName;
                }
            }

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.BaseUrl),
                    provider.BaseUrl,
                    out string? baseUrl)
                && provider.BaseUrl != baseUrl)
            {
                changes.Add(("BaseUrl", provider.BaseUrl, baseUrl));
                provider.BaseUrl = baseUrl;
            }

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.IsEnabled),
                    provider.IsEnabled,
                    out var isEnabled)
                && provider.IsEnabled != isEnabled)
            {
                changes.Add(("IsEnabled", provider.IsEnabled.ToString(), isEnabled.ToString()));
                provider.IsEnabled = isEnabled;
            }

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.TrustProviderReportedCosts),
                    provider.TrustProviderReportedCosts,
                    out var trustProviderReportedCosts)
                && provider.TrustProviderReportedCosts != trustProviderReportedCosts)
            {
                changes.Add(("TrustProviderReportedCosts", provider.TrustProviderReportedCosts.ToString(), trustProviderReportedCosts.ToString()));
                provider.TrustProviderReportedCosts = trustProviderReportedCosts;
            }

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.ProviderCostMarkupMultiplier),
                    provider.ProviderCostMarkupMultiplier,
                    out var markupMultiplier)
                && provider.ProviderCostMarkupMultiplier != markupMultiplier)
            {
                changes.Add(("ProviderCostMarkupMultiplier", provider.ProviderCostMarkupMultiplier.ToString(), markupMultiplier.ToString()));
                provider.ProviderCostMarkupMultiplier = markupMultiplier;
            }

            if (JsonMergePatchState.TryGetPatchedProperty(
                    request,
                    nameof(request.Settings),
                    provider.Settings,
                    out Dictionary<string, string>? settings)
                && !SettingsEqual(provider.Settings, settings))
            {
                changes.Add(("Settings", null, null));
                provider.Settings = settings;
            }

            // Keep legacy records for retired/reserved types manageable (for example disabling
            // them), even though those types no longer have adapter configuration to validate.
            if (ProviderTypeCatalog.IsConfigurable(provider.ProviderType)
                && !TryValidateProviderSettings(provider, out var settingsError))
            {
                return BadRequest(settingsError);
            }

            provider.UpdatedAt = DateTime.UtcNow;

            await _providerRepository.UpdateAsync(provider);

            // Publish provider updated event
            if (changes.Count > 0)
            {
                var changedProperties = changes.Select(c => c.Property).ToArray();
                PublishEventFireAndForget(new ProviderUpdated
                {
                    ProviderId = id,
                    IsEnabled = provider.IsEnabled,
                    ChangedProperties = changedProperties,
                    CorrelationId = Guid.NewGuid().ToString()
                }, "update provider", new { ProviderId = id, ChangedProperties = string.Join(", ", changedProperties) });

                LogAdminAuditWithChanges("Provider", id, changes);
            }

            AdminOperationsMetricsService.RecordProviderOperation("update", provider.ProviderType.ToString(), "success");
            AdminOperationsMetricsService.RecordConfigurationChange("provider", "update");

            return Ok(ToProviderDto(provider));
        }

        private static ProviderDto ToProviderDto(Provider provider) => new()
        {
            Id = provider.Id,
            ProviderType = provider.ProviderType,
            ProviderName = provider.ProviderName,
            BaseUrl = provider.BaseUrl,
            Settings = provider.Settings,
            IsEnabled = provider.IsEnabled,
            TrustProviderReportedCosts = provider.TrustProviderReportedCosts,
            ProviderCostMarkupMultiplier = provider.ProviderCostMarkupMultiplier,
            CreatedAt = provider.CreatedAt,
            UpdatedAt = provider.UpdatedAt,
            KeyCount = provider.ProviderKeyCredentials?.Count ?? 0
        };

        /// <summary>
        /// Validates that a provider's required structured settings resolve into a usable base URL.
        /// Reuses <see cref="ProviderConfigurationRegistry.ResolveBaseUrl"/> so a full BaseUrl override
        /// with the identifier already embedded is still accepted (dual-read during migration).
        /// </summary>
        private static bool TryValidateProviderSettings(Provider provider, [NotNullWhen(false)] out string? error)
        {
            try
            {
                if (!ConduitLLM.Providers.Batches.BatchProviderRollout.Validate(provider.ProviderType, provider.Settings, out error))
                    return false;
                ProviderConfigurationRegistry.ResolveBaseUrl(provider);
                error = null;
                return true;
            }
            catch (ConfigurationException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Ordinal equality for two structured-settings dictionaries, treating null and empty as equal.
        /// </summary>
        private static bool SettingsEqual(Dictionary<string, string>? left, Dictionary<string, string>? right)
        {
            var leftCount = left?.Count ?? 0;
            var rightCount = right?.Count ?? 0;
            if (leftCount != rightCount)
            {
                return false;
            }

            if (leftCount == 0)
            {
                return true;
            }

            foreach (var pair in left!)
            {
                if (!right!.TryGetValue(pair.Key, out var value) || !string.Equals(value, pair.Value, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Deletes a provider
        /// </summary>
        /// <param name="id">The ID of the provider to delete</param>
        /// <returns>No content if successful</returns>
        public async Task<IResult> DeleteProvider(int id)
        {
            var provider = await _providerRepository.GetByIdAsync(id);
            if (provider == null)
            {
                return AdminResults.NotFoundEntity("Provider", id);
            }

            await _providerRepository.DeleteAsync(id);

            // Publish provider deleted event
            PublishEventFireAndForget(new ProviderDeleted
            {
                ProviderId = id,
                CorrelationId = Guid.NewGuid().ToString()
            }, "delete provider", new { ProviderId = id });

            LogAdminAudit("Deleted", "Provider", id, $"Name: {LoggingSanitizer.S(provider.ProviderName)}");
            AdminOperationsMetricsService.RecordProviderOperation("delete", provider.ProviderType.ToString(), "success");
            AdminOperationsMetricsService.RecordConfigurationChange("provider", "delete");

            return NoContent();
        }
    }
}
