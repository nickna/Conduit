namespace ConduitLLM.Functions.Exceptions;

/// <summary>
/// Raised when a virtual key is not explicitly entitled to a function configuration.
/// </summary>
public sealed class FunctionAccessDeniedException : Exception
{
    public FunctionAccessDeniedException(int functionConfigurationId)
        : base("This virtual key is not allowed to use the requested function configuration.")
    {
        FunctionConfigurationId = functionConfigurationId;
    }

    public int FunctionConfigurationId { get; }
}
