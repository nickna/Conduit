using System.Globalization;

namespace ConduitLLM.Admin.Services;

/// <summary>Bounds for the optional global override, independent of group retention policies.</summary>
internal static class SimpleRetentionOverridePolicy
{
    public const string Key = "MediaCleanup.SimpleRetentionDays";
    public const int MinimumDays = 1;
    public const int MaximumDays = 365;

    public static bool IsValid(int days) => days is >= MinimumDays and <= MaximumDays;

    // Ignore invalid stored overrides. Clamping one could activate a previously unused deletion policy.
    public static bool TryParse(string value, out int days) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out days) && IsValid(days);
}
