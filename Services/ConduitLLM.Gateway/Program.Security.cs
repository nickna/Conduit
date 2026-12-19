using Microsoft.AspNetCore.Authorization;

using ConduitLLM.Gateway.Authentication;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Security.Authorization;
using ConduitLLM.Security.Extensions;

public partial class Program
{
    public static void ConfigureSecurityServices(WebApplicationBuilder builder)
    {
        // Configure trusted-proxy forwarded-header processing so the client IP is derived
        // securely (spoof-resistant). No-op unless CONDUIT_TRUSTED_PROXY_ENABLED=true.
        builder.Services.AddTrustedProxyForwardedHeaders(builder.Configuration);

        // Add CORS support for WebAdmin requests
        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                var origins = builder.Configuration.GetSection("GatewayApi:AllowedOrigins")
                    .GetChildren().Select(item => item.Value).OfType<string>()
                    .Where(origin => !string.IsNullOrWhiteSpace(origin)).ToArray();
                if (origins.Length == 0)
                {
                    origins = ["http://localhost:3000", "http://localhost:5001", "http://webadmin:8080",
                        "http://localhost:8080", "http://127.0.0.1:5001"];
                }

                policy.WithOrigins(origins)
                    .WithExposedHeaders("Retry-After", "X-RateLimit-Scope", "Function-Execution-Id", "X-Request-Id")
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .AllowCredentials();  // Enable credentials for auth headers
            });
        });

        // Add Authentication and Authorization
        builder.Services.AddAuthentication("VirtualKey")
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, VirtualKeyAuthenticationHandler>(
                "VirtualKey", options => { })
            .AddScheme<BackendAuthenticationSchemeOptions, BackendAuthenticationHandler>(
                "Backend", options => { });

        builder.Services.AddAuthorization(options =>
        {
            // No default policy - let each controller specify its own requirements
            options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
            
            // Allow endpoints to opt out of authentication with [AllowAnonymous]
            options.FallbackPolicy = null;
            
            // Create a basic authentication-only policy for VirtualKey (same as default)
            options.AddPolicy("VirtualKeyAuthentication", policy =>
            {
                policy.AuthenticationSchemes.Add("VirtualKey");
                policy.RequireAuthenticatedUser();
                // No specific claims required - just authentication
            });
            
            // Add policy for SignalR hubs requiring virtual key authentication with claims
            options.AddPolicy("RequireVirtualKey", policy =>
            {
                policy.AuthenticationSchemes.Add("VirtualKey");
                policy.RequireAuthenticatedUser();
                policy.RequireClaim("VirtualKeyId");
            });
            
            // Add policy for SignalR hubs requiring admin privileges
            options.AddPolicy("RequireAdminVirtualKey", policy =>
            {
                policy.AuthenticationSchemes.Add("VirtualKey");
                policy.RequireAuthenticatedUser();
                policy.RequireClaim("VirtualKeyId");
                policy.RequireClaim("IsAdmin", "true");
            });
            
            // Add policy for admin-only access using backend authentication
            options.AddPolicy("AdminOnly", policy =>
            {
                policy.AuthenticationSchemes.Add("Backend");
                policy.RequireAuthenticatedUser();
            });

            // Add policy for health endpoint access - allows private network OR valid health key
            options.AddPolicy("HealthMonitoring", policy =>
            {
                policy.Requirements.Add(new HealthKeyRequirement());
            });
        });

        // Register the health key authorization handler
        builder.Services.AddSingleton<IAuthorizationHandler, HealthKeyAuthorizationHandler>();
    }
}
