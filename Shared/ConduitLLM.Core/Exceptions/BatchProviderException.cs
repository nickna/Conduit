using System.Net;

using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Core.Exceptions;

public enum BatchFailureKind
{
    Rejected,
    Retryable,
    InvalidResponse,
    /// <summary>The provider may have accepted a billable job. Reconcile before any further submission.</summary>
    AmbiguousSubmission
}

/// <summary>Keep provider diagnostics separate from the safe exception message.</summary>
public sealed class BatchProviderException(
    BatchFailureKind kind,
    string message,
    HttpStatusCode? statusCode = null,
    TimeSpan? retryAfter = null,
    BatchProviderError? error = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public BatchFailureKind Kind { get; } = kind;
    public HttpStatusCode? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    public BatchProviderError? Error { get; } = error;
    public string? RequestId { get; init; }
}
