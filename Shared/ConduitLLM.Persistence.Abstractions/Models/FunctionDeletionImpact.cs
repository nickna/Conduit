namespace ConduitLLM.Persistence;

/// <summary>Records that cascade when a function configuration is removed.</summary>
public sealed record FunctionDeletionImpact(
    string ConfigurationName, int ScopedCredentials, int CostMappings, int Executions, int CallAudits);
