using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Tests.Gateway;

[Trait("Category", "Unit")]
[Trait("Component", "Gateway")]
public sealed class GatewayCorsTests
{
    private const string WebAdmin = "https://admin.example.com";
    private static readonly string[] LocalOrigins =
    [
        "http://localhost:3000", "http://localhost:5001", "http://webadmin:8080",
        "http://localhost:8080", "http://127.0.0.1:5001"
    ];

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(WebAdmin)]
    public void SecurityServices_UsesConfiguredOriginsOrLocalDefaults(string origin)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        using var configuration = builder.Configuration;
        configuration.Sources.Clear();
        configuration.AddInMemoryCollection();
        if (origin != null)
            configuration["GatewayApi:AllowedOrigins:0"] = origin;

        global::Program.ConfigureSecurityServices(builder);
        using var services = builder.Services.BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<CorsOptions>>().Value;
        var policy = options.GetPolicy(options.DefaultPolicyName);
        Assert.NotNull(policy);
        Assert.True(policy.SupportsCredentials);
        Assert.Equivalent(new[] { "Retry-After", "X-RateLimit-Scope", "Function-Execution-Id", "X-Request-Id" },
            policy.ExposedHeaders, strict: true);

        var configured = origin == WebAdmin;
        Assert.Equal(configured, policy.IsOriginAllowed(WebAdmin));
        Assert.False(policy.IsOriginAllowed("https://unknown.example.com"));
        foreach (var local in LocalOrigins)
            Assert.Equal(!configured, policy.IsOriginAllowed(local));
    }
}
