using System.Data;
using System.Globalization;
using System.Text.Json;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Services;
using ConduitLLM.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Admin.Services;

/// <summary>Operator-only batch reports. Queries never select storage keys, credentials, payloads, or operator evidence.</summary>
public sealed class AdminBatchReadService(NpgsqlDataSource source)
{
    private const string Columns = """
        j."Id", j."VirtualKeyId", j."VirtualKeyGroupId", j."ModelAlias", j."ProviderId", j."ProviderType",
        j."State", j."Settlement", j."TotalCount", j."CompletedCount", j."FailedCount",
        j."CreatedAt", j."UpdatedAt", j."CompletedAt", j."CancellationRequestedAt", j."CompletionWindow",
        j."ReservedAmount", j."SettledAmount", j."NextActionAt", j."LeaseExpiresAt",
        (j."ProviderJobId" IS NOT NULL), (j."ProgressJson"->'CompletedCount')::text, (j."ProgressJson"->'FailedCount')::text
        """;
    private const string Filter = """
        FROM "BatchJobs" j WHERE (@state IS NULL OR j."State" = @state)
        AND (@fromDate IS NULL OR j."CreatedAt" >= @fromDate) AND (@toDate IS NULL OR j."CreatedAt" < @toDate)
        AND (@provider IS NULL OR j."ProviderId" = @provider) AND (@owner IS NULL OR j."VirtualKeyId" = @owner)
        AND (@model IS NULL OR j."ModelAlias" = @model)
        AND (NOT @attention OR j."State" = @executionReview OR j."Settlement" = @billingReview OR
            (j."Settlement" <> @settled AND j."NextActionAt" < @stalledBefore
                AND (j."LeaseExpiresAt" IS NULL OR j."LeaseExpiresAt" < @utcNow)))
        """;
    private static readonly TimeSpan OverdueGrace = TimeSpan.FromMinutes(5);

