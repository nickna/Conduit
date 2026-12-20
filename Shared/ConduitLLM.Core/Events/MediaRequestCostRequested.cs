namespace ConduitLLM.Core.Events;

/// <summary>Correct the submission log only. The orchestrator already settled the balance.</summary>
public sealed record MediaRequestCostRequested(
    string TaskId, decimal Cost, string Model, DateTime BilledAtUtc,
    double? DurationSeconds = null, string? Resolution = null);
