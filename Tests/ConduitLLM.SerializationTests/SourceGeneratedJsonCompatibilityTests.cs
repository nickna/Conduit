using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Models.ModelAuthors;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.DTOs.SignalR;
using ConduitLLM.Configuration.Serialization;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Responses;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.DTOs;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Models;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Providers.Bedrock;
using ConduitLLM.Providers.Serialization;

namespace ConduitLLM.SerializationTests;

public sealed class SourceGeneratedJsonCompatibilityTests
{
    [Fact]
    public void Routing_defaults_preserve_omitted_fields_and_keep_the_switch_out_of_storage()
    {
        const string json = """{"chatRoutingEnabled":false,"speedWeight":0.55}""";
        var request = JsonSerializer.Deserialize(json, AdminHttpJsonContext.Default.RoutingDefaultsDto)!;
        Assert.Equal(new RoutingDefaultsDto { ChatRoutingEnabled = false, SpeedWeight = 0.55m }, request);
        var stored = request.SerializePolicy();
        Assert.DoesNotContain("chatRoutingEnabled", stored);
        var effective = RoutingDefaultsDto.Read(stored, "false", out var error);
        Assert.Null(error);
        Assert.Equal(request, effective);
        var response = JsonSerializer.SerializeToElement(effective, AdminHttpResponseJsonContext.Default.RoutingDefaultsDto);
        Assert.False(response.GetProperty("chatRoutingEnabled").GetBoolean());
        Assert.Equal(0.55m, response.GetProperty("speedWeight").GetDecimal());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gateway_response_completion_details_resolve_inside_stream_envelopes(bool failed)
    {
        var response = new ResponseObject
        {
            CreatedAt = 1, Id = "resp-fixture", Object = "response", Model = "fixture",
            Status = failed ? "failed" : "incomplete",
            Error = failed ? new ResponseFailureDetails("provider_response_error", "unavailable") : null,
            IncompleteDetails = failed ? null : new ResponseIncompleteDetails("max_output_tokens"),
            Instructions = null, Metadata = [], Output = [], ParallelToolCalls = true,
            Temperature = null, ToolChoice = "auto", Tools = [], TopP = null
        };
        var envelope = new ResponseStreamEvent
        {
            Type = failed ? "response.failed" : "response.incomplete",
            SequenceNumber = 1, Response = response
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(envelope, GatewayJsonOptions.Create()));
        var result = document.RootElement.GetProperty("response");
        AssertJsonEqual(failed
                ? """{"code":"provider_response_error","message":"unavailable"}"""
                : """{"reason":"max_output_tokens"}""",
            result.GetProperty(failed ? "error" : "incomplete_details").GetRawText());
    }

    [Fact]
    public void Admin_health_details_preserve_branch_shapes_without_reflection()
    {
        (object Details, string Json)[] cases =
        [
            (new DatabaseHealthDetails(true, "Npgsql"),
                """{"connectionPooling":true,"provider":"Npgsql"}"""),
            (new HeartbeatHealthDetails("heartbeat", 0, 0, "waiting"),
                """{"source":"heartbeat","healthyInstances":0,"totalInstances":0,"reason":"waiting"}"""),
            (new HeartbeatHealthDetails("heartbeat", 1, 2),
                """{"source":"heartbeat","healthyInstances":1,"totalInstances":2}"""),
            (new RedisFallbackHealthDetails(false, "in-memory fallback", "unavailable"),
                """{"configured":false,"mode":"in-memory fallback","description":"unavailable"}"""),
            (new RedisHealthDetails(true, 0),
                """{"configured":true,"pingMilliseconds":0}"""),
            (new RedisErrorHealthDetails(true, "unavailable"),
                """{"configured":true,"error":"unavailable"}"""),
            (new InMemoryMessagingHealthDetails("Wolverine", "in-memory", false, "local"),
                """{"backend":"Wolverine","transport":"in-memory","durable":false,"description":"local"}"""),
            (new DurableMessagingHealthDetails("Wolverine", "PostgreSQL", true,
                    [new MessagingHealthCheckDetails("bus", "Healthy", null)], null),
                """{"backend":"Wolverine","transport":"PostgreSQL","durable":true,"checks":[{"name":"bus","status":"Healthy","description":null}],"error":null}"""),
            (new MessagingErrorHealthDetails("Wolverine", "unavailable"),
                """{"backend":"Wolverine","error":"unavailable"}"""),
            (new StorageHealthDetails("memory", "local", true, null, null),
                """{"mode":"memory","description":"local","ephemeral":true,"bucket":null,"endpoint":null}"""),
            (new StorageErrorHealthDetails("s3", "unavailable"),
                """{"mode":"s3","error":"unavailable"}""")
        ];
        var response = new ServiceHealthResponse
        {
            Services = cases.Select(value => new ServiceStatusDto { Details = value.Details }).ToList()
        };

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(response, AdminJsonOptions.Create()));
        var services = document.RootElement.GetProperty("services");
        for (var index = 0; index < cases.Length; index++)
        {
            AssertJsonEqual(cases[index].Json, services[index].GetProperty("details").GetRawText());
        }
    }

