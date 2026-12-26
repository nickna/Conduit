using System.Security.Claims;
using System.Text.Encodings.Web;

using ConduitLLM.Security.Cryptography;
using ConduitLLM.Security.Options;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Admin.Security;

/// <summary>Only explicitly marked endpoints accept a wallet service credential.</summary>
internal static class FundingAuthentication
{
    internal const string Policy = "FundingService";
    internal const string EnvironmentClaim = "FundingEnvironment";

    internal static IServiceCollection AddFundingAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, FundingAuthenticationHandler>(Policy, null);
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy
            .AddAuthenticationSchemes(Policy)
            .RequireAuthenticatedUser()
            .RequireClaim(ClaimTypes.NameIdentifier)
            .RequireClaim(EnvironmentClaim));
        return services;
    }

    internal static bool IsFundingEndpoint(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Any(data => data.Policy == Policy) == true;

    internal static (string ServiceId, string Environment) GetIdentity(ClaimsPrincipal principal)
    {
        var identity = principal.Identities.Single(i => i.AuthenticationType == Policy && i.IsAuthenticated);
        return (identity.FindFirst(ClaimTypes.NameIdentifier)!.Value, identity.FindFirst(EnvironmentClaim)!.Value);
    }
}

/// <summary>Identity and environment are deployment settings, never chosen by a request.</summary>
internal sealed class FundingAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration,
    IOptions<AdminSecurityOptions> securityOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!FundingAuthentication.IsFundingEndpoint(Context))
            return Task.FromResult(AuthenticateResult.NoResult());

        var secret = configuration["CONDUIT_FUNDING_SERVICE_KEY"];
        var serviceId = configuration["CONDUIT_FUNDING_SERVICE_ID"];
        var environment = configuration["CONDUIT_FUNDING_ENVIRONMENT"];
        var authorization = Request.Headers.Authorization;
        var masterHeaders = MasterKeyCredentialReader.GetKeyHeaders(securityOptions.Value.ApiAuth);
        if (!IsIdentifier(serviceId, 50) || !IsIdentifier(environment, 100) ||
            secret is not { Length: >= 32 and <= 512 } ||
            secret.StartsWith("emk_", StringComparison.Ordinal) ||
            secret.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '~' or '+' or '/' or '=')) ||
            ConstantTimeComparer.Equals(secret, MasterKeyCredentialReader.GetConfiguredKey(configuration)) ||
            authorization.Count != 1 || authorization[0] is not string value ||
            !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !ConstantTimeComparer.Equals(value[7..], secret) ||
            Request.Headers.ContainsKey("X-Master-Key") ||
            masterHeaders.Any(h => !h.Equals("Authorization", StringComparison.OrdinalIgnoreCase) && Request.Headers.ContainsKey(h)))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid or missing funding service credential."));
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, serviceId!),
            new Claim(ClaimTypes.Name, serviceId!),
            new Claim(FundingAuthentication.EnvironmentClaim, environment!)
        ], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    private static bool IsIdentifier(string? value, int maxLength) =>
        !string.IsNullOrEmpty(value) && value.Length <= maxLength &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
