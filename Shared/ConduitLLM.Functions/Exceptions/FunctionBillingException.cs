namespace ConduitLLM.Functions.Exceptions;

/// <summary>Raised when direct function billing cannot safely authorize provider dispatch.</summary>
public sealed class FunctionBillingException : Exception
{
    public FunctionBillingException(
        int statusCode,
        string code,
        string message,
        bool canAbandonClaim,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        Code = code;
        CanAbandonClaim = canAbandonClaim;
    }

    public int StatusCode { get; }

    public string Code { get; }

    /// <summary>
    /// True only when reservation admission failed before the idempotency claim entered its
    /// dispatching state, so the unused claim can be safely removed.
    /// </summary>
    public bool CanAbandonClaim { get; }
}