    [Fact]
    public void Named_tool_choice_round_trips_without_reflection()
    {
        const string json = """{"model":"test","messages":[],"tool_choice":{"type":"function","function":{"name":"weather"}}}""";
        var request = JsonSerializer.Deserialize(json, CoreHttpJsonContext.Default.ChatCompletionRequest)!;
        Assert.True(request.ToolChoice!.TryGetFunctionName(out var name));
        Assert.Equal("weather", name);
        var result = JsonSerializer.Serialize(request, CoreHttpJsonContext.Default.ChatCompletionRequest);
        using var document = JsonDocument.Parse(result);
        Assert.Equal("function", document.RootElement.GetProperty("tool_choice").GetProperty("type").GetString());
        Assert.Equal("weather", document.RootElement.GetProperty("tool_choice").GetProperty("function").GetProperty("name").GetString());
    }

    [Fact]
    public void Admin_collection_wrapper_resolves_runtime_dto_items_without_reflection()
    {
        var page = new PagedResult<object>
        {
            Data = [new VirtualKeyDto { Id = 9, KeyName = "CI browser key" }],
            Pagination = PaginationMetadata.Create(1, 50, 1)
        };
        var json = JsonSerializer.Serialize(page, AdminHttpResponseJsonContext.Default.PagedResultObject);
        Assert.Contains("CI browser key", json);
    }

    [Fact]
    public void Redis_virtual_key_omits_cyclic_navigation_graphs_and_preserves_group_policy()
    {
        var group = new VirtualKeyGroup { Id = 7, GroupName = "CI", Balance = 2.5m, RateLimitRpm = 50 };
        var key = new VirtualKey { Id = 8, KeyHash = "ci-hash", VirtualKeyGroupId = 7, VirtualKeyGroup = group };
        group.VirtualKeys.Add(key);
        var json = JsonSerializer.Serialize(key, GatewayRedisJsonContext.CachedVirtualKey);
        Assert.DoesNotContain("VirtualKeys", json);
        var restored = JsonSerializer.Deserialize(json, GatewayRedisJsonContext.CachedVirtualKey)!;
        Assert.Equal(key.KeyHash, restored.KeyHash);
        Assert.Equal(2.5m, restored.VirtualKeyGroup.Balance);
        Assert.Equal(50, restored.VirtualKeyGroup.RateLimitRpm);
    }

    private static readonly DateTime FixtureTime =
        new(2026, 7, 27, 12, 34, 56, DateTimeKind.Utc);

