using System.Text.Json;

namespace ConduitLLM.Admin.DTOs;

/// <summary>The default field is omitted. A supplied field can carry a null value.</summary>
public readonly record struct PatchField<T>
{
    public bool IsDefined { get; }
    public T Value { get; }

    public PatchField(T value)
    {
        IsDefined = true;
        Value = value;
    }

    public static implicit operator PatchField<T>(T value) => new(value);
}

/// <summary>Changes to apply to the mapping loaded by the write service.</summary>
public sealed record ModelProviderMappingPatch
{
    public PatchField<string?> ModelAlias { get; init; }
    public PatchField<string?> ProviderModelId { get; init; }
    public PatchField<int?> ProviderId { get; init; }
    public PatchField<int?> ModelProviderTypeAssociationId { get; init; }
    public PatchField<bool?> IsEnabled { get; init; }
    public PatchField<int?> Priority { get; init; }
    public PatchField<decimal?> Weight { get; init; }
    public PatchField<Dictionary<string, JsonElement>?> ProviderOptions { get; init; }
}
