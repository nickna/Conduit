namespace ConduitLLM.Admin.DTOs;

public sealed record AdminBatchCancellationDto(string Id, bool CancellationRequested);

// USD values are fixed-point decimal strings. Browser JSON numbers cannot preserve all eight
// ledger digits over the supported range. A null actual cost means settlement is outstanding.
public sealed record AdminBatchSummaryDto(
    string Id, int VirtualKeyId, int VirtualKeyGroupId, string Model, int ProviderId, string ProviderType,
    string Status, string Settlement, int TotalCount, int CompletedCount, int FailedCount,
    DateTime CreatedAt, DateTime UpdatedAt, DateTime? CompletedAt, DateTime? CancellationRequestedAt,
    string CompletionWindow, string ReservedAmount, string? ActualCost, string[] Alerts);

public sealed record AdminBatchPageDto(AdminBatchSummaryDto[] Items, int Page, int PageSize, long TotalCount);
public sealed record AdminBatchErrorDto(string Code, string Message);
public sealed record AdminBatchFileDto(string Kind, bool Available, DateTime? ExpiresAt);
public sealed record AdminBatchOutcomesDto(int Pending, int Succeeded, int Failed, int Cancelled, int Expired);

public sealed record AdminBatchDetailDto(
    AdminBatchSummaryDto Job, string? ConfirmedCost, string? StandardCost, string? Savings, string ComparisonNote,
    DateTime? BilledAt, DateTime? InProgressAt, DateTime? FinalizingAt, DateTime? ExpiresAt, DateTime? NextActionAt,
    AdminBatchErrorDto[] Errors, AdminBatchFileDto[] Files, AdminBatchOutcomesDto Outcomes,
    bool CancellationSent, DateTime? CancellingAt);
