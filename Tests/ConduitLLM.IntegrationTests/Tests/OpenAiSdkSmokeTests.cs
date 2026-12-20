using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.BatchTestFixtures;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Audio;
using ConduitLLM.Core.Services;
using ConduitLLM.Providers.OpenAI;
using ConduitLLM.Security.Interfaces;
using ConduitLLM.Security.Models;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("OpenAiSdkSmoke")]
public sealed class OpenAiSdkSmokeTests(SmokeGatewayFixture gateway)
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);
    private static readonly string[] ExpectedOperations =
    [
        "models.list", "models.retrieve", "chat.create", "chat.stream", "chat.modernOptions",
        "responses.create", "responses.stream", "embeddings", "images", "images.stream", "speech", "transcriptions.stream",
        "files.create", "files.list", "files.content", "files.delete",
        "batches.create", "batches.list", "batches.retrieve", "batches.cancel"
    ];

    private void ConfigureImageStream()
    {
        gateway.GenerateImage = async context =>
        {
            gateway.Counters.Increment("images.stream");
            await SmokeGatewayFixture.WritePartialImageAsync(context);
            await SmokeGatewayFixture.WriteCompletedImageAsync(context);
        };
    }

    [Theory]
    [InlineData("node", "node-beta.mjs")]
    [InlineData("python", "python-beta.py")]
    [Trait("Component", "OpenAiSdkSmoke")]
    public async Task Beta_probes_use_only_the_expected_gateway_operations(string sdk, string script)
    {
        ConfigureImageStream();
        gateway.Counters.Reset();
        await RunSdkAsync(sdk, Environment.GetEnvironmentVariable($"CONDUIT_SMOKE_{sdk.ToUpperInvariant()}") ?? sdk,
            script, Path.Combine(FindRepositoryRoot(), "tools", "openapi", "sdk-smoke"),
            new Uri(gateway.Client.BaseAddress!, "/v1").AbsoluteUri,
            new Dictionary<string, string> { ["CONDUIT_SMOKE_IMAGE_STREAM_MODEL"] = "image-stream-model" });

        // The invalid fingerprint must never reach the provider as a second chat call.
        foreach (var operation in new[] { "models.list", "models.retrieve", "chat.create", "chat.stream",
                     "embeddings", "images", "images.stream", "speech" })
            Assert.True(gateway.Counters[operation] == 1, $"Expected one {operation}. Observed {gateway.Counters.Describe()}");
        Assert.Equal(0, gateway.Counters["files.create"]);
        Assert.Equal(0, gateway.Counters["batches.create"]);
    }

    [Fact]
    [Trait("Component", "OpenAiSdkSmoke")]
    public async Task Official_sdks_complete_against_the_real_gateway()
    {
        ConfigureImageStream();
        gateway.Transcribe = async context =>
        {
            gateway.Counters.Increment("transcriptions.stream");
            await SmokeGatewayFixture.WriteDeltaAsync(context);
            await SmokeGatewayFixture.WriteDoneAsync(context);
        };
        var baseUrl = new Uri(gateway.Client.BaseAddress!, "/v1").AbsoluteUri;
        var smokeDirectory = Path.Combine(FindRepositoryRoot(), "tools", "openapi", "sdk-smoke");

        gateway.Counters.Reset();
        await RunSdkAsync(
            "Node",
            Environment.GetEnvironmentVariable("CONDUIT_SMOKE_NODE") ?? "node",
            "node-smoke.mjs",
            smokeDirectory,
            baseUrl);
        AssertOperations(gateway.Counters, "Node");

        gateway.Counters.Reset();
        await RunSdkAsync(
            "Python",
            Environment.GetEnvironmentVariable("CONDUIT_SMOKE_PYTHON") ?? "python",
            "python-smoke.py",
            smokeDirectory,
            baseUrl);
        AssertOperations(gateway.Counters, "Python");

        await AssertStreamDialectsAsync(gateway.Client);
    }

    internal static async Task RunSdkAsync(
        string sdk,
        string executable,
        string script,
        string workingDirectory,
        string baseUrl,
        IReadOnlyDictionary<string, string>? additionalEnvironment = null,
        TimeSpan? processTimeout = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(script);
        startInfo.Environment["CONDUIT_SMOKE_BASE_URL"] = baseUrl;
        startInfo.Environment["CONDUIT_SMOKE_API_KEY"] = "smoke-key";
        startInfo.Environment["CONDUIT_SMOKE_CHAT_MODEL"] = "chat-model";
        startInfo.Environment["CONDUIT_SMOKE_EMBEDDING_MODEL"] = "embedding-model";
        startInfo.Environment["CONDUIT_SMOKE_IMAGE_MODEL"] = "image-model";
        startInfo.Environment["CONDUIT_SMOKE_SPEECH_MODEL"] = "speech-model";
        if (additionalEnvironment != null)
            foreach (var (key, value) in additionalEnvironment) startInfo.Environment[key] = value;

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                Assert.Fail($"{sdk} SDK smoke process could not be started: {executable} {script}");
            }
        }
        catch (Exception exception)
        {
            Assert.Fail($"{sdk} SDK smoke process could not be started: {executable} {script}{Environment.NewLine}{exception}");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var deadline = processTimeout ?? ProcessTimeout;
        using var timeout = new CancellationTokenSource(deadline);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            TryKillProcessTree(process);
            await process.WaitForExitAsync();
            Assert.Fail(BuildProcessFailure(
                sdk,
                $"timed out after {deadline.TotalSeconds:0} seconds",
                await stdoutTask,
                await stderrTask));
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            Assert.Fail(BuildProcessFailure(sdk, $"exited with code {process.ExitCode}", stdout, stderr));
        }
    }

    /// <summary>
    /// Verifies raw SSE framing and usage omission for both chat routes, including
    /// the smoke provider's usage-only frame with null choices.
    /// </summary>
    private static async Task AssertStreamDialectsAsync(HttpClient client)
    {
        const string body = """{"model":"chat-model","messages":[{"role":"user","content":"SDK smoke test"}],"stream":true}""";
        using var standardBody = new StringContent(body, Encoding.UTF8, "application/json");
        using var standard = await client.PostAsync("/v1/chat/completions", standardBody);
        standard.EnsureSuccessStatusCode();
        var standardStream = await standard.Content.ReadAsStringAsync();
        Assert.DoesNotContain("event:", standardStream);
        Assert.EndsWith("data: [DONE]\n\n", standardStream);
        var chunkLines = standardStream.Split('\n').Where(line => line.StartsWith("data: {")).ToArray();
        Assert.NotEmpty(chunkLines);
        foreach (var chunk in chunkLines.Select(line => JsonDocument.Parse(line[6..])))
        {
            using (chunk)
            {
                Assert.Equal("chat.completion.chunk", chunk.RootElement.GetProperty("object").GetString());
                Assert.False(chunk.RootElement.TryGetProperty("usage", out _));
            }
        }

        using var enhancedBody = new StringContent(body, Encoding.UTF8, "application/json");
        using var enhanced = await client.PostAsync("/v1/conduit/chat/completions", enhancedBody);
        enhanced.EnsureSuccessStatusCode();
        var enhancedStream = await enhanced.Content.ReadAsStringAsync();
        Assert.DoesNotContain("event: error", enhancedStream);
        Assert.Contains("event: metrics-final", enhancedStream);
        Assert.Contains("\"object\":\"chat.completion.chunk\"", enhancedStream);
        Assert.EndsWith("data: [DONE]\n\n", enhancedStream);
    }

    private static void AssertOperations(GatewayInvocationCounters counters, string sdk)
    {
        var missing = ExpectedOperations.Where(operation => counters[operation] == 0).ToArray();
        Assert.True(
            missing.Length == 0,
            $"{sdk} SDK did not reach the real Gateway operations: {string.Join(", ", missing)}. " +
            $"Observed: {counters.Describe()}");
        Assert.True(counters["embeddings"] == 3 && counters["embeddings.float"] == 1 && counters["embeddings.base64"] == 2,
            $"{sdk} SDK must send three embedding calls: one explicit float and two base64 (default plus explicit). " +
            $"Observed: {counters.Describe()}");
    }

    private static string BuildProcessFailure(string sdk, string reason, string stdout, string stderr) =>
        $"{sdk} SDK smoke {reason}.{Environment.NewLine}" +
        $"stdout:{Environment.NewLine}{stdout}{Environment.NewLine}" +
        $"stderr:{Environment.NewLine}{stderr}";

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between HasExited and Kill.
        }
    }

    internal static string FindRepositoryRoot([CallerFilePath] string source = "")
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory(), Path.GetDirectoryName(source)! })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "tools", "openapi", "sdk-smoke")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "Services", "ConduitLLM.Gateway")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root from {AppContext.BaseDirectory}.");
    }
}

