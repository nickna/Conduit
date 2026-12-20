namespace ConduitLLM.Core.Events;

/// <summary>Correct the submission log only. The orchestrator already settled the balance.</summary>
public sealed record MediaRequestCostRequested(
    string TaskId, decimal Cost, string Model, DateTime BilledAtUtc,
    double? DurationSeconds = null, string? Resolution = null)
{
    // Routed messages support parameterless construction in both transport formats.
    public MediaRequestCostRequested() : this(string.Empty, 0, string.Empty, default) { }
}
