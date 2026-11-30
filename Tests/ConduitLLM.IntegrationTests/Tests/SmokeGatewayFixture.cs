using System.Net.Http.Headers;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.Redis;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed class SmokeGatewayFixture : IAsyncLifetime
{
    private RedisContainer? _redis;
    private EnvironmentScope? _environment;
    private WebApplication? _upstream;
    private SmokeGatewayFactory? _factory;

    internal GatewayInvocationCounters Counters { get; } = new();
    internal HttpClient Client { get; private set; } = null!;
    internal IRequestLogService RequestLogs => _factory!.Services.GetRequiredService<IRequestLogService>();
    internal ICostCalculationService Costs => _factory!.Services.GetRequiredService<ICostCalculationService>();
    // Tests in this collection run serially. Each transcription test supplies its upstream response.
    internal RequestDelegate Transcribe { get; set; } = _ => throw new InvalidOperationException("Unexpected transcription request.");

    public async Task InitializeAsync()
    {
        var redisConnectionString = Environment.GetEnvironmentVariable("TEST_REDIS_CONNECTION");
        if (string.IsNullOrWhiteSpace(redisConnectionString))
        {
            _redis = new RedisBuilder("redis:7.4-alpine").Build();
            await _redis.StartAsync();
            redisConnectionString = _redis.GetConnectionString();
        }

        _environment = new EnvironmentScope(new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Test",
            ["CONDUIT_CUSTOMER_MODE"] = "External",
            ["CONDUIT_MIGRATION_MODE"] = "Skip",
            ["ConduitLLM__Messaging__Backend"] = "Wolverine",
            ["ConduitLLM__Messaging__Wolverine__Transport"] = "InMemory",
            ["BillingAdmission__Mode"] = "Off",
            ["UsageTracking__GracefulShutdownSeconds"] = "5",
            ["Logging__EventLog__LogLevel__Default"] = "None",
            ["DATABASE_URL"] = "postgresql://smoke:smoke@127.0.0.1:1/conduit_sdk_smoke",
            ["REDIS_URL"] = null,
            ["CONDUIT_REDIS_CONNECTION_STRING"] = redisConnectionString
        });

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _upstream = builder.Build();
        _upstream.MapPost("/v1/audio/transcriptions", (HttpContext context) => Transcribe(context));
        await _upstream.StartAsync();

        _factory = new SmokeGatewayFactory(Counters, _upstream.Urls.Single() + "/v1");
        _factory.UseKestrel(0);
        Client = _factory.CreateClient();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "smoke-key");
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        if (_upstream is not null)
            await _upstream.DisposeAsync();
        _environment?.Dispose();
        if (_redis is not null)
            await _redis.DisposeAsync();
    }

    internal static async Task WriteDeltaAsync(HttpContext context)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        Assert.Equal("gpt-4o-transcribe", form["model"].ToString());
        Assert.Equal("true", form["stream"].ToString());
        Assert.Equal("sample.wav", form.Files.GetFile("file")?.FileName);
        context.Response.ContentType = "text/event-stream";
        await context.Response.WriteAsync("data: {\"type\":\"transcript.text.delta\",\"delta\":\"hello\"}\n\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    internal static Task WriteDoneAsync(HttpContext context) =>
        context.Response.WriteAsync(
            """data: {"type":"transcript.text.done","text":"hello","usage":{"type":"tokens","input_tokens":2,"output_tokens":1,"total_tokens":3}}""" + "\n\n",
            context.RequestAborted);
}