internal sealed class SmokeGatewayFactory(GatewayInvocationCounters counters, string? upstreamBaseUrl,
    Action<IServiceCollection>? configureBatch = null, VirtualKey? owner = null, VirtualKey? other = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddConsole();
        });
        builder.ConfigureTestServices(services =>
        {
            ConfigureSmokeServices(services, counters, upstreamBaseUrl, configureBatch == null, owner, other);
            configureBatch?.Invoke(services);
        });
    }

    private static void ConfigureSmokeServices(IServiceCollection services, GatewayInvocationCounters counters,
        string? upstreamBaseUrl, bool simulateBatch, VirtualKey? owner, VirtualKey? other)
    {
        services.RemoveAll<IHostedService>();
        services.AddHealthChecks();
        if (simulateBatch) new BatchJobTestStorage().Register(services, observe: counters.Increment);

        var key = owner ?? new VirtualKey
        {
            Id = 1,
            KeyName = "SDK smoke",
            KeyHash = "sdk-smoke-key-hash",
            IsEnabled = true,
            VirtualKeyGroupId = 1,
            VirtualKeyGroup = new VirtualKeyGroup { Id = 1, GroupName = "SDK smoke", Balance = 1_000_000m }
        };
        var virtualKeys = new Mock<IVirtualKeyService>();
        virtualKeys.Setup(service => service.ValidateVirtualKeyForAuthenticationAsync(It.IsAny<string>(), It.IsAny<string?>()))
            .ReturnsAsync((string candidate, string? _) => ValidateSmokeKey(candidate, key, other));
        virtualKeys.Setup(service => service.ValidateVirtualKeyAsync(It.IsAny<string>(), It.IsAny<string?>()))
            .ReturnsAsync((string candidate, string? _) => ValidateSmokeKey(candidate, key, other));
        virtualKeys.Setup(service => service.UpdateSpendAsync(It.IsAny<int>(), It.IsAny<decimal>()))
            .ReturnsAsync(true);
        virtualKeys.Setup(service => service.GetVirtualKeyInfoForValidationAsync(key.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(key);
        if (other != null)
            virtualKeys.Setup(service => service.GetVirtualKeyInfoForValidationAsync(other.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(other);
        services.RemoveAll<IVirtualKeyService>();
        services.AddSingleton(virtualKeys.Object);
        services.RemoveAll<IVirtualKeyRateLimitService>();
        services.AddSingleton(Mock.Of<IVirtualKeyRateLimitService>());
        if (simulateBatch)
        {
            services.RemoveAll<IRedisCircuitBreaker>();
            services.AddSingleton(Mock.Of<IRedisCircuitBreaker>());
            var batchSpend = new Mock<IBatchSpendUpdateService>();
            batchSpend.SetupGet(service => service.IsHealthy).Returns(true);
            batchSpend.Setup(service => service.QueueSpendUpdateAsync(
                    It.IsAny<int>(), It.IsAny<decimal>(), It.IsAny<DateTime?>()))
                .Returns(Task.CompletedTask);
            services.RemoveAll<IBatchSpendUpdateService>();
            services.AddSingleton(batchSpend.Object);
        }

        var mappings = CreateMappings();
        var mappingRepository = new Mock<IModelProviderMappingReadRepository>();
        mappingRepository
            .Setup(repository => repository.GetPaginatedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int page, int _, CancellationToken _) =>
            {
                counters.Increment("models.list");
                return page == 1 ? (mappings, mappings.Count) : ([], mappings.Count);
            });
        mappingRepository
            .Setup(repository => repository.GetEnabledByAliasAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string alias, CancellationToken _) =>
            {
                counters.Increment("models.retrieve");
                return mappings.FirstOrDefault(mapping => mapping.ModelAlias == alias);
            });
        services.RemoveAll<IModelProviderMappingReadRepository>();
        services.AddSingleton(mappingRepository.Object);

        var mappingService = new Mock<IModelProviderMappingReader>();
        mappingService.Setup(service => service.GetMappingByModelAliasAsync(It.IsAny<string>()))
            .ReturnsAsync((string alias) => mappings.FirstOrDefault(mapping => mapping.ModelAlias == alias));
        mappingService.Setup(service => service.GetMappingsByModelAliasAsync(It.IsAny<string>()))
            .ReturnsAsync((string alias) => mappings.Where(mapping => mapping.ModelAlias == alias).ToList());
        mappingService.Setup(service => service.GetMappingByIdAsync(It.IsAny<int>()))
            .ReturnsAsync((int id) => mappings.FirstOrDefault(mapping => mapping.Id == id));
        services.RemoveAll<IModelProviderMappingReader>();
        services.AddSingleton(mappingService.Object);

        services.RemoveAll<ILLMClientFactory>();
        services.AddSingleton<ILLMClientFactory>(provider =>
        {
            OpenAIClient? UpstreamClient(string model) => upstreamBaseUrl == null ? null : new OpenAIClient(
                mappings[0].Provider!,
                new ProviderKeyCredential { ApiKey = "upstream-smoke-key", BaseUrl = upstreamBaseUrl },
                model,
                provider.GetRequiredService<ILogger<OpenAIClient>>(),
                provider.GetRequiredService<IHttpClientFactory>());

            return new SmokeClientFactory(
                new SmokeProviderClient(counters, provider.GetRequiredService<IHttpContextAccessor>()),
                UpstreamClient("gpt-4o-transcribe"), UpstreamClient("gpt-image-1"));
        });

        var settings = new Mock<IGlobalSettingsCacheService>();
        settings.Setup(service => service.GetMaxAgenticIterationsAsync()).ReturnsAsync(1);
        settings.Setup(service => service.GetMinAgenticIterationsAsync()).ReturnsAsync(1);
        settings.Setup(service => service.GetDefaultAgenticModeEnabledAsync()).ReturnsAsync(false);
        services.RemoveAll<IGlobalSettingsCacheService>();
        services.AddSingleton(settings.Object);

        var usage = new Mock<IUsageEstimationService>();
        usage.Setup(service => service.EstimateUsageFromStreamingResponseAsync(
                It.IsAny<string>(), It.IsAny<List<Message>>(), It.IsAny<string>(),
                It.IsAny<IReadOnlyList<Tool>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Usage { PromptTokens = 1, CompletionTokens = 1, TotalTokens = 2 });
        usage.Setup(service => service.EstimateUsageFromTextAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Usage { PromptTokens = 1, CompletionTokens = 1, TotalTokens = 2 });
        services.RemoveAll<IUsageEstimationService>();
        services.AddSingleton(usage.Object);

        var costs = new Mock<ICostCalculationService>();
        costs.Setup(service => service.CalculateCostAsync(
                It.IsAny<string>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        costs.Setup(service => service.CalculateCostByIdAsync(
                It.IsAny<int>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        costs.Setup(service => service.CalculateCacheSavingsAsync(
                It.IsAny<string>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        costs.Setup(service => service.CalculateCacheSavingsByIdAsync(
                It.IsAny<int>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        costs.Setup(service => service.CalculateCacheWritePremiumAsync(
                It.IsAny<string>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        costs.Setup(service => service.CalculateCacheWritePremiumByIdAsync(
                It.IsAny<int>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0m);
        services.RemoveAll<ICostCalculationService>();
        services.AddSingleton(costs.Object);

        var security = new Mock<ISecurityService>();
        security.Setup(service => service.IsRequestAllowedAsync(It.IsAny<HttpContext>()))
            .ReturnsAsync(SecurityCheckResult.Allowed());
        services.RemoveAll<ISecurityService>();
        services.AddSingleton(security.Object);

        var requestLog = new Mock<IRequestLogService>();
        requestLog.Setup(service => service.LogRequestAsync(It.IsAny<Configuration.DTOs.LogRequestDto>()))
            .Returns(Task.CompletedTask);
        services.RemoveAll<IRequestLogService>();
        services.AddSingleton(requestLog.Object);

        var billingAudit = new Mock<IBillingAuditService>();
        billingAudit.Setup(service => service.LogBillingEventAsync(It.IsAny<BillingAuditEvent>()))
            .Returns(Task.CompletedTask);
        services.RemoveAll<IBillingAuditService>();
        services.AddSingleton(billingAudit.Object);

        var eventPublisher = new Mock<IEventPublisher>();
        eventPublisher.SetupGet(publisher => publisher.IsEnabled).Returns(false);
        services.RemoveAll<IEventPublisher>();
        services.AddSingleton(eventPublisher.Object);
        // The test host removes hosted services, including the Wolverine message transport.
        services.RemoveAll<IEventBus>();
        services.AddSingleton(Mock.Of<IEventBus>());

        var mediaLifecycle = new Mock<IMediaLifecycleService>();
        mediaLifecycle.Setup(service => service.TrackMediaAsync(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MediaLifecycleMetadata>()))
            .Callback(() => counters.Increment("media.tracked"))
            .ReturnsAsync(new MediaRecord());
        services.RemoveAll<IMediaLifecycleService>();
        services.AddSingleton(mediaLifecycle.Object);
        services.RemoveAll<IProviderErrorTrackingService>();
        services.AddSingleton(Mock.Of<IProviderErrorTrackingService>());

        services.RemoveAll<IMediaStorageService>();
        services.AddSingleton<IMediaStorageService>(provider => new InMemoryMediaStorageService(
            provider.GetRequiredService<ILogger<InMemoryMediaStorageService>>()));
    }

    private static List<ModelProviderMapping> CreateMappings()
    {
        var provider = new Provider
        {
            Id = 1,
            ProviderName = "SDK smoke provider",
            ProviderType = ProviderType.OpenAI,
            IsEnabled = true
        };

        return new[] { "chat-model", "embedding-model", "image-model", "speech-model", "transcription-model", "whisper-alias", "image-stream-model" }
        .Select((alias, index) =>
        {
            var providerModelId = alias switch
            {
                "transcription-model" => "gpt-4o-transcribe",
                "whisper-alias" => "whisper-1",
                "image-stream-model" => "gpt-image-1",
                _ => alias
            };
            var model = new Model
            {
                Id = index + 1,
                Name = alias,
                SupportsChat = alias == "chat-model",
                SupportsStreaming = alias is "chat-model" or "transcription-model" or "image-stream-model",
                SupportsEmbeddings = alias == "embedding-model",
                SupportsImageGeneration = alias is "image-model" or "image-stream-model",
                SupportsTextToSpeech = alias == "speech-model",
                SupportsSpeechToText = alias is "transcription-model" or "whisper-alias"
            };
            var association = new ModelProviderTypeAssociation
            {
                Id = index + 1,
                ModelId = model.Id,
                Identifier = providerModelId,
                Provider = ProviderType.OpenAI,
                Model = model,
                IsEnabled = true
            };
            return new ModelProviderMapping
            {
                Id = index + 1,
                ModelAlias = alias,
                ProviderModelId = providerModelId,
                ProviderId = provider.Id,
                Provider = provider,
                ModelProviderTypeAssociationId = association.Id,
                ModelProviderTypeAssociation = association,
                IsEnabled = true,
                CreatedAt = DateTime.UnixEpoch.AddSeconds(index + 1)
            };
        }).ToList();
    }

    private static VirtualKeyValidationOutcome ValidateSmokeKey(string candidate, VirtualKey key, VirtualKey? other) =>
        candidate switch
        {
            "smoke-key" => VirtualKeyValidationOutcome.Success(key),
            "other-smoke-key" when other != null => VirtualKeyValidationOutcome.Success(other),
            _ => VirtualKeyValidationOutcome.Failure(
                VirtualKeyValidationFailureCodes.KeyNotFound,
                StatusCodes.Status401Unauthorized,
                "Invalid virtual key.")
        };
}

[CollectionDefinition("OpenAiSdkSmoke", DisableParallelization = true)]
public sealed class OpenAiSdkSmokeCollection : ICollectionFixture<SmokeGatewayFixture>;

internal sealed class SmokeClientFactory(ILLMClient client, OpenAIClient? transcriptionClient, OpenAIClient? imageClient) : ILLMClientFactory
{
    public Task<ILLMClient> GetClientAsync(string modelAlias, CancellationToken cancellationToken = default) =>
        Task.FromResult<ILLMClient>(modelAlias switch
        {
            "transcription-model" or "whisper-alias" => transcriptionClient ?? throw new InvalidOperationException("No transcription fixture was configured."),
            "image-stream-model" => imageClient ?? throw new InvalidOperationException("No image fixture was configured."),
            _ => client
        });

    public Task<ILLMClient> GetClientForChatAsync(ChatCompletionRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(client);

    public Task<ILLMClient> GetClientByProviderIdAsync(int providerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(client);

    public Task<ILLMClient> GetClientByProviderIdAsync(int providerId, string providerModelId, CancellationToken cancellationToken = default) =>
        Task.FromResult(client);

    public Task<ILLMClient> GetClientByProviderTypeAsync(ProviderType providerType, CancellationToken cancellationToken = default) =>
        Task.FromResult(client);

    public ILLMClient CreateTestClient(Provider provider, ProviderKeyCredential keyCredential) => client;
}

internal sealed class SmokeProviderClient(
    GatewayInvocationCounters counters,
    IHttpContextAccessor httpContextAccessor) : ILLMClient, ITextToSpeechClient
{
    public Task<ChatCompletionResponse> CreateChatCompletionAsync(
        ChatCompletionRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        CountChatOperation(request, streaming: false);
        return Task.FromResult(new ChatCompletionResponse
        {
            Id = "chatcmpl_smoke",
            Object = "chat.completion",
            Created = 1,
            Model = request.Model,
            Choices =
            [
                new Choice
                {
                    Index = 0,
                    FinishReason = FinishReason.Stop,
                    Message = new Message { Role = MessageRole.Assistant, Content = "ok" }
                }
            ],
            Usage = new Usage { PromptTokens = 1, CompletionTokens = 1, TotalTokens = 2 }
        });
    }

    public async IAsyncEnumerable<ChatCompletionChunk> StreamChatCompletionAsync(
        ChatCompletionRequest request,
        string? apiKey = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        CountChatOperation(request, streaming: true);
        // Match the OpenAI provider's upstream usage opt-in for accounting.
        // This must not change whether the original caller receives usage.
        request.StreamOptions ??= new StreamOptions { IncludeUsage = true };
        yield return new ChatCompletionChunk
        {
            Id = "chatcmpl_smoke",
            Created = 1,
            Model = request.Model,
            Choices =
            [
                new StreamingChoice
                {
                    Index = 0,
                    Delta = new DeltaContent { Role = MessageRole.Assistant, Content = "ok" }
                }
            ]
        };
        await Task.Yield();
        yield return new ChatCompletionChunk
        {
            Id = "chatcmpl_smoke",
            Created = 1,
            Model = request.Model,
            Choices =
            [
                new StreamingChoice
                {
                    Index = 0,
                    Delta = new DeltaContent(),
                    FinishReason = FinishReason.Stop
                }
            ],
            Usage = new Usage { PromptTokens = 1, CompletionTokens = 1, TotalTokens = 2 }
        };
        // Providers can send a separate usage-only frame with null choices. It must
        // be retained for accounting without interrupting the standard SDK stream.
        yield return new ChatCompletionChunk
        {
            Id = "chatcmpl_smoke",
            Created = 1,
            Model = request.Model,
            Choices = null!,
            Usage = new Usage { PromptTokens = 1, CompletionTokens = 1, TotalTokens = 2 }
        };
    }

    public Task<List<string>> ListModelsAsync(string? apiKey = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new List<string> { "chat-model", "embedding-model", "image-model", "speech-model" });

    public Task<EmbeddingResponse> CreateEmbeddingAsync(
        EmbeddingRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        counters.Increment("embeddings");
        Assert.Contains(request.EncodingFormat, new[] { "float", "base64" });
        counters.Increment($"embeddings.{request.EncodingFormat}");
        return Task.FromResult(new EmbeddingResponse
        {
            Object = "list",
            Model = request.Model,
            Data = [new EmbeddingData
            {
                Object = "embedding", Index = 0,
                Embedding = request.EncodingFormat == "base64"
                    ? EmbeddingValue.FromBase64("zczMPQ==")
                    : EmbeddingValue.FromFloats([0.1f])
            }],
            Usage = new Usage { PromptTokens = 1, TotalTokens = 1 }
        });
    }

    public Task<ImageGenerationResponse> CreateImageAsync(
        ImageGenerationRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        counters.Increment("images");
        Assert.Equal("b64_json", request.ResponseFormat);
        return Task.FromResult(new ImageGenerationResponse
        {
            Created = 1,
            Data = [new ImageData { B64Json = SmokeGatewayFixture.PngBase64 }],
            Usage = new Usage { ImageCount = 1 }
        });
    }

    public Task<TextToSpeechResponse> CreateSpeechAsync(
        TextToSpeechRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default)
    {
        counters.Increment("speech");
        Assert.Equal("mp3", request.ResponseFormat);
        return Task.FromResult(new TextToSpeechResponse
        {
            AudioData = [0x49, 0x44, 0x33, 0x04, 0x00, 0x00],
            ContentType = "audio/mpeg",
            Model = request.Model,
            Usage = new Usage { TtsCharacters = request.Input.Length }
        });
    }

    private void CountChatOperation(ChatCompletionRequest request, bool streaming)
    {
        var path = httpContextAccessor.HttpContext?.Request.Path.Value;
        var responses = string.Equals(path, "/v1/responses", StringComparison.Ordinal);
        counters.Increment($"{(responses ? "responses" : "chat")}.{(streaming ? "stream" : "create")}");
        if (!responses && !streaming && request.Prediction is not null)
        {
            // The full smoke suite requires this counter. Beta probes use plain chat.
            counters.Increment("chat.modernOptions");
            Assert.Equal(16, request.MaxCompletionTokens);
            Assert.Equal("low", request.ReasoningEffort);
            Assert.False(request.ParallelToolCalls);
            Assert.Equal(new[] { "text" }, request.Modalities);
            Assert.Equal("content", request.Prediction?.Type);
            Assert.Equal("ok", request.Prediction?.Content.GetString());
            Assert.True(request.Logprobs);
            Assert.Equal(1, request.TopLogprobs);
            Assert.Equal("default", request.ServiceTier);
            Assert.Equal("none", request.ToolChoice?.GetSerializedValue());
        }
    }
}

internal sealed class GatewayInvocationCounters
{
    private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.Ordinal);

    public int this[string operation] => _counts.GetValueOrDefault(operation);

    public void Increment(string operation) => _counts.AddOrUpdate(operation, 1, static (_, count) => count + 1);

    public void Reset() => _counts.Clear();

    public string Describe() => string.Join(", ", _counts.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
}

internal sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _original = new(StringComparer.Ordinal);

    public EnvironmentScope(IReadOnlyDictionary<string, string?> values)
    {
        foreach (var (name, value) in values)
        {
            _original[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    public void Dispose()
    {
        foreach (var (name, value) in _original)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
