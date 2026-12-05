using System.Diagnostics.CodeAnalysis;
using ConduitLLM.Configuration;
using ConduitLLM.Providers.Configuration;

namespace ConduitLLM.Providers.Batches;

/// <summary>Instance-specific admission settings. Existing jobs use their frozen account and prices.</summary>
public static class BatchProviderRollout
{
    public const string ModeKey = "batch_admission";
    public const string ModelsKey = "batch_models";
    public static readonly ProviderSettingDefinition[] Fields =
    [
        new() { Key = ModeKey, Label = "New batch submissions", Binding = ProviderSettingBinding.Local,
            HelpText = "Disabling new batches lets admitted jobs finish. Leave the provider and its credential enabled." },
        new() { Key = ModelsKey, Label = "Upstream batch models", Binding = ProviderSettingBinding.Local,
            HelpText = "Exact upstream model IDs, separated by commas or new lines. Deployment limits still apply." }
    ];

    public static decimal? DefaultMultiplier(ProviderType type) => type switch
    {
        ProviderType.OpenAI or ProviderType.Groq => .50m,
        ProviderType.DeepInfra => .80m,
        _ => null
    };

    public static bool UniformCache(ProviderType type) => type == ProviderType.Groq;

    public static bool Validate(ProviderType type, IReadOnlyDictionary<string, string>? settings,
        [NotNullWhen(false)] out string? error)
    {
        error = null;
        if (settings == null || (!settings.ContainsKey(ModeKey) && !settings.ContainsKey(ModelsKey))) return true;
        var mode = settings.GetValueOrDefault(ModeKey);
        var models = ModelIds(settings.GetValueOrDefault(ModelsKey));
        if (DefaultMultiplier(type) == null) error = "This provider has no supported native batch adapter.";
        else if (mode is not (null or "inherit" or "enabled" or "disabled"))
            error = "Batch admission must be inherit, enabled or disabled.";
        else if (mode == "enabled" && models.Length == 0)
            error = "Enabling batch admissions requires at least one exact upstream model ID.";
        else if (models.Any(id => id.Contains('*') || id.Any(char.IsWhiteSpace) || id.Any(char.IsControl)))
            error = "Batch model IDs must be exact identifiers without wildcards, whitespace or control characters.";
        return error == null;
    }

    // Any deployment entry has already been checked as an upper bound by the caller.
    public static bool Allows(ProviderType type, IReadOnlyDictionary<string, string>? settings, string model, bool deploymentAllows)
    {
        if (!Validate(type, settings, out _)) return false;
        return settings?.GetValueOrDefault(ModeKey) switch
        {
            "enabled" => ModelIds(settings!.GetValueOrDefault(ModelsKey)).Contains(model, StringComparer.Ordinal),
            "disabled" => false,
            _ => deploymentAllows
        };
    }

    private static string[] ModelIds(string? value) =>
        value?.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}
