using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Core.Converters;
using ConduitLLM.Core.Serialization;

namespace ConduitLLM.Admin.Serialization;

/// <summary>
/// Owns the Admin HTTP wire-format serializer configuration.
/// </summary>
public static class AdminJsonOptions
{
    public static void Configure(JsonSerializerOptions options)
    {
        options.TypeInfoResolverChain.Clear();
        options.TypeInfoResolverChain.Insert(0, AdminHttpResponseJsonContext.Default);
        options.TypeInfoResolverChain.Insert(1, AdminHttpJsonContext.Default);
        options.TypeInfoResolverChain.Insert(2, CoreHttpJsonContext.Default);

        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.Converters.Add(new ModelRateLimitsConverter(options.NumberHandling));
        AddStringEnumConverter<ConduitLLM.Configuration.DTOs.ApiKeyTestResult>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.DTOs.BulkModelMappingErrorType>(options);
        AddStringEnumConverter<ConduitLLM.Functions.Enums.ExecutionMode>(options);
        AddStringEnumConverter<ConduitLLM.Functions.Enums.ExecutionState>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Events.FlushPriority>(options);
        AddStringEnumConverter<ConduitLLM.Functions.Enums.FunctionPricingModel>(options);
        AddStringEnumConverter<ConduitLLM.Functions.Enums.FunctionProviderType>(options);
        AddStringEnumConverter<ConduitLLM.Functions.Enums.FunctionPurpose>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Entities.MediaQuotaExceededBehavior>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Models.ModelCapabilitySource>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Entities.NotificationSeverity>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Entities.NotificationType>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.PricingModel>(options);
        AddStringEnumConverter<ConduitLLM.Core.Models.PromptCachingStrategy>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.ProviderType>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Enums.ReferenceType>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Enums.RequestBillingMethod>(options);
        AddStringEnumConverter<TokenizerType>(options);
        AddStringEnumConverter<ConduitLLM.Configuration.Enums.TransactionType>(options);
        options.Converters.Add(new UtcDateTimeConverter());
        options.Converters.Add(new NullableUtcDateTimeConverter());
    }

    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions();
        Configure(options);
        return options;
    }

    // The generated Admin context camel-cases DTO properties but leaves dictionary keys intact.
    // A GET must expose both spellings of a legacy collision so PATCH can remove either one.
    private sealed class ModelRateLimitsConverter(JsonNumberHandling numberHandling)
        : JsonConverter<Dictionary<string, ModelRateLimitDto>>
    {
        private readonly AdminHttpJsonContext _context = new(new JsonSerializerOptions(AdminHttpJsonContext.Default.Options)
        {
            NumberHandling = numberHandling
        });

        public override Dictionary<string, ModelRateLimitDto>? Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize(ref reader, _context.DictionaryStringModelRateLimitDto);

        public override void Write(Utf8JsonWriter writer, Dictionary<string, ModelRateLimitDto> value,
            JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, _context.DictionaryStringModelRateLimitDto);
    }

    private static void AddStringEnumConverter<TEnum>(JsonSerializerOptions options)
        where TEnum : struct, Enum =>
        options.Converters.Add(
            new JsonStringEnumConverter<TEnum>(
                JsonNamingPolicy.CamelCase,
                allowIntegerValues: false));
}
