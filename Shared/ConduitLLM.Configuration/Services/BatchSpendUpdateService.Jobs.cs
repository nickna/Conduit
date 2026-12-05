using System.Globalization;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Exceptions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Status = ConduitLLM.Configuration.Interfaces.SpendReservationSettlementStatus;

namespace ConduitLLM.Configuration.Services;

public partial class BatchSpendUpdateService
{
    private const string SpendGeneration = "spend_balance_generation";
    private static RedisKey GroupGeneration(int group) => $"spend_balance_generation:group:{group}";
    private static RedisKey JobHoldTotal(int group) => $"batch_job_reserved_units:group:{group}";

    /// <summary>Read batch-only holds for distinct unsettled billing groups without changing any receipt.</summary>
    public static async Task<decimal> ReadJobHoldsAsync(IDatabase redis,
        IReadOnlyDictionary<int, bool> groups, CancellationToken ct)
    {
        decimal amount = 0;
        // An empty work queue still needs a successful source check to publish a fresh sample.
        if (groups.Count == 0) await redis.PingAsync().WaitAsync(ct);
        foreach (var page in groups.Chunk(256))
        {
            var values = await Task.WhenAll(page.Select(g => redis.StringGetAsync(JobHoldTotal(g.Key)))).WaitAsync(ct);
            for (int i = 0; i < page.Length; i++)
            {
                // No key exists before the first reservation. Once reserved, even releasing the
                // last hold leaves a zero total. A missing expected key is unknown, not zero.
                if (values[i].IsNull && !page[i].Value) continue;
                if (values[i].IsNull || !values[i].TryParse(out long units) || units < 0)
                    throw new InvalidDataException("The batch hold total could not be verified.");
                amount += units / SpendUnitScale;
            }
        }
        return amount;
    }

    public IBatchJobSpendService JobSpend => new JobSpendService(this);

    // Keep batch holds out of the ordinary short-lived reservation sweeper. Even a queued
    // hold is released only by the job owner after establishing that dispatch did not occur.
    // Terminal receipts fence stale workers, including a late reserve after cancellation.
    private sealed class JobSpendService(BatchSpendUpdateService owner) : IBatchJobSpendService
    {
        private const int Attempts = 16;

        private async Task<IDatabase> DatabaseAsync() =>
            (await owner._redisConnectionFactory.GetConnectionAsync()).GetDatabase();

        private static RedisKey Receipt(BatchJob job) => $"batch_job_spend:{job.BillingRequestId}";
        private static string Identity(BatchJob job) => $"{job.VirtualKeyId}:{job.VirtualKeyGroupId}:{job.Id}";

        private static long Units(decimal value)
        {
            var units = ToSpendUnits(value);
            if (value < 0 || units / SpendUnitScale != value)
                throw new ArgumentOutOfRangeException(nameof(value));
            return units;
        }

        private RedisKey[] Totals(int group) =>
        [
            $"{owner._redisKeyPrefix}{group}", $"{owner._redisUnitsKeyPrefix}{group}",
            $"{owner._reservedSpendPrefix}{group}", $"{owner._windowedPendingTotalUnitsPrefix}{group}",
            JobHoldTotal(group), GroupGeneration(group)
        ];

        private static decimal Pending(RedisValue[] totals)
        {
            static decimal Amount(RedisValue v) => v.IsNull ? 0 :
                decimal.Parse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);
            static decimal Cost(RedisValue v) => ((long?)v ?? 0) / SpendUnitScale;
            return Amount(totals[0]) + Cost(totals[1]) + Amount(totals[2]) + Cost(totals[3]) + Cost(totals[4]);
        }

        private async Task<RedisValue[]> SnapshotAsync(IDatabase db, int group)
        {
            // A group using only batches must still reclaim expired ordinary reservations.
            await db.ScriptEvaluateAsync(ExpireOrdinaryReservations +
                "expire(KEYS[1], KEYS[2], KEYS[3], KEYS[4], KEYS[5], ARGV[1])",
                [ $"{owner._reservedSpendPrefix}{group}", $"{owner._reservationPrefix}{group}",
                  $"{owner._reservationExpiryPrefix}{group}", $"{owner._reservationOwnerPrefix}{group}",
                  $"{owner._reservationBoundPrefix}{group}" ],
                [DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()]);
            return await db.StringGetAsync(Totals(group));
        }

        private async Task<decimal?> ActiveBalanceAsync(int keyId, int group, CancellationToken ct)
        {
            if (owner._runtimeStore is { } store)
            {
                var key = await store.GetByIdAsync(keyId, ct);
                return key is { IsEnabled: true } && key.Id == keyId && key.VirtualKeyGroupId == group &&
                    key.Group.Id == group && !(key.ExpiresAt <= DateTime.UtcNow) ? key.Group.Balance : null;
            }
#if CONDUIT_NATIVE_AOT
            throw new InvalidOperationException("NativeAOT batch spending requires IVirtualKeyRuntimeStore.");
#else
            using var scope = owner._serviceScopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<IConfigurationDbContext>();
            var now = DateTime.UtcNow;
            return await context.VirtualKeys.AsNoTracking()
                .Where(k => k.Id == keyId && k.VirtualKeyGroupId == group && k.IsEnabled &&
                            (!k.ExpiresAt.HasValue || k.ExpiresAt > now))
                .Select(k => (decimal?)k.VirtualKeyGroup!.Balance).SingleOrDefaultAsync(ct);
#endif
        }

