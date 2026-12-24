using ConduitLLM.Configuration.Enums;
using ConduitLLM.Persistence.Funding;

using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence.Npgsql;

/// <summary>Both hosts use these same fixed PostgreSQL statements. Never retry a write with a new identity.</summary>
public sealed class NpgsqlFundingStore(NpgsqlDataSource source) : IFundingStore
{
    public async Task<bool> IsBoundAsync(int groupId, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM "FundingBindings" WHERE "VirtualKeyGroupId" = @group)
            """);
        cmd.Parameters.AddWithValue("group", NpgsqlDbType.Integer, groupId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<FundingState?> ReadStateAsync(FundingScope scope, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        return await ReadStateAsync(connection, null, scope, ct);
    }

    // First take the group lock in its own statement. A read-committed SELECT that
    // waited on another writer can otherwise see that writer's balance but an older posting.
    private static async Task<FundingState?> LockAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, FundingScope scope, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT 1 FROM "VirtualKeyGroups" g JOIN "FundingBindings" b ON b."VirtualKeyGroupId" = g."Id"
            WHERE g."Id" = @group AND b."ServiceId" = @service AND b."Environment" = @environment
            FOR UPDATE OF g
            """, connection, tx);
        AddScope(cmd, scope);
        if (await cmd.ExecuteScalarAsync(ct) is null) return null;
        return await ReadStateAsync(connection, tx, scope, ct);
    }

    private static void AddScope(NpgsqlCommand cmd, FundingScope scope)
    {
        cmd.Parameters.AddWithValue("group", NpgsqlDbType.Integer, scope.GroupId);
        cmd.Parameters.AddWithValue("service", NpgsqlDbType.Text, scope.ServiceId);
        cmd.Parameters.AddWithValue("environment", NpgsqlDbType.Text, scope.Environment);
    }

    private static async Task<FundingState?> ReadStateAsync(NpgsqlConnection connection,
        NpgsqlTransaction? tx, FundingScope scope, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT b."BindingId", b."BindingVersion", b."ExternalGroupId", b."WalletSequence",
                COALESCE((SELECT MAX("Sequence") FROM "GroupPostings" WHERE "VirtualKeyGroupId" = @group), 0),
                g."Balance", b."OpeningSequence", b."OpeningBalance", b."HealthSequence", b."AdmissionUntil"
            FROM "FundingBindings" b JOIN "VirtualKeyGroups" g ON g."Id" = b."VirtualKeyGroupId"
            WHERE g."Id" = @group AND b."ServiceId" = @service AND b."Environment" = @environment
              AND b."ExternalGroupId" = g."ExternalGroupId"
              AND NOT EXISTS (SELECT 1 FROM "VirtualKeyGroups" other
                  WHERE other."ExternalGroupId" = g."ExternalGroupId" AND other."Id" <> g."Id")
            """, connection, tx);
        AddScope(cmd, scope);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        return new FundingState(new(row.GetString(0), row.GetInt64(1), row.GetString(2)),
            row.GetInt64(3), row.GetInt64(4), row.GetDecimal(5), row.GetInt64(6), row.GetDecimal(7),
            row.GetInt64(8), row.IsDBNull(9) ? null : row.GetDateTime(9));
    }

    public async Task<FundingReceipt?> ReadReceiptAsync(FundingScope scope, string operationId, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        var state = await ReadStateAsync(connection, null, scope, ct);
        if (state is null) return null;
        return await ReadReceiptAsync(connection, null, state.Binding, operationId, ct);
    }

    private static async Task<FundingReceipt?> ReadReceiptAsync(NpgsqlConnection connection,
        NpgsqlTransaction? tx, FundingBinding binding, string operationId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT r."WalletSequence", r."Amount", r."Reason", r."SourceReference", r."CorrelationId",
                   r."TransactionId", p."Sequence", p."BalanceAfter", p."CreatedAt"
            FROM "FundingReceipts" r JOIN "GroupPostings" p ON p."TransactionId" = r."TransactionId"
            WHERE r."OperationId" = @operation AND r."BindingId" = @binding AND r."BindingVersion" = @version
            """, connection, tx);
        cmd.Parameters.AddWithValue("operation", NpgsqlDbType.Text, operationId);
        cmd.Parameters.AddWithValue("binding", NpgsqlDbType.Text, binding.Id);
        cmd.Parameters.AddWithValue("version", NpgsqlDbType.Bigint, binding.Version);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        var operation = new FundingOperation(binding, operationId, row.GetInt64(0), row.GetDecimal(1),
            row.GetString(2), row.GetString(3), row.GetString(4));
        return new(operation, row.GetInt64(5), row.GetInt64(6), row.GetDecimal(7), row.GetDateTime(8));
    }

    public async Task<FundingReceipt?> PostAsync(FundingScope scope, FundingOperation operation, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var state = await LockAsync(connection, tx, scope, ct);
        if (state is null) return null;
        if (operation.Amount == 0 || operation.Amount != decimal.Round(operation.Amount, 8))
            throw new FundingConflictException("Funding requires a non-zero amount in whole USD units.");
        if (state.Binding != operation.Binding)
            throw new FundingConflictException("The wallet binding changed.");

        // A successful replay survives later usage, another funding operation and an expired lease.
        var receipt = await ReadReceiptAsync(connection, tx, state.Binding, operation.OperationId, ct);
        if (receipt is not null)
        {
            if (receipt.Operation != operation)
                throw new FundingConflictException("The operation ID has already been used with different data.");
            return receipt;
        }

        if (operation.WalletSequence <= 0 || operation.WalletSequence - 1 != state.WalletSequence)
            throw new FundingConflictException("Expected the next wallet sequence.");

        try
        {
            await ApplyAsync(connection, tx, scope, operation, ct);
            var result = await ReadReceiptAsync(connection, tx, state.Binding, operation.OperationId, ct)
                ?? throw new InvalidOperationException("Funding posting was not recorded.");
            await tx.CommitAsync(ct);
            return result;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Same-group retries serialize above. A collision here includes cross-group operation reuse.
            throw new FundingConflictException("The funding identity is already in use.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.NumericValueOutOfRange)
        {
            throw new FundingConflictException("This operation would exceed the ledger range.");
        }
    }

    private static async Task ApplyAsync(NpgsqlConnection connection, NpgsqlTransaction tx, FundingScope scope,
        FundingOperation operation, CancellationToken ct)
    {
        // Reversals remove backing and can create debt. They are never usage and never increase LifetimeSpent.
        await using var cmd = new NpgsqlCommand("""
            UPDATE "FundingBindings" SET "WalletSequence" = @wallet, "AdmissionUntil" = NULL
            WHERE "VirtualKeyGroupId" = @group;

            WITH updated AS (
                UPDATE "VirtualKeyGroups"
                SET "Balance" = "Balance" + @amount,
                    "LifetimeCreditsAdded" = "LifetimeCreditsAdded" + GREATEST(@amount, 0),
                    "UpdatedAt" = clock_timestamp()
                WHERE "Id" = @group RETURNING "Balance"
            ), posted AS (
                INSERT INTO "VirtualKeyGroupTransactions"
                    ("VirtualKeyGroupId", "TransactionType", "Amount", "OriginalAmount", "BalanceAfter",
                     "ReferenceType", "ReferenceId", "Description", "InitiatedBy", "IdempotencyKey", "CreatedAt", "IsDeleted")
                SELECT @group, CASE WHEN @amount > 0 THEN 1 ELSE 2 END, abs(@amount), abs(@amount), "Balance",
                    3, @source, @reason, @service, 'funding:' || @operation, clock_timestamp(), false
                FROM updated RETURNING "Id"
            )
            INSERT INTO "FundingReceipts"
                ("OperationId", "VirtualKeyGroupId", "BindingId", "BindingVersion", "WalletSequence",
                 "Amount", "Reason", "SourceReference", "CorrelationId", "TransactionId")
            SELECT @operation, @group, @binding, @version, @wallet, @amount, @reason, @source, @correlation, "Id"
            FROM posted
            """, connection, tx);
        cmd.Parameters.AddWithValue("group", NpgsqlDbType.Integer, scope.GroupId);
        cmd.Parameters.AddWithValue("service", NpgsqlDbType.Text, scope.ServiceId);
        cmd.Parameters.AddWithValue("binding", NpgsqlDbType.Text, operation.Binding.Id);
        cmd.Parameters.AddWithValue("version", NpgsqlDbType.Bigint, operation.Binding.Version);
        cmd.Parameters.AddWithValue("operation", NpgsqlDbType.Text, operation.OperationId);
        cmd.Parameters.AddWithValue("wallet", NpgsqlDbType.Bigint, operation.WalletSequence);
        cmd.Parameters.AddWithValue("amount", NpgsqlDbType.Numeric, operation.Amount);
        cmd.Parameters.AddWithValue("source", NpgsqlDbType.Text, operation.SourceReference);
        cmd.Parameters.AddWithValue("reason", NpgsqlDbType.Text, operation.Reason);
        cmd.Parameters.AddWithValue("correlation", NpgsqlDbType.Text, operation.CorrelationId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<PostingPage?> ReadPostingsAsync(FundingScope scope,
        long? after, long? through, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 100);
        await using var connection = await source.OpenConnectionAsync(ct);
        var state = await ReadStateAsync(connection, null, scope, ct);
        if (state is null) return null;
        var cursor = after ?? state.OpeningSequence;
        var highWater = through ?? state.PostingSequence;
        if (cursor < state.OpeningSequence || cursor > highWater || highWater > state.PostingSequence)
            throw new FundingConflictException("The requested range is outside the binding's committed history.");

        await using var cmd = new NpgsqlCommand("""
            SELECT p."Sequence", p."TransactionId", p."TransactionType", p."Amount", p."BalanceAfter",
                p."IdempotencyKey", p."ReferenceId", p."BillingWindowStartUtc", p."CreatedAt",
                r."OperationId", p."Description", r."CorrelationId", p."InitiatedBy", r."WalletSequence"
            FROM "GroupPostings" p LEFT JOIN "FundingReceipts" r ON r."TransactionId" = p."TransactionId"
            WHERE p."VirtualKeyGroupId" = @group AND p."Sequence" > @after AND p."Sequence" <= @through
            ORDER BY p."Sequence" LIMIT @limit
            """, connection);
        cmd.Parameters.AddWithValue("group", NpgsqlDbType.Integer, scope.GroupId);
        cmd.Parameters.AddWithValue("after", NpgsqlDbType.Bigint, cursor);
        cmd.Parameters.AddWithValue("through", NpgsqlDbType.Bigint, highWater);
        cmd.Parameters.AddWithValue("limit", NpgsqlDbType.Integer, limit);

        var expected = Math.Min(limit, highWater - cursor);
        var items = new List<GroupPosting>(limit);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        while (await row.ReadAsync(ct))
        {
            var sequence = row.GetInt64(0);
            if (sequence != cursor + 1) throw new FundingConflictException("Posting sequence gap.");
            var type = (TransactionType)row.GetInt32(2);
            var amount = row.GetDecimal(3);
            var operation = Text(row, 9);
            var key = Text(row, 5);
            var origin = (operation, type) switch
            {
                (not null, _) => "funding",
                (_, TransactionType.Refund) => "usageRefund",
                (_, TransactionType.Debit) => "usage",
                (_, TransactionType.Credit) => "credit",
                _ => throw new FundingConflictException("Unrecognized ledger transaction.")
            };
            items.Add(new(sequence, row.GetInt64(1), type == TransactionType.Debit ? -amount : amount,
                row.GetDecimal(4), origin, operation, operation is null ? key : null, Text(row, 6),
                row.IsDBNull(7) ? null : row.GetDateTime(7), row.GetDateTime(8),
                origin == "usage" ? null : Text(row, 10), Text(row, 11), row.GetString(12),
                row.IsDBNull(13) ? null : row.GetInt64(13)));
            cursor = sequence;
        }
        if (items.Count != expected) throw new FundingConflictException("Incomplete posting range.");
        return new(state.Binding, highWater, cursor, items);
    }

    private static string? Text(NpgsqlDataReader row, int ordinal) =>
        row.IsDBNull(ordinal) ? null : row.GetString(ordinal);

    public async Task<FundingState?> SetHealthAsync(FundingScope scope, FundingBinding binding,
        long walletSequence, long healthSequence, DateTime? admissionUntil, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var state = await LockAsync(connection, tx, scope, ct);
        if (state is null) return null;
        if (state.Binding != binding || state.WalletSequence != walletSequence ||
            healthSequence <= 0 || healthSequence - 1 != state.HealthSequence)
            throw new FundingConflictException("Refresh the binding and wallet and health sequences.");

        // An absolute deadline cannot be extended by delayed delivery or a replay.
        await using var cmd = new NpgsqlCommand("""
            UPDATE "FundingBindings" SET "AdmissionUntil" = @until, "HealthSequence" = @health
            WHERE "VirtualKeyGroupId" = @group AND (@until IS NULL OR
                (@until > clock_timestamp() AND @until <= clock_timestamp() + interval '60 seconds'))
            """, connection, tx);
        cmd.Parameters.AddWithValue("group", NpgsqlDbType.Integer, scope.GroupId);
        cmd.Parameters.AddWithValue("health", NpgsqlDbType.Bigint, healthSequence);
        cmd.Parameters.AddWithValue("until", NpgsqlDbType.TimestampTz, (object?)admissionUntil ?? DBNull.Value);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw new FundingConflictException("The admission deadline must be within the next 60 seconds.");
        var updated = await ReadStateAsync(connection, tx, scope, ct);
        await tx.CommitAsync(ct);
        return updated;
    }
}
