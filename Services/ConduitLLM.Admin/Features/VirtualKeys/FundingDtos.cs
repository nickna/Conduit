using System.Text.Json.Serialization;

namespace ConduitLLM.Admin.DTOs;

/// <summary>Signed USD units (100,000,000 per dollar). All integers except the group ID are canonical decimal strings.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FundingRequest(
    string BindingId, string BindingVersion, string ExternalGroupId, string OperationId, string WalletSequence,
    string Currency, string AmountUnits, string Reason, string SourceReference, string CorrelationId);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FundingHealthRequest(
    string BindingId, string BindingVersion, string ExternalGroupId, string WalletSequence,
    string HealthSequence, [property: JsonRequired] DateTimeOffset? AdmissionUntil);

public sealed record FundingReceiptDto(
    int GroupId, string BindingId, string BindingVersion, string ExternalGroupId, string OperationId,
    string WalletSequence, string Currency, string AmountUnits, string Reason, string SourceReference,
    string CorrelationId, string TransactionId, string PostingSequence, string BalanceAfterUnits, DateTime CreatedAt);

public sealed record PostingDto(
    string Sequence, string TransactionId, string AmountUnits, string BalanceAfterUnits, string Origin,
    string? OperationId, string? WalletSequence, string? UsageReference, string? ReferenceId,
    string? OriginalTransactionId, DateTime? BillingWindowStartUtc, DateTime CreatedAt,
    string? Reason, string? CorrelationId, string Actor);

public sealed record PostingPageDto(
    int GroupId, string BindingId, string BindingVersion, string Currency,
    string Through, string NextAfter, bool HasMore, List<PostingDto> Data);

public sealed record BalanceSnapshotDto(
    int GroupId, string BindingId, string BindingVersion, string ExternalGroupId,
    string Currency, string WalletSequence, string PostingSequence, string BalanceUnits,
    string OpeningSequence, string OpeningBalanceUnits, string HealthSequence, DateTime? AdmissionUntil,
    DateTime ObservedAt, string PendingStatus, string? PendingUnits);

public sealed record FundingHealthDto(int GroupId, string HealthSequence, string WalletSequence, DateTime? AdmissionUntil);
