namespace ConduitLLM.Persistence.Funding;

/// <summary>Service identity is authenticated by Admin. Group access always requires an exact binding.</summary>
public sealed record FundingScope(int GroupId, string ServiceId, string Environment);

public sealed record FundingBinding(string Id, long Version, string ExternalGroupId);

public sealed record FundingOperation(FundingBinding Binding, string OperationId, long WalletSequence,
    decimal Amount, string Reason, string SourceReference, string CorrelationId);

public sealed record FundingReceipt(FundingOperation Operation, long TransactionId, long PostingSequence,
    decimal BalanceAfter, DateTime CreatedAt);

public sealed record GroupPosting(long Sequence, long TransactionId, decimal Amount, decimal BalanceAfter,
    string Origin, string? OperationId, string? UsageReference, string? ReferenceId,
    DateTime? BillingWindowStartUtc, DateTime CreatedAt, string? Reason, string? CorrelationId, string Actor, long? WalletSequence);

public sealed record PostingPage(FundingBinding Binding, long Through, long NextAfter, List<GroupPosting> Items);

public sealed record FundingState(FundingBinding Binding, long WalletSequence, long PostingSequence,
    decimal Balance, long OpeningSequence, decimal OpeningBalance, long HealthSequence, DateTime? AdmissionUntil);

public sealed class FundingConflictException(string message) : Exception(message);

/// <summary>
/// Materialized, group-scoped operations. Null means the binding or receipt is not visible.
/// Money is exact USD, signed, with at most eight decimal places. Sequence zero is the initial cursor.
/// </summary>
public interface IFundingStore
{
    Task<bool> IsBoundAsync(int groupId, CancellationToken ct);
    Task<FundingState?> ReadStateAsync(FundingScope scope, CancellationToken ct);
    Task<FundingReceipt?> PostAsync(FundingScope scope, FundingOperation operation, CancellationToken ct);
    Task<FundingReceipt?> ReadReceiptAsync(FundingScope scope, string operationId, CancellationToken ct);
    Task<PostingPage?> ReadPostingsAsync(FundingScope scope, long? after, long? through, int limit, CancellationToken ct);
    Task<FundingState?> SetHealthAsync(FundingScope scope, FundingBinding binding, long walletSequence,
        long healthSequence, DateTime? admissionUntil, CancellationToken ct);
}