    public async Task<AdminBatchPageDto> ListAsync(int page, int pageSize, BatchJobState? state,
        DateTime? from, DateTime? to, int? provider, string? model, int? owner, CancellationToken ct, bool needsAttention = false)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT count(*) {Filter};
            SELECT {Columns} {Filter} ORDER BY j."CreatedAt" DESC, j."Id" DESC LIMIT @size OFFSET @offset
            """;
        Param(cmd, "state", NpgsqlDbType.Integer, (int?)state);
        Param(cmd, "fromDate", NpgsqlDbType.TimestampTz, from);
        Param(cmd, "toDate", NpgsqlDbType.TimestampTz, to);
        Param(cmd, "provider", NpgsqlDbType.Integer, provider);
        Param(cmd, "model", NpgsqlDbType.Text, model);
        Param(cmd, "owner", NpgsqlDbType.Integer, owner);
        cmd.Parameters.AddWithValue("size", pageSize);
        cmd.Parameters.AddWithValue("offset", ((long)page - 1) * pageSize);
        var now = DateTime.UtcNow;
        cmd.Parameters.AddWithValue("attention", needsAttention);
        cmd.Parameters.AddWithValue("executionReview", (int)BatchJobState.NeedsReconciliation);
        cmd.Parameters.AddWithValue("billingReview", (int)BatchSettlementState.NeedsReconciliation);
        cmd.Parameters.AddWithValue("settled", (int)BatchSettlementState.Settled);
        cmd.Parameters.AddWithValue("stalledBefore", now - OverdueGrace);
        cmd.Parameters.AddWithValue("utcNow", now);
        long count;
        List<AdminBatchSummaryDto> items = [];
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            await r.ReadAsync(ct);
            count = r.GetInt64(0);
            await r.NextResultAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(Summary(r, now));
        }
        await tx.CommitAsync(ct);
        return new([..items], page, pageSize, count);
    }

    public async Task<AdminBatchDetailDto?> GetAsync(string id, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        // Files and charges are published independently. Use the same snapshot for the job, manifest and retention.
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns}, j."PricingJson", j."BilledAt",
                jsonb_build_object('inProgressAt', j."ProgressJson"->'InProgressAt', 'finalizingAt', j."ProgressJson"->'FinalizingAt',
                    'expiresAt', j."ProgressJson"->'ExpiresAt', 'noInvocation', j."ProgressJson"->'NoInvocation',
                    'cancelSent', j."ProgressJson"->'CancelSent', 'cancellingAt', j."ProgressJson"->'CancellingAt',
                    'errors', (SELECT jsonb_agg(c) FROM (SELECT DISTINCT c FROM
                        jsonb_path_query(j."ProgressJson", '$.Errors[*].Code') AS errors(c) ORDER BY c LIMIT 100) codes))::text
            FROM "BatchJobs" j WHERE j."Id" = @id
            """;
        cmd.Parameters.AddWithValue("id", id);
        AdminBatchSummaryDto job;
        BatchPricingSnapshot? prices;
        DateTime? billedAt, next, started, finalizing, expires, cancellingAt;
        bool noInvocation, cancelSent;
        AdminBatchErrorDto[] errors;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            job = Summary(r, DateTime.UtcNow);
            prices = ReadJson(r.GetString(23), BatchAccountingJsonContext.Default.BatchPricingSnapshot);
            billedAt = Time(r, 24);
            next = Time(r, 18);
            using var json = JsonDocument.Parse(r.GetString(25));
            var p = json.RootElement;
            started = Date(p, "inProgressAt"); finalizing = Date(p, "finalizingAt"); expires = Date(p, "expiresAt");
            noInvocation = p.GetProperty("noInvocation").ValueKind == JsonValueKind.True;
            cancelSent = p.GetProperty("cancelSent").ValueKind == JsonValueKind.True;
            cancellingAt = Date(p, "cancellingAt");
            errors = p.GetProperty("errors") is { ValueKind: JsonValueKind.Array } array
                ? array.EnumerateArray().Select(e => SafeError(e.ValueKind == JsonValueKind.String ? e.GetString() : null)).Distinct().ToArray() : [];
        }

        cmd.CommandText = """
            SELECT i."Cost", i."UsageJson", i."RequestLogId", i."Outcome"
            FROM "BatchItems" i WHERE i."JobId" = @id
            """;
        decimal known = 0, standard = 0;
        int rows = 0, logged = 0;
        var outcomes = new int[(int)BatchItemOutcome.Expired + 1];
        string? unavailable = null;
        var groq = job.ProviderType == nameof(ProviderType.Groq);
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                rows++;
                outcomes[r.GetInt32(3)]++;
                if (r.IsDBNull(0) || r.IsDBNull(2)) { unavailable = "Some charges are still unconfirmed."; continue; }
                logged++;
                var cost = r.GetDecimal(0);
                known += cost;
                if (noInvocation && cost == 0) continue;
                var usage = r.IsDBNull(1) ? null : ReadJson(r.GetString(1), BatchAccountingJsonContext.Default.BatchItemUsage);
                if (usage == null || prices == null)
                    unavailable ??= "Complete usage and frozen standard rates are required for comparison.";
                else if (unavailable == null)
                {
                    try
                    {
                        var rate = CostCalculationService.CompareStandardBatchCost(prices, usage, groq);
                        if (rate.HasValue) standard += rate.Value;
                        else unavailable = "A comparable standard provider charge or frozen cache rate is unavailable.";
                    }
                    catch (Exception ex) when (ex is InvalidDataException or OverflowException)
                    {
                        unavailable = "The frozen prices and usage cannot establish a standard charge.";
                    }
                }
            }
        }
        if (rows != job.TotalCount || logged != rows) unavailable = "Some charges are still unconfirmed.";
        if (job.ActualCost == null) unavailable ??= "Savings are available after settlement.";
        if (job.ActualCost != null && job.ActualCost != Money(known))
            unavailable = "Settled cost differs from the recorded row charges. Review the billing records.";
        var files = new List<AdminBatchFileDto>(3);
        cmd.CommandText = """
            SELECT v.kind, f."ExpiresAt", f."DeletedAt" IS NULL AND f."ExpiresAt" > clock_timestamp()
            FROM "BatchJobs" j CROSS JOIN LATERAL (VALUES
                ('input', 0, j."InputFileId"), ('output', 1, j."OutputFileId"), ('error', 2, j."ErrorFileId")
            ) v(kind, purpose, id)
            LEFT JOIN "BatchFiles" f ON f."Id" = v.id AND f."VirtualKeyId" = j."VirtualKeyId" AND f."Purpose" = v.purpose
            WHERE j."Id" = @id ORDER BY v.purpose
            """;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) files.Add(new(r.GetString(0), !r.IsDBNull(2) && r.GetBoolean(2), Time(r, 1)));
        await tx.CommitAsync(ct);
        return new(job, logged == 0 ? null : Money(known), unavailable == null ? Money(standard) : null,
            unavailable == null ? Money(standard - known) : null, unavailable ?? "Estimated standard cost for the same usage at frozen standard rates.",
            billedAt, started, finalizing, expires, next, errors, [..files],
            new(outcomes[(int)BatchItemOutcome.Pending], outcomes[(int)BatchItemOutcome.Succeeded],
                outcomes[(int)BatchItemOutcome.Failed], outcomes[(int)BatchItemOutcome.Cancelled], outcomes[(int)BatchItemOutcome.Expired]),
            cancelSent, cancellingAt);
    }

    private static T? ReadJson<T>(string text, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
    {
        try { return JsonSerializer.Deserialize(text, type); }
        catch (JsonException) { return null; }
    }

    private static AdminBatchSummaryDto Summary(NpgsqlDataReader r, DateTime now)
    {
        var state = (BatchJobState)r.GetInt32(6);
        var settlement = (BatchSettlementState)r.GetInt32(7);
        var completed = Time(r, 13);
        var (total, succeeded, failed) = (r.GetInt32(8), r.GetInt32(9), r.GetInt32(10));
        if (completed == null && r.GetBoolean(20) && state is
            BatchJobState.Submitting or BatchJobState.Polling or BatchJobState.Finalizing or BatchJobState.NeedsReconciliation)
        {
            // Local outcomes are a lower bound. When a poll omits one category it can still
            // advance the other, but an impossible split cannot tell us which count is right.
            var observedSuccess = ProgressCount(r, 21);
            var observedFailure = ProgressCount(r, 22);
            var success = Math.Max(succeeded, observedSuccess ?? succeeded);
            var failure = Math.Max(failed, observedFailure ?? failed);
            if ((long)success + failure <= total) (succeeded, failed) = (success, failure);
        }
        List<string> alerts = [];
        if (state == BatchJobState.NeedsReconciliation)
            alerts.Add(!r.GetBoolean(20) ? "Upstream submission is unconfirmed." : "Provider execution needs reconciliation.");
        if (settlement == BatchSettlementState.NeedsReconciliation)
            alerts.Add("Billing needs reconciliation. Review missing usage, conflicting charges or the retained hold.");
        if (state != BatchJobState.NeedsReconciliation && settlement is not (BatchSettlementState.Settled or BatchSettlementState.NeedsReconciliation)
            && Time(r, 18) is { } due && due < now - OverdueGrace && (Time(r, 19) is not { } lease || lease < now))
            alerts.Add("Scheduled work is overdue and no active worker lease remains.");
        return new(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.GetInt32(4),
            ((ProviderType)r.GetInt32(5)).ToString(), state.ToString(), settlement.ToString(),
            total, succeeded, failed, r.GetDateTime(11), r.GetDateTime(12), completed,
            Time(r, 14), r.GetString(15), Money(r.GetDecimal(16)), settlement == BatchSettlementState.Settled && !r.IsDBNull(17)
                ? Money(r.GetDecimal(17)) : null, [..alerts]);
    }

    private static string Money(decimal n) => n.ToString("F8", CultureInfo.InvariantCulture);
    private static int? ProgressCount(NpgsqlDataReader r, int i) => !r.IsDBNull(i) &&
        int.TryParse(r.GetString(i), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : null;
    private static DateTime? Time(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDateTime(i);
    private static DateTime? Date(JsonElement p, string key) =>
        p.GetProperty(key) is { ValueKind: JsonValueKind.String } date && date.TryGetDateTimeOffset(out var value) ? value.UtcDateTime : null;
    private static void Param(NpgsqlCommand cmd, string key, NpgsqlDbType type, object? value) =>
        cmd.Parameters.AddWithValue(key, type, value ?? DBNull.Value);

    // Historical diagnostics may contain raw provider text. Send only known codes, with our own descriptions.
    private static AdminBatchErrorDto SafeError(string? code) => code switch
    {
        "submission_unknown" => new(code, "The upstream submission could not be confirmed."),
        "unknown_status" => new(code, "The provider returned an unknown job status."),
        "submission_rejected" => new(code, "The job could not be submitted."),
        "reconciliation_required" => new(code, "Operator reconciliation is required."),
        "batch_hold_unverified" => new(code, "The reservation needs verification."),
        "batch_usage_missing" => new(code, "A potentially billable row has no complete usage report."),
        "batch_result_missing" => new(code, "The provider did not report every request."),
        "batch_result_conflict" => new(code, "Provider rows conflict and need reconciliation."),
        "batch_result_unknown" => new(code, "The provider reported an unrecognized request."),
        "batch_result_invalid" => new(code, "Some provider rows could not be read."),
        "batch_manifest_mismatch" or "batch_count_mismatch" => new(code, "The manifest and provider counts disagree."),
        "batch_file_unavailable" => new(code, "A provider result file could not be read."),
        "batch_expired" or "batch_cancelled" => new(code, "The provider reported expiry or cancellation."),
        "invalid_request_error" or "invalid_request" or "invalid_jsonl" or "invalid_json" or "invalid_url" or "invalid_model" or
        "model_not_found" or "invalid_value" or "missing_required_parameter" or "invalid_prompt" or "context_length_exceeded" or
        "content_policy_violation" or "rate_limit_exceeded" or "token_limit_exceeded" or "request_timeout" or "server_error" or
        "internal_error" or "batch_failed" => new(code, "The provider reported a batch error."),
        _ => new("batch_error", "The batch reported an error. Inspect the retained error file when available.")
    };
}
