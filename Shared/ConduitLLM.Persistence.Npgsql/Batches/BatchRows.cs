using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using Npgsql;

namespace ConduitLLM.Persistence;

internal static class BatchRows
{
    private static T? Optional<T>(NpgsqlDataReader row, string name) where T : struct =>
        row.IsDBNull(row.GetOrdinal(name)) ? null : row.GetFieldValue<T>(row.GetOrdinal(name));

    private static string? Text(NpgsqlDataReader row, string name) =>
        row.IsDBNull(row.GetOrdinal(name)) ? null : row.GetString(row.GetOrdinal(name));

    internal static BatchJob Job(NpgsqlDataReader row) => new()
    {
        Id = row.GetFieldValue<string>(row.GetOrdinal("Id")),
        InputFileId = row.GetFieldValue<string>(row.GetOrdinal("InputFileId")),
        ModelAlias = row.GetFieldValue<string>(row.GetOrdinal("ModelAlias")),
        ProviderModel = row.GetFieldValue<string>(row.GetOrdinal("ProviderModel")),
        Endpoint = row.GetFieldValue<string>(row.GetOrdinal("Endpoint")),
        CompletionWindow = row.GetFieldValue<string>(row.GetOrdinal("CompletionWindow")),
        PricingJson = row.GetFieldValue<string>(row.GetOrdinal("PricingJson")),
        BillingRequestId = row.GetFieldValue<string>(row.GetOrdinal("BillingRequestId")),
        IdempotencyKeyHash = Text(row, "IdempotencyKeyHash"),
        PayloadHash = Text(row, "PayloadHash"),
        MetadataJson = Text(row, "MetadataJson"),
        ProgressJson = Text(row, "ProgressJson"),
        OutputFileId = Text(row, "OutputFileId"),
        ErrorFileId = Text(row, "ErrorFileId"),
        ProviderInputFileId = Text(row, "ProviderInputFileId"),
        ProviderJobId = Text(row, "ProviderJobId"),
        ProviderOutputFileId = Text(row, "ProviderOutputFileId"),
        ProviderErrorFileId = Text(row, "ProviderErrorFileId"),
        LeaseOwner = Text(row, "LeaseOwner"),
        VirtualKeyId = row.GetFieldValue<int>(row.GetOrdinal("VirtualKeyId")),
        VirtualKeyGroupId = row.GetFieldValue<int>(row.GetOrdinal("VirtualKeyGroupId")),
        MappingId = row.GetFieldValue<int>(row.GetOrdinal("MappingId")),
        ProviderId = row.GetFieldValue<int>(row.GetOrdinal("ProviderId")),
        ProviderKeyCredentialId = row.GetFieldValue<int>(row.GetOrdinal("ProviderKeyCredentialId")),
        AccountFingerprint = Text(row, "AccountFingerprint"),
        MaximumOutputTokens = Optional<int>(row, "MaximumOutputTokens"),
        DefaultOutputTokens = Optional<int>(row, "DefaultOutputTokens"),
        TotalCount = row.GetFieldValue<int>(row.GetOrdinal("TotalCount")),
        CompletedCount = row.GetFieldValue<int>(row.GetOrdinal("CompletedCount")),
        FailedCount = row.GetFieldValue<int>(row.GetOrdinal("FailedCount")),
        ProviderAccountGroup = row.GetFieldValue<short>(row.GetOrdinal("ProviderAccountGroup")),
        ProviderType = (ProviderType)row.GetInt32(row.GetOrdinal("ProviderType")),
        State = (BatchJobState)row.GetInt32(row.GetOrdinal("State")),
        Settlement = (BatchSettlementState)row.GetInt32(row.GetOrdinal("Settlement")),
        ReservedAmount = row.GetFieldValue<decimal>(row.GetOrdinal("ReservedAmount")),
        SettledAmount = Optional<decimal>(row, "SettledAmount"),
        CreatedAt = row.GetFieldValue<DateTime>(row.GetOrdinal("CreatedAt")),
        UpdatedAt = row.GetFieldValue<DateTime>(row.GetOrdinal("UpdatedAt")),
        BilledAt = Optional<DateTime>(row, "BilledAt"),
        CompletedAt = Optional<DateTime>(row, "CompletedAt"),
        CancellationRequestedAt = Optional<DateTime>(row, "CancellationRequestedAt"),
        NextActionAt = Optional<DateTime>(row, "NextActionAt"),
        LeaseExpiresAt = Optional<DateTime>(row, "LeaseExpiresAt"),
        LeaseToken = Optional<Guid>(row, "LeaseToken"),
    };

    internal static BatchFile File(NpgsqlDataReader row) => new()
    {
        Id = row.GetFieldValue<string>(row.GetOrdinal("Id")),
        ObjectKey = row.GetFieldValue<string>(row.GetOrdinal("ObjectKey")),
        FileName = row.GetFieldValue<string>(row.GetOrdinal("FileName")),
        VirtualKeyId = row.GetFieldValue<int>(row.GetOrdinal("VirtualKeyId")),
        Purpose = (BatchFilePurpose)row.GetInt32(row.GetOrdinal("Purpose")),
        SizeBytes = row.GetFieldValue<long>(row.GetOrdinal("SizeBytes")),
        CreatedAt = row.GetFieldValue<DateTime>(row.GetOrdinal("CreatedAt")),
        ExpiresAt = row.GetFieldValue<DateTime>(row.GetOrdinal("ExpiresAt")),
        DeletedAt = Optional<DateTime>(row, "DeletedAt"),
    };

    internal static BatchItem Item(NpgsqlDataReader row) => new()
    {
        JobId = row.GetFieldValue<string>(row.GetOrdinal("JobId")),
        CustomId = row.GetFieldValue<string>(row.GetOrdinal("CustomId")),
        LineNumber = row.GetFieldValue<int>(row.GetOrdinal("LineNumber")),
        Outcome = (BatchItemOutcome)row.GetInt32(row.GetOrdinal("Outcome")),
        UsageJson = Text(row, "UsageJson"),
        ResultDigest = Text(row, "ResultDigest"),
        Cost = Optional<decimal>(row, "Cost"),
        RequestLogId = Optional<int>(row, "RequestLogId"),
    };
}