        public async Task<BatchJobSpendReceipt> InspectAsync(BatchJob job, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var receipt = await ReadAsync(await DatabaseAsync(), job);
            return receipt switch
            {
                null => new("conflict", null),
                { State: "" } => new("missing", null),
                _ => new(receipt.State, receipt.Held / SpendUnitScale)
            };
        }

        public async Task<bool> CheckAvailableAsync(int keyId, int groupId, decimal maximum, CancellationToken ct)
        {
            if (Units(maximum) == 0) return false;
            var db = await DatabaseAsync();
            var pending = Pending(await SnapshotAsync(db, groupId));
            return await ActiveBalanceAsync(keyId, groupId, ct) >= pending + maximum;
        }

        public Task<bool> ReserveAsync(BatchJob job, decimal maximum, CancellationToken ct) =>
            AdmitAsync(job, Units(maximum), false, ct);

        public Task<bool> MarkStartedAsync(BatchJob job, CancellationToken ct) =>
            AdmitAsync(job, Units(job.ReservedAmount), true, ct);

        private async Task<bool> AdmitAsync(BatchJob job, long bound, bool start, CancellationToken ct)
        {
            if (bound <= 0) return false;
            var db = await DatabaseAsync();
            for (int i = 0; i < Attempts; i++)
            {
                ct.ThrowIfCancellationRequested();
                var old = await ReadAsync(db, job);
                if (old == null) return false;
                var allowed = old.State switch
                {
                    "" => !start,
                    "queued" => old.Bound == bound,
                    "started" => start && old.Bound == bound,
                    _ => false
                };
                if (!allowed) return false;

                // Snapshot pending amounts BEFORE the DB read and compare them atomically on write.
                // Generation also changes on debit retirement, guarding an identical pending total.
                var totals = await SnapshotAsync(db, job.VirtualKeyGroupId);
                var balance = await ActiveBalanceAsync(job.VirtualKeyId, job.VirtualKeyGroupId, ct);
                if (!balance.HasValue || ((long?)totals[4] ?? 0) < old.Held ||
                    balance < Pending(totals) + (bound - old.Held) / SpendUnitScale)
                    return false;

                var now = DateTimeOffset.UtcNow;
                if (old.State == "queued" && old.Deadline <= now.ToUnixTimeMilliseconds()) return false;
                var next = old with
                {
                    State = start ? "started" : "queued", Bound = bound, Held = bound,
                    Deadline = old.State == "" ? (now + owner._reservationTtl).ToUnixTimeMilliseconds() : old.Deadline
                };
                if (await WriteAsync(db, job, old, next, totals)) return true;
            }
            throw Contended();
        }

        public Task<bool> ReleaseAsync(BatchJob job, CancellationToken ct) => ChangeHoldAsync(job, null, ct);

        public Task<bool> HoldAsync(BatchJob job, decimal knownAmount, CancellationToken ct) =>
            ChangeHoldAsync(job, Units(knownAmount), ct);

        private async Task<bool> ChangeHoldAsync(BatchJob job, long? known, CancellationToken ct)
        {
            var db = await DatabaseAsync();
            for (int i = 0; i < Attempts; i++)
            {
                ct.ThrowIfCancellationRequested();
                var old = await ReadAsync(db, job);
                if (old == null) return false;
                if (old.State is "settling" or "settled") return known == old.Amount;
                if (old.State == "released") return !known.HasValue;
                if (old.State == "" && known.HasValue) return false;
                if (old.State == "held" && (known ?? 0) < old.Amount) return false;

                // Preserve the entire bound (or larger confirmed subtotal) while evidence is
                // incomplete. Only the final audited total gets a ledger entry for this job.
                var next = known.HasValue
                    ? old with { State = "held", Held = Math.Max(old.Held, known.Value), Amount = known.Value }
                    : old with { State = "released", Held = 0 };
                if (await WriteAsync(db, job, old, next)) return true;
            }
            throw Contended();
        }

