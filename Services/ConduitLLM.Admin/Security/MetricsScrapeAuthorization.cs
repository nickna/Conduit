using ConduitLLM.Core.Utilities;
using ConduitLLM.Security.Cryptography;

namespace ConduitLLM.Admin.Security;

internal static class MetricsScrapeAuthorization
{
    // Only the Prometheus middleware serves this exact private GET. Never grant
    // the scrape credential a master-key identity or access to the JSON /metrics/ API.
    internal static bool IsAuthorized(HttpContext context, IConfiguration configuration)
    {
        if (context.Request.Path.Value != "/metrics" || !HttpMethods.IsGet(context.Request.Method) ||
            !IpAddressHelper.IsPrivateNetworkRequest(context))
            return false;

        var key = configuration["AdminApi:MetricsKey"];
        return !string.IsNullOrWhiteSpace(key) && key.Length >= 32 &&
               context.Request.Headers.TryGetValue("X-Conduit-Metrics-Key", out var supplied) &&
               supplied.Count == 1 && ConstantTimeComparer.Equals(supplied.ToString(), key);
    }
}
