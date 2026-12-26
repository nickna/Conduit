using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ConduitLLM.Admin.Security;
using ConduitLLM.Admin.Services;
using ConduitLLM.Admin.Middleware;
using ConduitLLM.Security.Options;
using Microsoft.Extensions.Configuration;

namespace ConduitLLM.Tests.Admin.Integration
{
    [Collection("AdminMasterKeyEnvironment")]
    public class EphemeralMasterKeyIntegrationTests : IDisposable
    {
        private const string FundingPath = "/v1/admin/virtual-key-groups/42/balance-snapshot";
        private const string FundingKey = "unit-test-only-funding-service-credential";
        private readonly TestServer _server;
        private readonly HttpClient _client;
        private readonly IServiceProvider _serviceProvider;

        public EphemeralMasterKeyIntegrationTests()
        {
            var hostBuilder = new HostBuilder()
                .ConfigureWebHost(webHost =>
                {
                    webHost.UseTestServer();
                    webHost.ConfigureServices(services =>
                    {
                        // Set up master key
                        Environment.SetEnvironmentVariable("CONDUIT_API_TO_API_BACKEND_AUTH_KEY", "test-master-key");

                        // Add required services
                        services.AddDistributedMemoryCache(); // Use in-memory cache for testing
                        services.AddMemoryCache();
                        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                            .AddInMemoryCollection(new Dictionary<string, string?>
                            {
                                ["CONDUIT_FUNDING_SERVICE_ID"] = "wallet-worker",
                                ["CONDUIT_FUNDING_ENVIRONMENT"] = "test",
                                ["CONDUIT_FUNDING_SERVICE_KEY"] = FundingKey
                            }).Build());
                        services.Configure<AdminSecurityOptions>(options =>
                        {
                            options.ApiAuth.ApiKeyHeader = "X-Custom-Key";
                            options.ApiAuth.AlternativeHeaders = ["X-API-Key", "X-Master-Key"];
                            options.FailedAuth.Enabled = false;
                            options.RateLimiting.Enabled = false;
                            options.IpFiltering.Enabled = false;
                        });
                        services.AddSingleton<ConduitLLM.Security.Interfaces.ISecurityService, SecurityService>();
                        services.AddSingleton<IEphemeralMasterKeyService, EphemeralMasterKeyService>();
                        
                        // Add authentication
                        services.AddAuthentication("MasterKey")
                            .AddScheme<MasterKeyAuthenticationSchemeOptions, MasterKeyAuthenticationHandler>("MasterKey", null);

                        services.AddFundingAuthentication();

                        // Add authorization
                        services.AddAuthorization(options =>
                        {
                            options.AddPolicy("MasterKeyPolicy", policy =>
                                policy.Requirements.Add(new MasterKeyRequirement()));
                        });
                        services.AddSingleton<IAuthorizationHandler, MasterKeyAuthorizationHandler>();

                        services.AddControllers();
                        services.AddLogging();
                    });
                    webHost.Configure(app =>
                    {
                        app.UseRouting();
                        app.UseAdminSecurity();
                        app.UseMiddleware<EphemeralMasterKeyCleanupMiddleware>();
                        app.UseAuthentication();
                        app.UseAuthorization();
                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.MapControllers();
                            endpoints.MapGet(FundingPath, (HttpContext context) =>
                            {
                                var (serviceId, environment) = FundingAuthentication.GetIdentity(context.User);
                                Assert.False(context.User.HasClaim("MasterKey", "true"));
                                return Results.Text($"{serviceId}/{environment}");
                            }).RequireAuthorization(FundingAuthentication.Policy);
                        });
                    });
                });

            var host = hostBuilder.Start();
            _server = host.GetTestServer();
            _client = _server.CreateClient();
            _serviceProvider = _server.Services;
        }

        [Theory]
        [InlineData("X-Custom-Key", "")]
        [InlineData("X-API-Key", "")]
        [InlineData("X-Master-Key", "")]
        [InlineData("Authorization", "Bearer ")]
        public async Task EphemeralMasterKey_FullFlow_WorksCorrectly(string header, string prefix)
        {
            // Step 1: Generate ephemeral master key
            var ephemeralKeyService = _serviceProvider.GetRequiredService<IEphemeralMasterKeyService>();
            var keyResponse = await ephemeralKeyService.CreateEphemeralMasterKeyAsync();
            
            Assert.NotNull(keyResponse);
            Assert.StartsWith("emk_", keyResponse.EphemeralMasterKey);

            // Step 2: Use ephemeral key to access protected endpoint
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request.Headers.Add(header, prefix + keyResponse.EphemeralMasterKey);

            var response = await _client.SendAsync(request);

            // Step 3: Verify response
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(await ephemeralKeyService.KeyExistsAsync(keyResponse.EphemeralMasterKey));

            // Step 4: Verify key is consumed (second use should fail)
            var secondRequest = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            secondRequest.Headers.Add(header, prefix + keyResponse.EphemeralMasterKey);

            var secondResponse = await _client.SendAsync(secondRequest);
            Assert.Equal(HttpStatusCode.Unauthorized, secondResponse.StatusCode);
        }

        [Theory]
        [InlineData("X-Custom-Key", "")]
        [InlineData("X-API-Key", "")]
        [InlineData("X-Master-Key", "")]
        [InlineData("Authorization", "Bearer ")]
        [InlineData("Authorization", "bEaReR   ")]
        public async Task RegularMasterKey_CanBeReused(string header, string prefix)
        {
            // First request with master key
            var request1 = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request1.Headers.Add(header, prefix + "test-master-key");

            var response1 = await _client.SendAsync(request1);
            Assert.Equal(HttpStatusCode.OK, response1.StatusCode);

            // Second request with same master key
            var request2 = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request2.Headers.Add(header, prefix + "test-master-key");

            var response2 = await _client.SendAsync(request2);
            Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
        }

        [Fact]
        public async Task InvalidEphemeralKey_ReturnsUnauthorized()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request.Headers.Add("X-Master-Key", "emk_invalid_key_that_doesnt_exist");

            var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task NoKey_ReturnsUnauthorized()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            // No key header

            var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Theory]
        [InlineData("Bearer wrong-key")]
        [InlineData("Bearer emk_unknown")]
        [InlineData("Bearer")]
        [InlineData("Bearer ")]
        [InlineData("Basic test-master-key")]
        public async Task InvalidAuthorization_ReturnsUnauthorized(string authorization)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request.Headers.TryAddWithoutValidation("Authorization", authorization);

            using var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task InvalidPrimaryHeader_DoesNotFallBackToBearer()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            request.Headers.Add("X-Custom-Key", "wrong-key");
            request.Headers.Add("Authorization", "Bearer test-master-key");

            using var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task FundingCredential_OnlyAuthenticatesItsOwnRoutesWithConfiguredIdentity()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, FundingPath);
            request.Headers.Add("Authorization", $"Bearer {FundingKey}");
            request.Headers.Add("X-Service-Id", "other-service");
            request.Headers.Add("X-Environment", "production");
            using var success = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, success.StatusCode);
            Assert.Equal("wallet-worker/test", await success.Content.ReadAsStringAsync());

            using var admin = new HttpRequestMessage(HttpMethod.Get, "/api/test");
            admin.Headers.Add("Authorization", $"Bearer {FundingKey}");
            using var denied = await _client.SendAsync(admin);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("X-Master-Key", "test-master-key")]
        [InlineData("Authorization", "Bearer test-master-key")]
        [InlineData("Authorization", "Bearer unrelated-token")]
        [InlineData("Authorization", "Basic " + FundingKey)]
        [InlineData("X-API-Key", FundingKey)]
        public async Task FundingRoute_RejectsMissingWrongOrAdministrativeCredentials(string? header, string? value)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, FundingPath);
            if (header != null) request.Headers.Add(header, value);
            using var response = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task FundingRoute_RejectsEphemeralAndMixedCredentialsWithoutConsumingTheKey()
        {
            var keys = _serviceProvider.GetRequiredService<IEphemeralMasterKeyService>();
            var ephemeral = (await keys.CreateEphemeralMasterKeyAsync()).EphemeralMasterKey;
            foreach (var mixed in new[] { false, true })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, FundingPath);
                request.Headers.Add("X-Custom-Key", ephemeral);
                if (mixed) request.Headers.Add("Authorization", $"Bearer {FundingKey}");
                using var denied = await _client.SendAsync(request);
                Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
                Assert.True(await keys.KeyExistsAsync(ephemeral));
            }
        }

        [Theory]
        [InlineData("CONDUIT_FUNDING_SERVICE_KEY", null)]
        [InlineData("CONDUIT_FUNDING_SERVICE_KEY", "too-short")]
        [InlineData("CONDUIT_FUNDING_ENVIRONMENT", null)]
        [InlineData("CONDUIT_FUNDING_SERVICE_ID", "bad id")]
        public async Task FundingRoute_IncompleteConfiguration_FailsClosed(string setting, string? configured)
        {
            _serviceProvider.GetRequiredService<IConfiguration>()[setting] = configured;
            using var request = new HttpRequestMessage(HttpMethod.Get, FundingPath);
            var key = setting == "CONDUIT_FUNDING_SERVICE_KEY" ? configured ?? FundingKey : FundingKey;
            request.Headers.Add("Authorization", $"Bearer {key}");
            using var denied = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("CONDUIT_API_TO_API_BACKEND_AUTH_KEY", null);
            _client?.Dispose();
            _server?.Dispose();
        }
    }

    // Test controller for integration tests
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "MasterKeyPolicy")]
    public class TestController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            return Ok(new { message = "Success" });
        }
    }

}