        public async Task<SpendReservationSettlementResult> SettleAsync(
            BatchJob job, decimal actual, DateTime billedAtUtc, CancellationToken ct, bool reconciled = false)
        {
            var amount = Units(actual);
            var window = GetBillingWindow(billedAtUtc);
            var db = await DatabaseAsync();
            bool applied = false;
            for (int i = 0; i < Attempts; i++)
            {
                ct.ThrowIfCancellationRequested();
                var old = await ReadAsync(db, job);
                if (old == null) return new(Status.Conflict, actual);
                if (old.State == "") return new(Status.Missing, actual);
                if (old.State is "settled" or "settling")
                {
                    if (old.Amount != amount || old.Window != window.Ticks) return new(Status.Conflict, actual);
                    if (old.State == "settled") return new(Status.AlreadySettled, actual);
                }
                else
                {
                    // An operator may attach a verified upstream job after a lost submission
                    // response. Once its full manifest completes, normal settlement can resume.
                    var resumed = old.State == "held" && job.CompletedAt.HasValue &&
                        job.Settlement == BatchSettlementState.Reserved && amount >= old.Amount && old.Held <= old.Bound;
                    if (old.State != "started" && !resumed && !(reconciled && old.State is "queued" or "held"))
                        return new(Status.Conflict, actual);
                    var over = amount > old.Bound && !reconciled;
                    var intent = old with
                    {
                        State = over ? "held" : "settling", Amount = amount,
                        Held = Math.Max(old.Held, amount), Window = window.Ticks
                    };
                    if (!await WriteAsync(db, job, old, intent)) continue;
                    if (over) return new(Status.Conflict, actual);
                    continue;
                }

                // Crash or lost acknowledgement on either side leaves a replayable intent.
                // Always debit the original group, even if the key was moved or deleted.
                try
                {
                    var result = await owner.ApplyLedgerAsync(job.VirtualKeyGroupId, actual,
                        $"Batch {job.Id} for virtual key {job.VirtualKeyId}", job.BillingRequestId,
                        $"batch-job:{job.BillingRequestId}", window, ct);
                    applied |= result.Applied;
                }
                catch (Exception ex) when (ex is VirtualKeyBalanceConflictException or IdempotencyConflictException)
                {
                    return new(Status.Conflict, actual);
                }

                var hashes = await owner.GetKeyHashesByGroupIdAsync(job.VirtualKeyGroupId, ct);
                await owner.NotifySpendAsync(hashes.ToArray(), ct);
                if (await WriteAsync(db, job, old, old with { State = "settled", Held = 0 }))
                    return new(applied ? Status.Settled : Status.AlreadySettled, actual);
            }
            throw Contended();
        }

        private static InvalidOperationException Contended() =>
            new("Concurrent spending prevented a stable batch reservation update.");

        private sealed record Hold(string Version, string State, long Bound, long Held, long Deadline, long Amount, long Window);

        private static readonly RedisValue[] Fields =
            ["owner", "version", "state", "bound", "held", "deadline", "amount", "window"];

        private static async Task<Hold?> ReadAsync(IDatabase db, BatchJob job)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(job.BillingRequestId);
            var fields = await db.HashGetAsync(Receipt(job), Fields);
            if (fields.All(f => f.IsNull)) return new("", "", 0, 0, 0, 0, 0);
            if (fields.Any(f => f.IsNull) || fields[0] != Identity(job) ||
                fields[2].ToString() is not ("queued" or "started" or "held" or "settling" or "settled" or "released"))
                return null;
            return new(fields[1].ToString(), fields[2].ToString(), (long)fields[3],
                (long)fields[4], (long)fields[5], (long)fields[6], (long)fields[7]);
        }

        // Perform all currency arithmetic in decimal or Redis integer units. Lua doubles
        // lose precision for large balances. The version fences stale transitions even if
        // another worker completed the DB transaction while this one was disconnected.
        private async Task<bool> WriteAsync(IDatabase db, BatchJob job, Hold old, Hold next, RedisValue[]? totals = null)
        {
            const string script = """
                if (redis.call('HGET', KEYS[1], 'version') or '') ~= ARGV[1] then return 0 end
                -- Recheck at the transition itself in case the worker paused after reading the deadline.
                if (ARGV[5] == 'queued' or ARGV[5] == 'started') and redis.call('HGET', KEYS[1], 'state') == 'queued' then
                    local now = redis.call('TIME')
                    if tonumber(ARGV[8]) <= now[1] * 1000 + math.floor(now[2] / 1000) then return 0 end
                end
                for i = 5, #KEYS do
                    if (redis.call('GET', KEYS[i]) or '') ~= ARGV[i + 6] then return 0 end
                end
                if ARGV[5] == 'settled' then
                    redis.call('SET', KEYS[4], redis.call('INCR', KEYS[3]))
                end
                if redis.call('INCRBY', KEYS[2], ARGV[2]) < 0 then
                    redis.call('DECRBY', KEYS[2], ARGV[2])
                    return redis.error_reply('Missing batch reservation total')
                end
                redis.call('HSET', KEYS[1], 'owner', ARGV[3], 'version', ARGV[4], 'state', ARGV[5],
                    'bound', ARGV[6], 'held', ARGV[7], 'deadline', ARGV[8], 'amount', ARGV[9], 'window', ARGV[10])
                return 1
                """;
            int group = job.VirtualKeyGroupId;
            RedisKey[] keys = [Receipt(job), JobHoldTotal(group), SpendGeneration, GroupGeneration(group),
                ..(totals == null ? Array.Empty<RedisKey>() : Totals(group))];
            RedisValue[] args = [old.Version, next.Held - old.Held, Identity(job), Guid.NewGuid().ToString("N"),
                next.State, next.Bound, next.Held, next.Deadline, next.Amount, next.Window,
                ..(totals ?? []).Select(value => value.IsNull ? RedisValue.EmptyString : value)];
            return (long)await db.ScriptEvaluateAsync(script, keys, args) == 1;
        }
    }
}
