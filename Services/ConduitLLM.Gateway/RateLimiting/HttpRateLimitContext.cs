using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Gateway.RateLimiting;

/// <summary>
/// Snapshot of the HTTP key and group ceilings at authentication. Model rules stay
/// unparsed until a route needs them. SignalR has its own connection lifetime.
/// </summary>
internal sealed class HttpRateLimitContext(string keyHash)
{
    public string KeyHash { get; } = keyHash;
    public int? Rpm { get; init; }
    public int? Rpd { get; init; }
    public int? Tpm { get; init; }
    public int? MaxParallelRequests { get; init; }
    public int? Priority { get; init; }
    public string? ModelRateLimits { get; init; }
    public int? GroupId { get; init; }
    public int? GroupRpm { get; init; }
    public int? GroupRpd { get; init; }
    public int? GroupTpm { get; init; }
    public int? GroupMaxParallelRequests { get; init; }

    public static HttpRateLimitContext From(VirtualKey key) => new(key.KeyHash)
    {
        Rpm = key.RateLimitRpm,
        Rpd = key.RateLimitRpd,
        Tpm = key.RateLimitTpm,
        MaxParallelRequests = key.MaxParallelRequests,
        Priority = key.RateLimitPriority,
        ModelRateLimits = key.ModelRateLimits,
        GroupId = key.VirtualKeyGroup?.Id,
        GroupRpm = key.VirtualKeyGroup?.RateLimitRpm,
        GroupRpd = key.VirtualKeyGroup?.RateLimitRpd,
        GroupTpm = key.VirtualKeyGroup?.RateLimitTpm,
        GroupMaxParallelRequests = key.VirtualKeyGroup?.MaxParallelRequests
    };
}
