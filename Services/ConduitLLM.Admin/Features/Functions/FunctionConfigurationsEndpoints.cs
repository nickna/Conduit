using ConduitLLM.Admin.Services;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Services;
using ConduitLLM.Functions.Utilities;
using ConduitLLM.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>HTTP handlers for managing function configurations.</summary>
public class FunctionConfigurationsEndpoints(
    IFunctionConfigurationRepository configurationRepository,
    FunctionConfigurationWriter writer)
{
    public static IEndpointRouteBuilder MapFunctionConfigurationsEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/function-configurations")
            .RequireAuthorization("MasterKeyPolicy")
            .AddEndpointFilter<OperationLoggingEndpointFilter>()
            .WithTags("Function Configurations");
        group.MapGet("/", ([FromServices] FunctionConfigurationsEndpoints e) => e.GetAllConfigurations())
            .WithName("FunctionConfigurations_GetAll")
            .WithSummary("Gets all function configurations.").ProducesInMemoryPage<FunctionConfigurationDto>();
        group.MapGet("/providers", () => Results.Ok(FunctionClientFactory.SupportedProviders.ToArray()))
            .WithName("FunctionConfigurations_GetSupportedProviders")
            .WithMetadata(AdminCollectionResponse.FixedArray)
            .WithSummary("Lists function providers implemented by the runtime and their setup requirements.")
            .Produces<FunctionProviderCapabilities[]>();
        group.MapGet("/deletion-preview/{id}", ([FromServices] FunctionConfigurationsEndpoints e, int id) => e.PreviewDeletion(id))
            .WithName("FunctionConfigurations_PreviewDeletion")
            .WithSummary("Counts dependent records before deleting an unused configuration.")
            .WithParameterDescription("id", "Function configuration ID.")
            .Produces<FunctionDeletionImpact>().Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{id}", ([FromServices] FunctionConfigurationsEndpoints e, int id) => e.GetConfigurationById(id))
            .WithName("FunctionConfigurations_GetById")
            .WithSummary("Gets a function configuration by ID.")
            .WithParameterDescription("id", "The ID of the function configuration").Produces<FunctionConfigurationDto>().Produces(StatusCodes.Status404NotFound);
        group.MapGet("/provider/{providerType}", ([FromServices] FunctionConfigurationsEndpoints e, string providerType) => e.GetConfigurationsByProvider(providerType))
            .WithName("FunctionConfigurations_GetByProvider")
            .WithSummary("Gets function configurations by provider type.")
            .WithParameterDescription("providerType", "The provider type (e.g., \"Exa\")").ProducesInMemoryPage<FunctionConfigurationDto>();
        group.MapGet("/purpose/{purpose}", ([FromServices] FunctionConfigurationsEndpoints e, string purpose) => e.GetConfigurationsByPurpose(purpose))
            .WithName("FunctionConfigurations_GetByPurpose")
            .WithSummary("Gets function configurations by purpose.")
            .WithParameterDescription("purpose", "The purpose (e.g., \"Search\", \"Answer\", \"ContentRetrieval\", \"RAG\")").ProducesInMemoryPage<FunctionConfigurationDto>();
        group.MapPost("/", ([FromServices] FunctionConfigurationsEndpoints e, CreateFunctionConfigurationRequest request) => e.CreateConfiguration(request))
            .WithName("FunctionConfigurations_Create")
            .WithSummary("Creates a new function configuration.").Produces<FunctionConfigurationDto>(StatusCodes.Status201Created).Produces(StatusCodes.Status400BadRequest);
        group.MapPatch("/{id}", ([FromServices] FunctionConfigurationsEndpoints e, int id, JsonMergePatch<UpdateFunctionConfigurationRequest> patch) => e.UpdateConfiguration(id, patch.Changes))
            .AcceptsJsonMergePatch<UpdateFunctionConfigurationRequest>()
            .WithName("FunctionConfigurations_Update")
            .WithSummary("Updates an existing function configuration.")
            .WithParameterDescription("id", "The ID of the function configuration to update").Produces<FunctionConfigurationDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
        group.MapDelete("/{id}", ([FromServices] FunctionConfigurationsEndpoints e, int id) => e.DeleteConfiguration(id))
            .WithName("FunctionConfigurations_Delete")
            .WithSummary("Deletes a configuration without executions or call audits.")
            .Produces(StatusCodes.Status409Conflict)
            .WithParameterDescription("id", "The ID of the function configuration to delete").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        return app;
    }

    private async Task<IResult> PreviewDeletion(int id)
    {
        var impact = await configurationRepository.GetDeletionImpactAsync(id);
        return impact is null ? AdminResults.NotFoundEntity("FunctionConfiguration", id) : Results.Ok(impact);
    }

    /// <summary>
    /// Gets all function configurations.
    /// </summary>
    /// <returns>List of all function configurations</returns>
    public async Task<IResult> GetAllConfigurations()
    {
        var configurations = await configurationRepository.GetAllUnboundedAsync();
        return Results.Ok(configurations.Select(ToDto).ToList());
    }

    /// <summary>
    /// Gets a function configuration by ID.
    /// </summary>
    /// <param name="id">The ID of the function configuration</param>
    /// <returns>The function configuration</returns>
    public async Task<IResult> GetConfigurationById(int id)
    {
        var configuration = await configurationRepository.GetByIdAsync(id);
        if (configuration == null)
        {
            return AdminResults.NotFoundEntity("FunctionConfiguration", id);
        }
        return Results.Ok(ToDto(configuration));
    }

    /// <summary>
    /// Gets function configurations by provider type.
    /// </summary>
    /// <param name="providerType">The provider type (e.g., "Exa")</param>
    /// <returns>List of function configurations for the specified provider</returns>
    public async Task<IResult> GetConfigurationsByProvider(string providerType)
    {
        if (!Enum.TryParse<FunctionProviderType>(providerType, true, out var providerEnum))
        {
            return AdminResults.BadRequest($"Invalid provider type: {providerType}");
        }

        var configurations = await configurationRepository.GetByProviderTypeAsync(providerEnum);
        return Results.Ok(configurations.Select(ToDto).ToList());
    }

    /// <summary>
    /// Gets function configurations by purpose.
    /// </summary>
    /// <param name="purpose">The purpose (e.g., "Search", "Answer", "ContentRetrieval", "RAG")</param>
    /// <returns>List of function configurations for the specified purpose</returns>
    public async Task<IResult> GetConfigurationsByPurpose(string purpose)
    {
        if (!Enum.TryParse<FunctionPurpose>(purpose, true, out var purposeEnum))
        {
            return AdminResults.BadRequest($"Invalid purpose: {purpose}");
        }

        var configurations = await configurationRepository.GetByPurposeAsync(purposeEnum);
        return Results.Ok(configurations.Select(ToDto).ToList());
    }

    /// <summary>
    /// Creates a new function configuration.
    /// </summary>
    /// <param name="request">The function configuration to create</param>
    /// <returns>The created function configuration</returns>
    public async Task<IResult> CreateConfiguration(CreateFunctionConfigurationRequest request)
    {
        if (request == null)
        {
            return AdminResults.BadRequest("Function configuration data is required");
        }

        var provider = FunctionClientFactory.SupportedProviders.SingleOrDefault(p => p.ProviderType == request.ProviderType);
        if (provider is null)
            return AdminResults.BadRequest("This function provider is unavailable.");
        if (provider.RequiresBaseUrl && !ValidServerUrl(request.BaseUrl))
            return AdminResults.BadRequest("Enter the MCP server's HTTP or HTTPS URL.");
        var created = await writer.CreateAsync(request);
        return created is null
            ? AdminResults.Problem(
                StatusCodes.Status500InternalServerError,
                "Function configuration was created but could not be reloaded.",
                "function_configuration_reload_failed")
            : Results.Created($"/v1/admin/function-configurations/{created.Id}", ToDto(created));
    }

    /// <summary>
    /// Updates an existing function configuration.
    /// </summary>
    /// <param name="id">The ID of the function configuration to update</param>
    /// <param name="patch">The updated function configuration data</param>
    /// <returns>The updated function configuration</returns>
    public async Task<IResult> UpdateConfiguration(
        int id,
        MergePatch<UpdateFunctionConfigurationRequest> patch)
    {
        var request = patch.Value;
        if (request == null)
        {
            return AdminResults.BadRequest("Function configuration data is required");
        }

        var existing = await configurationRepository.GetByIdAsync(id);
        if (existing == null)
        {
            return AdminResults.NotFoundEntity("FunctionConfiguration", id);
        }

        if (existing.ProviderType == FunctionProviderType.Mcp &&
            patch.IsDefined(nameof(existing.BaseUrl)) && !ValidServerUrl(patch.Value.BaseUrl))
            return AdminResults.BadRequest("Enter the MCP server's HTTP or HTTPS URL.");

        var updated = await writer.UpdateAsync(existing, patch);
        if (updated == null)
        {
            return AdminResults.NotFound("Function configuration not found after update");
        }

        return Results.Ok(ToDto(updated));
    }

    /// <summary>
    /// Deletes a function configuration.
    /// </summary>
    /// <param name="id">The ID of the function configuration to delete</param>
    /// <returns>No content on success</returns>
    public async Task<IResult> DeleteConfiguration(int id)
    {
        var toDelete = await configurationRepository.GetByIdAsync(id);
        if (toDelete == null)
        {
            return AdminResults.NotFoundEntity("FunctionConfiguration", id);
        }

        if (!await writer.DeleteAsync(toDelete))
            return AdminResults.Conflict("A configuration with execution or call history cannot be deleted. Disable it instead.");
        return Results.NoContent();
    }

    private static bool ValidServerUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private static FunctionConfigurationDto ToDto(FunctionConfiguration configuration) => new()
    {
        Id = configuration.Id,
        ProviderType = configuration.ProviderType,
        ConfigurationName = configuration.ConfigurationName,
        Purpose = configuration.Purpose,
        DefaultExecutionMode = configuration.DefaultExecutionMode,
        BaseUrl = configuration.BaseUrl,
        IsEnabled = configuration.IsEnabled,
        CacheTtlMinutes = configuration.CacheTtlMinutes,
        TimeoutSeconds = configuration.TimeoutSeconds,
        MaxRetries = configuration.MaxRetries,
        ProviderSettings = StructuredJson.ParseObject(configuration.ProviderSettings),
        ParameterSchema = StructuredJson.ParseObject(configuration.ParameterSchema),
        Description = configuration.Description,
        CreatedAt = configuration.CreatedAt,
        UpdatedAt = configuration.UpdatedAt
    };
}
