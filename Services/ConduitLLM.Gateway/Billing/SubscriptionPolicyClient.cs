using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Billing;

/// <summary>Resolve the current paid tier once per admission, never from a virtual-key cache.</summary>
internal sealed class SubscriptionPolicyClient(HttpClient client, IConfiguration settings) : IDisposable
{
    private const string OriginSetting = "CONDUIT_BILLING_POLICY_BASE_URL";
    private const string KeySetting = "CONDUIT_BILLING_POLICY_KEY";

    internal static void Register(IServiceCollection services, IConfiguration configuration)
    {
        // A partially installed integration must not silently charge everyone the full rate.
        services.PostConfigure<BillingAdmissionOptions>(options =>
            options.RequireSubscriptionPolicy |= configuration[OriginSetting] is not null || configuration[KeySetting] is not null);

        services.AddHttpClient<SubscriptionPolicyClient>(http =>
        {
            http.Timeout = TimeSpan.FromSeconds(2);
            http.MaxResponseContentBufferSize = 8192;
        })
        .RemoveAllLoggers()
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        });
    }

    public async Task<SubscriptionTierPolicy?> ReadAsync(FundingAdmission account, CancellationToken ct)
    {
        var key = settings[KeySetting];
        if (account.Binding is not { Version: > 0 } binding || account.GroupId <= 0 ||
            string.IsNullOrWhiteSpace(account.Environment) || string.IsNullOrWhiteSpace(binding.Id) ||
            string.IsNullOrWhiteSpace(binding.ExternalGroupId) ||
            key is not { Length: >= 32 and <= 512 } ||
            key.StartsWith("emk_", StringComparison.Ordinal) ||
            key == settings["CONDUIT_API_TO_API_BACKEND_AUTH_KEY"] || key == settings["CONDUIT_FUNDING_SERVICE_KEY"] ||
            key.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._~+/=-".Contains(c)) ||
            !Uri.TryCreate(settings[OriginSetting], UriKind.Absolute, out var origin) ||
            !(origin.Scheme == Uri.UriSchemeHttps || (origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)) ||
            origin.AbsolutePath != "/" || origin.UserInfo != "" || origin.Query != "" || origin.Fragment != "")
        {
            return null;
        }

        var group = account.GroupId.ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, "/api/internal/billing-policy/" + group));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.OK || response.Headers.CacheControl?.NoStore != true)
            return null;

        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct),
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 });
        var row = document.RootElement;
        if (row.GetProperty("schemaVersion").GetInt32() != 1 ||
            row.GetProperty("groupId").GetInt32() != account.GroupId ||
            row.GetProperty("environment").GetString() != account.Environment ||
            row.GetProperty("bindingId").GetString() != binding.Id ||
            row.GetProperty("bindingVersion").GetString() != binding.Version.ToString(CultureInfo.InvariantCulture) ||
            row.GetProperty("externalGroupId").GetString() != binding.ExternalGroupId)
        {
            return null;
        }

        // The immutable policy verifies all three fields as a single supported tariff.
        return new SubscriptionTierPolicy(row.GetProperty("tier").GetString() ?? "",
            row.GetProperty("usageDiscountPct").GetInt32(), row.GetProperty("requestsPerMinute").GetInt32());
    }

    public void Dispose() => client.Dispose();
}
