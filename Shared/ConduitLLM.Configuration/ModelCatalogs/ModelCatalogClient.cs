using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ConduitLLM.Configuration.Models;

namespace ConduitLLM.Configuration.ModelCatalogs;

/// <summary>Retrieves a selected, internally consistent snapshot before any database work starts.</summary>
public sealed class ModelCatalogClient(HttpClient client) : IModelCatalogClient
{
    private const int MaxManifestBytes = 128 * 1024;
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxModels = 10_000;
    private static readonly ModelCatalogJsonContext Json = ModelCatalogJsonContext.Default;

    public async Task<CatalogManifest> GetManifestAsync(CancellationToken cancellationToken)
    {
        var manifest = await ReadAsync("manifest.json", null, Json.CatalogManifest, cancellationToken);
        if (manifest.SchemaVersion != 1 || !ValidText(manifest.CatalogVersion, 128) ||
            manifest.PublishedAt == default || manifest.Providers.Length == 0 ||
            manifest.Providers.Length > ProviderTypeCatalog.ConfigurableTypes.Count)
            throw new InvalidDataException("Invalid catalog manifest or unsupported schema version.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var provider in manifest.Providers)
        {
            if (provider is null || !ProviderTypeCatalog.IsConfigurable((ProviderType)provider.ProviderType) ||
                provider.Id != ((ProviderType)provider.ProviderType).ToString().ToLowerInvariant() ||
                !ids.Add(provider.Id) || !ValidText(provider.Name, 128) || provider.ModelCount is <= 0 or > MaxModels ||
                !ValidReference(provider.Models, $"providers/{provider.Id}/models.json") ||
                !ValidReference(provider.Pricing, $"providers/{provider.Id}/pricing.json"))
                throw new InvalidDataException("Invalid catalog provider, model count or file reference.");
        }
        return manifest;
    }

    public async Task<CatalogSnapshot> LoadAsync(string[] providers, string mode, CancellationToken cancellationToken)
    {
        if (mode is not ("all" or "pricing" or "models"))
            throw new ArgumentException("Expected all, pricing or models.", nameof(mode));
        if (providers is not { Length: > 0 } || providers.Length > ProviderTypeCatalog.ConfigurableTypes.Count ||
            providers.Any(string.IsNullOrWhiteSpace) || providers.Distinct(StringComparer.Ordinal).Count() != providers.Length)
            throw new ArgumentException("Select one or more distinct providers.", nameof(providers));

        var manifest = await GetManifestAsync(cancellationToken);
        var selected = manifest.Providers.Where(p => providers.Contains(p.Id, StringComparer.Ordinal)).ToArray();
        if (selected.Length != providers.Length)
            throw new ArgumentException("An unknown catalog provider was selected.", nameof(providers));
        if (selected.Sum(p => p.ModelCount) > MaxModels)
            throw new InvalidDataException("Selected catalog exceeds the model limit.");

        var catalogs = new List<ProviderCatalog>(selected.Length);
        foreach (var provider in selected)
        {
            var configuration = new ProviderCatalogConfiguration { ProviderType = provider.ProviderType };
            Dictionary<string, ProviderCatalogModel> models = new(StringComparer.Ordinal);
            Dictionary<string, CatalogPrice> prices = new(StringComparer.Ordinal);
            if (mode != "pricing")
            {
                var file = provider.Models;
                var data = await ReadAsync(file.Path, file.Sha256, Json.ProviderModelsDocument, cancellationToken);
                ValidateEntries(provider, data.SchemaVersion, data.Provider, data.Models, ValidModel);
                // ModelAuthors.WebsiteUrl is varchar(500), while Models.ModelCardUrl is text.
                if (!ValidText(data.WebsiteUrl, 500) || !ValidUrl(data.WebsiteUrl) || !ValidUrl(data.ModelCardUrl))
                    throw new InvalidDataException($"Invalid website or model card URL for {provider.Id}.");
                configuration.WebsiteUrl = data.WebsiteUrl;
                configuration.ModelCardUrl = data.ModelCardUrl;
                configuration.SupportsAudio = data.SupportsAudio;
                models = data.Models;
            }
            if (mode != "models")
            {
                var file = provider.Pricing;
                var data = await ReadAsync(file.Path, file.Sha256, Json.ProviderPricingDocument, cancellationToken);
                ValidateEntries(provider, data.SchemaVersion, data.Provider, data.Models, ValidPrice);
                if (data.Currency != "USD")
                    throw new InvalidDataException($"Unsupported currency for {provider.Id}.");
                prices = data.Models;
            }
            if (mode == "all" && !models.Keys.All(prices.ContainsKey))
                throw new InvalidDataException($"Model and pricing identifiers differ for {provider.Id}.");

            catalogs.Add(new ProviderCatalog(provider.Id, configuration, models, prices));
        }
        return new CatalogSnapshot(manifest, catalogs);
    }

    private async Task<T> ReadAsync<T>(
        string path, string? sha256, JsonTypeInfo<T> type, CancellationToken cancellationToken) where T : class
    {
        var limit = sha256 is null ? MaxManifestBytes : MaxFileBytes;
        // ResponseHeadersRead stops the HttpClient timeout after headers. Bound the body read as well.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(client.Timeout);
        using var response = await client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        try
        {
            if (response.Content.Headers.ContentLength > limit)
                throw new InvalidDataException($"Catalog file exceeds the size limit for {path}.");
            await response.Content.LoadIntoBufferAsync(limit, timeout.Token);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (bytes.Length > limit || (sha256 is not null && Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha256))
                throw new InvalidDataException($"Size or SHA-256 mismatch for {path}.");
            return JsonSerializer.Deserialize(bytes, type) ?? throw new InvalidDataException($"Empty catalog file {path}.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new InvalidDataException($"Catalog file exceeds the size limit for {path}.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid catalog JSON in {path}.", ex);
        }
    }

    private static bool ValidReference(CatalogFile file, string expectedPath) =>
        file.Path == expectedPath && file.Sha256.Length == 64 &&
        file.Sha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool ValidText(string value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

    private static bool ValidUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;

    private static void ValidateEntries<T>(CatalogManifestProvider provider, int version, string id,
        Dictionary<string, T> entries, Func<T, bool> validate)
    {
        if (version != 1 || id != provider.Id || entries.Count != provider.ModelCount)
            throw new InvalidDataException($"Invalid version, provider or model count for {provider.Id}.");
        foreach (var (key, entry) in entries)
            if (!ValidText(key, 200) || key.Any(char.IsWhiteSpace) || entry is null || !validate(entry))
                throw new InvalidDataException($"Invalid model or pricing entry for {provider.Id}.");
    }

    private static bool ValidModel(ProviderCatalogModel model) =>
        ValidText(model.Name, 512) && ValidText(model.Family, 512) && ValidText(model.Series, 512) &&
        ValidText(model.Owner, 100) && model.MaxInputTokens >= 0 && model.MaxOutputTokens >= 0 &&
        model.SpeedTokensPerSec is not < 0 && model.Notes?.Contains('\0') != true &&
        model.CapabilitiesLastVerifiedAt is null or { Kind: DateTimeKind.Utc } &&
        ValidModalities(model.InputModalities) && ValidModalities(model.OutputModalities);

    private static bool ValidModalities(IReadOnlyList<string>? values) =>
        values is not null && values.All(m => m is not null && ModelModalities.IsKnown(m) &&
            m == m.ToLowerInvariant()) && values.Distinct(StringComparer.Ordinal).Count() == values.Count;

    private static bool ValidPrice(CatalogPrice price)
    {
        if (price.Status is "free" or "dynamic" or "unavailable")
            return price is { PricingModel: null, Rates: null };
        if (price.Status != "priced" || price.PricingModel != "standard" || price.Rates is not { } rates)
            return false;

        if (rates.InputPerMillionTokens is not null || rates.OutputPerMillionTokens is not null ||
            rates.CachedInputPerMillionTokens is not null)
            return rates.InputPerMillionTokens is decimal input && rates.OutputPerMillionTokens is decimal output &&
                (input > 0 || output > 0) && ValidTokenRate(input) && ValidTokenRate(output) &&
                (rates.CachedInputPerMillionTokens is not decimal cached || ValidTokenRate(cached)) &&
                rates is { EmbeddingPerMillionTokens: null, AudioPerMinute: null, AudioPerThousandCharacters: null };

        return rates switch
        {
            { EmbeddingPerMillionTokens: decimal embedding, AudioPerMinute: null, AudioPerThousandCharacters: null } =>
                embedding > 0 && ValidTokenRate(embedding),
            { EmbeddingPerMillionTokens: null, AudioPerMinute: decimal minute, AudioPerThousandCharacters: null } =>
                ValidAudioRate(minute),
            { EmbeddingPerMillionTokens: null, AudioPerMinute: null, AudioPerThousandCharacters: decimal characters } =>
                ValidAudioRate(characters),
            _ => false
        };
    }

    private static bool ValidTokenRate(decimal value) =>
        value is >= 0 and < 100_000_000m && decimal.Round(value, 10) == value;

    private static bool ValidAudioRate(decimal value) =>
        value is > 0 and < 10_000_000_000m && decimal.Round(value, 8) == value;
}
