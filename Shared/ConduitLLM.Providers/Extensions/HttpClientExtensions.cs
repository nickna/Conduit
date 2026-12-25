using ConduitLLM.Configuration;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Policies;
using ConduitLLM.Providers.Configuration;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Polly;

namespace ConduitLLM.Providers.Extensions;

/// <summary>
/// Extension methods for registering LLM provider HttpClient instances with resilience policies.
/// </summary>
public static class HttpClientExtensions
{
    /// <summary>
    /// Adds HttpClient registration with retry policies for all LLM provider clients.
    /// </summary>
    /// <remarks>
    /// Registers the exact named clients that <c>BaseLLMClient.CreateHttpClient</c> requests at
    /// runtime (via <see cref="ProviderHttpClientNames"/>). Only safe reads get retries:
    /// every provider client already enforces <c>HttpClient.Timeout</c> (120s), and a Polly
    /// timeout here would tighten that to 100s for long operations like image generation.
    /// Auth-verification and video clients have no interactive retry policy.
    /// </remarks>
    /// <param name="services">The IServiceCollection to add services to</param>
    /// <returns>The service collection for chaining</returns>
    public static IServiceCollection AddLLMProviderHttpClients(this IServiceCollection services)
    {
        // Configure retry options from configuration
        services.AddOptions<ProviderRetryOptions>()
            .BindConfiguration(ProviderRetryOptions.SectionName);

        // A lost create response can represent a billable job. Workers schedule reads
        // and reconcile ambiguous creates. Never attach the interactive retry policy.
        services.AddHttpClient(ProviderHttpClientNames.Batch)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            });

        // A 307 or 308 can resend a POST inside the primary handler, below Polly.
        services.AddHttpClient(ProviderHttpClientNames.Auth(ProviderType.Vertex))
            .ConfigurePrimaryHttpMessageHandler(NoRedirects);
        services.AddHttpClient(ProviderHttpClientNames.Video(ProviderType.MiniMax))
            .ConfigurePrimaryHttpMessageHandler(NoRedirects)
            .AddHttpMessageHandler(() => new ProviderPostAttempt.Handler());

        foreach (var providerType in ProviderHttpClientNames.RegisteredTypes)
        {
            services.AddHttpClient(ProviderHttpClientNames.Chat(providerType))
                .ConfigurePrimaryHttpMessageHandler(NoRedirects)
                .AddHttpMessageHandler(() => new ProviderPostAttempt.Handler())
                .AddProviderRetryPolicy();
        }

        return services;
    }

    private static SocketsHttpHandler NoRedirects() => new() { AllowAutoRedirect = false };

    /// <summary>
    /// Adds the retry resilience policy (with error tracking when available) to an HttpClient.
    /// Uses configuration from ProviderRetryOptions.
    /// </summary>
    /// <remarks>
    /// Deliberately does not attach a Polly timeout policy: provider clients set
    /// <c>HttpClient.Timeout</c> themselves (<c>BaseLLMClient.ConfigureHttpClient</c>), and that
    /// timeout spans the whole handler chain including retries.
    /// </remarks>
    /// <param name="builder">The HttpClient builder</param>
    /// <returns>The HttpClient builder for chaining</returns>
    public static IHttpClientBuilder AddProviderRetryPolicy(this IHttpClientBuilder builder)
    {
        var singleAttempt = Policy.NoOpAsync<HttpResponseMessage>();
        return builder
            .AddPolicyHandler((provider, request) =>
            {
                // A provider may have charged for the request before the response was lost.
                if (!HttpRetryPolicies.IsSafeProviderMethod(request.Method))
                {
                    return singleAttempt;
                }

                var logger = provider.GetService<ILogger<ILLMClient>>();
                var retryOptions = provider.GetService<IOptions<ProviderRetryOptions>>()?.Value
                    ?? new ProviderRetryOptions();

                // Use error tracking retry policy if error tracking service is available
                var errorTracker = provider.GetService<IProviderErrorTrackingService>();
                if (errorTracker != null)
                {
                    return ResiliencePolicies.GetRetryPolicyWithErrorTracking(
                        provider,
                        retryOptions.MaxRetries,
                        TimeSpan.FromSeconds(retryOptions.InitialDelaySeconds),
                        TimeSpan.FromSeconds(retryOptions.MaxDelaySeconds));
                }

                // Fall back to standard retry policy if error tracking is not available
                return ResiliencePolicies.GetRetryPolicy(
                    retryOptions.MaxRetries,
                    TimeSpan.FromSeconds(retryOptions.InitialDelaySeconds),
                    TimeSpan.FromSeconds(retryOptions.MaxDelaySeconds),
                    retryOptions.EnableRetryLogging ? logger : null);
            });
    }
}
