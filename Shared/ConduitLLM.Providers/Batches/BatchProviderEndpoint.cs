using System.Security.Cryptography;
using System.Text;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Configuration;

namespace ConduitLLM.Providers.Batches;

/// <summary>Fingerprint the same immutable URI and header values the HTTP client will actually use.</summary>
internal sealed record BatchProviderEndpoint(
    BatchProviderAccount Account, Uri BaseUri, IReadOnlyList<KeyValuePair<string, string>> Headers)
{
    internal static BatchProviderEndpoint Resolve(Provider provider, ProviderKeyCredential credential)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(credential);
        _ = BatchProviderCatalog.Get(provider.ProviderType);
        if (!provider.IsEnabled || !credential.IsEnabled || credential.ProviderId != provider.Id ||
            string.IsNullOrWhiteSpace(credential.ApiKey))
            throw new ConfigurationException("An enabled batch provider and its selected credential are required.");

        string address;
        try
        {
            address = string.IsNullOrWhiteSpace(credential.BaseUrl)
                ? ProviderConfigurationRegistry.ResolveBaseUrl(provider) : credential.BaseUrl;
        }
        catch (InvalidOperationException)
        {
            throw new ConfigurationException("The configured batch service root could not be resolved.");
        }
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new ConfigurationException("The batch base URL must be an HTTP(S) service root without credentials, query or fragment.");

        var headers = ProviderConfigurationRegistry.GetHeaderSettings(provider.ProviderType, provider.Settings);
        if (headers.Any(h => h.Value.Any(c => c < ' ' || c > '~')))
            throw new ConfigurationException("A batch provider account header is invalid.");

        // v1 uses length-prefixed UTF-8 strings. Keep the format stable across deployments.
        // Provider, credential and group IDs are pinned separately. Excluding key material
        // permits a replacement key for the same operator-managed upstream account.
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("batch-account-v1");
            writer.Write(uri.AbsoluteUri);
            foreach (var header in headers.OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase))
            {
                writer.Write(header.Key.ToLowerInvariant());
                writer.Write(header.Value);
            }
        }
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
        return new(new(provider.Id, provider.ProviderType, credential.Id, credential.ProviderAccountGroup, fingerprint), uri, headers);
    }
}