    [Fact]
    public void Test_profile_disables_reflection_defaults()
    {
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(new UnregisteredContract()));
    }

    [Fact]
    public void Gateway_chat_contract_is_bidirectionally_compatible()
    {
        var value = new ChatCompletionResponse
        {
            Id = "chatcmpl-sourcegen",
            Object = "chat.completion",
            Created = 1_722_083_696,
            Model = "gpt-test",
            Choices =
            [
                new Choice
                {
                    Index = 0,
                    FinishReason = "stop",
                    Message = new Message { Role = "assistant", Content = "Hello" }
                }
            ],
            Usage = new Usage
            {
                PromptTokens = 4,
                CompletionTokens = 2,
                TotalTokens = 6
            }
        };

        AssertCompatible(
            value,
            CoreHttpJsonContext.Default.ChatCompletionResponse,
            "gateway-chat-response.json",
            SnakeCaseWireOptions());

        var hostOptions = GatewayJsonOptions.Create();
        AssertJsonEqual(
            ReadFixture("gateway-chat-response.json"),
            JsonSerializer.Serialize(value, hostOptions));
    }

    [Fact]
    public void Wolverine_message_is_bidirectionally_compatible()
    {
        var value = new SpendUpdateRequested
        {
            KeyId = 42,
            Amount = 1.25m,
            RequestId = "req-sourcegen",
            EventId = "event-sourcegen",
            Timestamp = FixtureTime,
            CorrelationId = "corr-sourcegen"
        };

        AssertCompatible(
            value,
            CoreMessagingJsonContext.Default.SpendUpdateRequested,
            "wolverine-spend-update.json",
            new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });

        var runtimeOptions = new JsonSerializerOptions
        {
            TypeInfoResolver = CoreMessagingJsonContext.Default
        };
        AssertJsonEqual(
            ReadFixture("wolverine-spend-update.json"),
            JsonSerializer.Serialize(value, typeof(SpendUpdateRequested), runtimeOptions));

        var legacy = JsonSerializer.Deserialize(
            ReadFixture("wolverine-spend-update.json"),
            CoreMessagingJsonContext.Default.SpendUpdateRequested)!;
        Assert.Null(legacy.BilledAtUtc);
        Assert.Equal(FixtureTime, legacy.Timestamp);
    }

    [Fact]
    public void Wolverine_spend_usage_timestamp_round_trips_without_reflection()
    {
        var billedAtUtc = new DateTime(2000, 1, 1, 2, 37, 0, DateTimeKind.Utc);
        var legacy = JsonSerializer.Deserialize(
            ReadFixture("wolverine-spend-update.json"),
            CoreMessagingJsonContext.Default.SpendUpdateRequested)!;
        var value = legacy with { BilledAtUtc = billedAtUtc };

        var json = JsonSerializer.Serialize(value, CoreMessagingJsonContext.Default.SpendUpdateRequested);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("2000-01-01T02:37:00Z", document.RootElement.GetProperty("BilledAtUtc").GetString());

        var restored = JsonSerializer.Deserialize(json, CoreMessagingJsonContext.Default.SpendUpdateRequested)!;
        Assert.Equal(billedAtUtc, restored.BilledAtUtc);
        Assert.Equal(DateTimeKind.Utc, restored.BilledAtUtc!.Value.Kind);
        Assert.Equal(FixtureTime, restored.Timestamp);
    }

    [Fact]
    public void SignalR_notification_preserves_live_camel_case_contract()
    {
        var value = new VirtualKeyCreatedNotification
        {
            KeyId = 42,
            KeyName = "serialization-test",
            IsEnabled = true,
            MaxBudget = 25.50m,
            AllowedModels = "gpt-test",
            RateLimitPerMinute = 60,
            CreatedAt = FixtureTime,
            ExpiresAt = FixtureTime.AddDays(30),
            Timestamp = FixtureTime
        };

        AssertCompatible(
            value,
            ConfigurationSignalRJsonContext.Default.VirtualKeyCreatedNotification,
            "signalr-virtual-key-created.json",
            CamelCaseOptions());
    }

    [Fact]
    public void Gateway_model_list_preserves_openai_envelope()
    {
        var value = new ModelListResponse(
            [new ModelListItemDto("gpt-test", "model", 1_722_083_696, "conduit")],
            "list");

        AssertCompatible(
            value,
            GatewayHttpJsonContext.Default.ModelListResponse,
            "gateway-model-list.json",
            SnakeCaseWireOptions());
    }

    [Fact]
    public void Service_http_options_resolve_advertised_contracts_without_reflection()
    {
        var admin = AdminJsonOptions.Create();
        var gateway = GatewayJsonOptions.Create();

        Assert.DoesNotContain(
            admin.TypeInfoResolverChain,
            static resolver => resolver is DefaultJsonTypeInfoResolver);
        Assert.DoesNotContain(
            gateway.TypeInfoResolverChain,
            static resolver => resolver is DefaultJsonTypeInfoResolver);

        Assert.NotNull(admin.GetTypeInfo(typeof(UpdateModelAuthorDto)));
        Assert.NotNull(admin.GetTypeInfo(typeof(IEnumerable<ModelAuthorDto>)));
        Assert.NotNull(admin.GetTypeInfo(typeof(ProviderType?)));
        Assert.NotNull(admin.GetTypeInfo(typeof(Microsoft.AspNetCore.Http.IFormFile)));
        Assert.NotNull(gateway.GetTypeInfo(typeof(EphemeralKeyResponse)));
        Assert.NotNull(gateway.GetTypeInfo(typeof(Microsoft.AspNetCore.Http.IFormFile)));
        Assert.NotNull(gateway.GetTypeInfo(typeof(MediaUsageMetadata)));
    }

    [Fact]
    public void Gateway_internal_metadata_uses_named_contracts_without_shape_expansion()
    {
        var value = new MediaTaskAccountingMetadata(
            "image",
            "task-sourcegen",
            "queued",
            ImageCount: 2,
            Quality: "hd",
            Size: "1024x1024",
            Style: "vivid");

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(
            value,
            GatewayInternalJsonContext.Default.MediaTaskAccountingMetadata));
        var root = document.RootElement;

        Assert.Equal("image", root.GetProperty("type").GetString());
        Assert.Equal("task-sourcegen", root.GetProperty("taskId").GetString());
        Assert.Equal(2, root.GetProperty("imageCount").GetInt32());
        Assert.False(root.TryGetProperty("durationSeconds", out _));
        Assert.False(root.TryGetProperty("resolution", out _));
        Assert.False(root.TryGetProperty("fps", out _));
    }

    [Fact]
    public void Service_http_options_preserve_enum_wire_naming()
    {
        Assert.Equal(
            "\"openAICompatible\"",
            JsonSerializer.Serialize(ProviderType.OpenAICompatible, AdminJsonOptions.Create()));
        Assert.Equal(
            "\"timed_out\"",
            JsonSerializer.Serialize(
                ConduitLLM.Functions.Enums.ExecutionState.TimedOut,
                GatewayJsonOptions.Create()));
    }

    [Fact]
    public void Discovery_projection_uses_service_owned_wire_dialects()
    {
        var capabilities = new DiscoveryModelCapabilitiesDto(
            Chat: true,
            ChatStream: true,
            ImageInput: false,
            VideoInput: false,
            AudioInput: false,
            FileInput: false,
            Vision: false,
            VideoUnderstanding: false,
            ImageGeneration: false,
            VideoGeneration: false,
            Embeddings: false,
            FunctionCalling: true,
            SpeechToText: false,
            TextToSpeech: false,
            Rerank: false);
        var value = new DiscoveryModelsResponse(
            [
                new DiscoveredModelDto(
                    "gpt-test",
                    "openai",
                    "GPT Test",
                    "Test model",
                    "https://example.test/models/gpt-test",
                    12_000,
                    8_000,
                    4_000,
                    "cl100k",
                    ["text"],
                    ["text"],
                    "provider",
                    FixtureTime,
                    "{}",
                    capabilities)
            ],
            1);

        using var adminDocument = JsonDocument.Parse(JsonSerializer.Serialize(
            value,
            AdminHttpJsonContext.Default.DiscoveryModelsResponse));
        using var gatewayDocument = JsonDocument.Parse(JsonSerializer.Serialize(
            value,
            GatewayHttpJsonContext.Default.DiscoveryModelsResponse));

        var adminModel = adminDocument.RootElement.GetProperty("data")[0];
        var gatewayModel = gatewayDocument.RootElement.GetProperty("data")[0];

        Assert.True(adminModel.TryGetProperty("displayName", out _));
        Assert.True(adminModel.GetProperty("capabilities").TryGetProperty("chatStream", out _));
        Assert.False(adminModel.TryGetProperty("display_name", out _));

        Assert.True(gatewayModel.TryGetProperty("display_name", out _));
        Assert.True(gatewayModel.GetProperty("capabilities").TryGetProperty("chat_stream", out _));
        Assert.False(gatewayModel.TryGetProperty("displayName", out _));
    }

    [Fact]
    public void Admin_problem_details_preserves_error_contract()
    {
        var value = new AdminProblemDetails
        {
            Type = "https://errors.conduit.test/validation",
            Title = "Validation failed",
            Status = 400,
            Detail = "The request was invalid.",
            Instance = "/api/test",
            Code = "validation_error",
            TraceId = "trace-sourcegen",
            Errors = new Dictionary<string, string[]>
            {
                ["model"] = ["The model field is required."]
            }
        };

        AssertCompatible(
            value,
            AdminHttpJsonContext.Default.AdminProblemDetails,
            "admin-problem-details.json",
            CamelCaseOptions());
    }

    [Fact]
    public void Bedrock_response_preserves_provider_wire_contract()
    {
        var value = new BedrockConverseResponse
        {
            Output = new BedrockConverseOutput
            {
                Message = new BedrockMessage
                {
                    Role = "assistant",
                    Content = [new BedrockContentBlock { Text = "Hello from Bedrock" }]
                }
            },
            StopReason = "end_turn",
            Usage = new BedrockUsage { InputTokens = 4, OutputTokens = 3, TotalTokens = 7 }
        };

        AssertCompatible(
            value,
            ProvidersJsonContext.Default.BedrockConverseResponse,
            "bedrock-converse-response.json",
            CamelCaseWireOptions());
    }

    [Fact]
    public void Redis_reliability_payload_is_bidirectionally_compatible()
    {
        var value = new LegacyWebhookCircuitState
        {
            State = "Open",
            OpenedAt = FixtureTime,
            HalfOpenTestAt = null,
            FailureCount = 5,
            WebhookUrl = "https://hooks.example.test/events"
        };

        AssertCompatible(
            value,
            CoreRedisJsonContext.Default.LegacyWebhookCircuitState,
            "redis-webhook-circuit-state.json",
            CaseInsensitivePascalOptions());
    }

    [Fact]
    public void Redis_invalidation_payload_is_bidirectionally_compatible()
    {
        var value = new RedisVirtualKeyCache.VirtualKeyBatchInvalidation
        {
            KeyHashes = ["hash-one", "hash-two"],
            Timestamp = FixtureTime
        };

        AssertCompatible(
            value,
            GatewayRedisJsonContext.Default.VirtualKeyBatchInvalidation,
            "redis-virtual-key-invalidation.json",
            CaseInsensitivePascalOptions());
    }

    [Fact]
    public void Legacy_model_cost_invalidation_reads_the_id_from_the_previous_release()
    {
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
        var fixture = ReadFixture("redis-model-cost-legacy.json");

        var generatedRead = JsonSerializer.Deserialize(
            fixture,
            GatewayRedisJsonContext.Default.LegacyModelCost);
        Assert.NotNull(generatedRead);
        Assert.Equal(7, generatedRead.Id);
    }

    private static void AssertCompatible<T>(
        T value,
        JsonTypeInfo<T> generatedTypeInfo,
        string fixtureName,
        JsonSerializerOptions legacyOptions)
    {
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);

        var fixture = ReadFixture(fixtureName);
        var generatedJson = JsonSerializer.Serialize(value, generatedTypeInfo);
        var legacyJson = JsonSerializer.Serialize(value, legacyOptions);

        AssertJsonEqual(fixture, generatedJson);
        AssertJsonEqual(fixture, legacyJson);

        var generatedReadsLegacy = JsonSerializer.Deserialize(legacyJson, generatedTypeInfo);
        Assert.NotNull(generatedReadsLegacy);
        AssertJsonEqual(
            generatedJson,
            JsonSerializer.Serialize(generatedReadsLegacy, generatedTypeInfo));

        var legacyReadsGenerated = JsonSerializer.Deserialize<T>(generatedJson, legacyOptions);
        Assert.NotNull(legacyReadsGenerated);
        AssertJsonEqual(legacyJson, JsonSerializer.Serialize(legacyReadsGenerated, legacyOptions));
    }

    private static JsonSerializerOptions SnakeCaseWireOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static JsonSerializerOptions CamelCaseOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static JsonSerializerOptions CamelCaseWireOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static JsonSerializerOptions CaseInsensitivePascalOptions() => new()
    {
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static string ReadFixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static void AssertJsonEqual(string expected, string actual) =>
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)),
            $"Expected: {expected}{Environment.NewLine}Actual:   {actual}");

    private sealed class UnregisteredContract;
}
