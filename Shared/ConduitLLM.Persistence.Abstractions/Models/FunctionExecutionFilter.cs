using ConduitLLM.Functions.Enums;

namespace ConduitLLM.Persistence;

/// <summary>The five history views exposed by the Admin API.</summary>
public abstract record FunctionExecutionFilter
{
    private FunctionExecutionFilter() { }

    public sealed record ByVirtualKey(int Id) : FunctionExecutionFilter;
    public sealed record ByConfiguration(int Id) : FunctionExecutionFilter;
    public sealed record ByState(ExecutionState State) : FunctionExecutionFilter;
    public sealed record ExpiredLeases : FunctionExecutionFilter;
    public sealed record ReadyForRetry : FunctionExecutionFilter;
}
