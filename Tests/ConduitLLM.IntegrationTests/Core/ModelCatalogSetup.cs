using ConduitLLM.Configuration;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.IntegrationTests.Core;

/// <summary>
/// Ensures the configured test model is available without downloading a catalog.
/// </summary>
public static class ModelCatalogSetup
{
    // Concurrent test classes may both need the same provider identifier on a fresh database.
    private static readonly SemaphoreSlim SetupLock = new(1, 1);

    public static async Task<int> ResolveAssociationAsync(
        ConduitApiClient apiClient,
        int providerId,
        string providerType,
        string modelAlias,
        ModelConfig model,
        ILogger logger)
    {
        await SetupLock.WaitAsync();
        try
        {
            var resolution = await PreviewAsync(apiClient, providerId, modelAlias, model.Actual);
            if (resolution.ModelProviderTypeAssociationId is int associationId)
                return associationId;

            if (resolution.ErrorType is not ("associationNotFound" or "associationProviderMismatch"))
                throw new InvalidOperationException(
                    $"Cannot resolve '{model.Actual}': {resolution.ErrorType} {resolution.ErrorMessage}");

            if (!Enum.TryParse<ProviderType>(providerType, true, out var provider) ||
                !ProviderTypeCatalog.IsConfigurable(provider))
                throw new InvalidOperationException($"Unknown provider type '{providerType}'.");

            logger.LogInformation("Creating fixture for {Provider}/{Identifier}", provider, model.Actual);
            var authorId = await CreateAsync(apiClient, "model-authors", new { name = modelAlias });
            var modelSeriesId = await CreateAsync(apiClient, "model-series", new { name = modelAlias, authorId });
            var modelId = await CreateAsync(apiClient, "models", new
            {
                name = modelAlias,
                modelSeriesId,
                supportsChat = model.Capabilities.Chat,
                supportsStreaming = model.Capabilities.Streaming,
                supportsVision = model.Capabilities.Multimodal
            });
            return await CreateAsync(apiClient, $"models/{modelId}/identifiers", new
            {
                identifier = model.Actual,
                provider = (int)provider,
                isPrimary = true
            });
        }
        finally
        {
            SetupLock.Release();
        }
    }

    private static async Task<BulkMappingResolution> PreviewAsync(
        ConduitApiClient apiClient, int providerId, string modelAlias, string providerModelId)
    {
        var previewResponse = await apiClient.AdminPostAsync<BulkMappingPreviewResponse>(
            "/v1/admin/model-provider-mappings/bulk/preview",
            new BulkMappingPreviewRequest
            {
                Mappings = new List<BulkMappingItem>
                {
                    new()
                    {
                        ModelAlias = modelAlias,
                        ProviderId = providerId,
                        ProviderModelId = providerModelId
                    }
                }
            });

        if (!previewResponse.Success || previewResponse.Data == null)
        {
            throw new InvalidOperationException($"Bulk mapping preview failed: {previewResponse.Error}");
        }

        return previewResponse.Data.Items.Single();
    }

    private sealed record Created(int Id);

    private static async Task<int> CreateAsync(ConduitApiClient client, string resource, object body)
    {
        var result = await client.AdminPostAsync<Created>($"/v1/admin/{resource}", body);
        if (!result.Success || result.Data is not { Id: > 0 })
            throw new InvalidOperationException($"Creating fixture {resource} failed: {result.Error}");
        return result.Data.Id;
    }
}
