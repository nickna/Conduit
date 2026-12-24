using System.Globalization;

using StackExchange.Redis;

namespace ConduitLLM.Configuration.Services;

/// <summary>
/// Strict read for funded admissions and balance snapshots. Never use the legacy zero-on-error
/// fallback here. An absent Redis key is normal before the first reservation in a group.
/// </summary>
public sealed class RedisPendingSpendReader(IConnectionMultiplexer? redis = null)
{
    public async Task<decimal?> ReadAsync(int groupId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (redis is null) return null;

        try
        {
            var keys = BatchSpendUpdateService.PendingSpendKeys(groupId);
            // MGET silently treats non-string keys as absent. A single read-only script keeps
            // the five values atomic and surfaces a wrong key type as an unavailable snapshot.
            const string read = """
                local amounts = {}
                for i, key in ipairs(KEYS) do amounts[i] = redis.call('GET', key) end
                return amounts
                """;
            var sample = await redis.GetDatabase()
                .ScriptEvaluateReadOnlyAsync(read, keys, flags: CommandFlags.DemandMaster).WaitAsync(ct);
            var values = (RedisValue[]?)sample;
            if (values is null || values.Length != keys.Length) return null;

            // Older pending spend and ordinary reservations use USD. Other keys store integer
            // units. The windowed total already includes claims being flushed, so never add them twice.
            var total = Dollars(values[0]) + Units(values[1]) + Dollars(values[2]) +
                Units(values[3]) + Units(values[4]);
            return total == decimal.Round(total, 8) ? total : null;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or InvalidOperationException
            or FormatException or OverflowException or InvalidDataException or InvalidCastException)
        {
            return null;
        }
    }

    private static decimal Dollars(RedisValue value)
    {
        if (value.IsNull) return 0m;
        var amount = decimal.Parse(value.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (amount < 0) throw new InvalidDataException("Negative pending spend.");
        return amount;
    }

    private static decimal Units(RedisValue value)
    {
        if (value.IsNull) return 0m;
        var units = long.Parse(value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture);
        return units / BatchSpendUpdateService.SpendUnitScale;
    }
}
