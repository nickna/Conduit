using ConduitLLM.Functions.Enums;

namespace ConduitLLM.Persistence;

/// <summary>Exclusive age cutoff and optional filters for terminal execution cleanup.</summary>
public sealed record FunctionExecutionCleanup(DateTime Cutoff, int? ConfigurationId = null, ExecutionState? State = null);
