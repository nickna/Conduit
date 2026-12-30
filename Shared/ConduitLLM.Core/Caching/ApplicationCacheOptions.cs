using Microsoft.Extensions.Configuration;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Core.Caching;

public enum ApplicationCacheDomain { Discovery, Functions, Mappings, Costs, PricingRules, IpFilters }

public sealed class ApplicationCachePolicy
{
    public bool Enabled { get; init; } = true;
    public TimeSpan? Duration { get; init; }
    public TimeSpan? MaximumDuration { get; init; }
}

/// <summary>Explicit application cache policies; independent of auth, tasks and other Redis stores.</summary>
public sealed class ApplicationCacheOptions
{
    public const string ServiceKey = "conduit-application-cache";
    public string Environment { get; init; } = "development";
    public string Prefix => $"conduit:app-cache:{Environment}:v1:";
    public TimeSpan LocalDuration { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan DistributedReadTimeout { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan MaximumDuration { get; init; } = TimeSpan.FromDays(7);
    public ApplicationCachePolicy Discovery { get; init; } = new();
    public ApplicationCachePolicy Functions { get; init; } = new();
    public ApplicationCachePolicy Mappings { get; init; } = new();
    public ApplicationCachePolicy Costs { get; init; } = new();
    public ApplicationCachePolicy PricingRules { get; init; } = new();
    // Only the generation is shared. Gateway keeps the two rule lists in its own memory cache.
    public ApplicationCachePolicy IpFilters { get; } = new();

    public ApplicationCachePolicy Policy(ApplicationCacheDomain domain) => domain switch
    {
        ApplicationCacheDomain.Discovery => Discovery,
        ApplicationCacheDomain.Functions => Functions,
        ApplicationCacheDomain.Mappings => Mappings,
        ApplicationCacheDomain.Costs => Costs,
        ApplicationCacheDomain.PricingRules => PricingRules,
        ApplicationCacheDomain.IpFilters => IpFilters,
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

    public TimeSpan Limit(ApplicationCacheDomain domain, TimeSpan duration) => Policy(domain).MaximumDuration is { } maximum && maximum < duration ? maximum : duration;

    public static string Tag(ApplicationCacheDomain domain) => domain switch
    {
        ApplicationCacheDomain.Discovery => "discovery",
        ApplicationCacheDomain.Functions => "functions",
        ApplicationCacheDomain.Mappings => "mappings",
        ApplicationCacheDomain.Costs => "costs",
        ApplicationCacheDomain.PricingRules => "rules",
        ApplicationCacheDomain.IpFilters => "ip-filters",
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

    public FusionCacheEntryOptions Entry(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || duration > MaximumDuration)
            throw new ArgumentOutOfRangeException(nameof(duration), "Cache duration must be positive and within ApplicationCache:MaximumDuration.");
        return new FusionCacheEntryOptions
        {
            Duration = duration < LocalDuration ? duration : LocalDuration,
            DistributedCacheDuration = duration,
            IsFailSafeEnabled = false,
            EnableAutoClone = true,
            EagerRefreshThreshold = null,
            AllowTimedOutFactoryBackgroundCompletion = false,
            AllowBackgroundDistributedCacheOperations = false,
            AllowBackgroundBackplaneOperations = false,
            ReThrowSerializationExceptions = true,
            ReThrowDistributedCacheExceptions = true,
            ReThrowBackplaneExceptions = true
        };
    }

    public FusionCacheOptions FusionOptions() => new()
    {
        CacheName = ServiceKey,
        CacheKeyPrefix = Prefix,
        BackplaneChannelPrefix = Prefix,
        WaitForInitialBackplaneSubscribe = true,
        EnableAutoRecovery = false,
        DistributedCacheCircuitBreakerDuration = TimeSpan.Zero,
        BackplaneCircuitBreakerDuration = TimeSpan.Zero,
        DefaultEntryOptions = Entry(TimeSpan.FromMinutes(15)),
        TagsDefaultEntryOptions = new FusionCacheEntryOptions
        {
            Duration = TimeSpan.FromSeconds(1),
            DistributedCacheDuration = MaximumDuration + TimeSpan.FromDays(1),
            IsFailSafeEnabled = false,
            AllowTimedOutFactoryBackgroundCompletion = false,
            AllowBackgroundDistributedCacheOperations = false,
            AllowBackgroundBackplaneOperations = false,
            ReThrowSerializationExceptions = true,
            ReThrowDistributedCacheExceptions = true,
            ReThrowBackplaneExceptions = true
        }
    };

    internal static ApplicationCacheOptions Read(IConfiguration configuration, string hostEnvironment)
    {
        var section = configuration.GetSection("ApplicationCache");
        if (configuration.GetSection("CacheManager").Exists() || section.GetSection("Implementations").Exists())
            throw new InvalidOperationException("Legacy CacheManager/implementation selectors were retired. Move domain policy to ApplicationCache:Domains before starting this version.");
        var environment = (section["Environment"] ?? hostEnvironment).ToLowerInvariant();
        if (environment.Length is < 1 or > 64 || environment.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
            throw new InvalidOperationException("ApplicationCache:Environment must have 1–64 ASCII letters, digits, hyphens or underscores.");
        var result = new ApplicationCacheOptions
        {
            Environment = environment,
            LocalDuration = section.GetValue("LocalDuration", TimeSpan.FromSeconds(5)),
            DistributedReadTimeout = section.GetValue("DistributedReadTimeout", TimeSpan.FromMilliseconds(250)),
            MaximumDuration = section.GetValue("MaximumDuration", TimeSpan.FromDays(7)),
            Discovery = ReadPolicy(section, "Discovery"), Functions = ReadPolicy(section, "Functions"),
            Mappings = ReadPolicy(section, "Mappings"), Costs = ReadPolicy(section, "Costs"),
            PricingRules = ReadPolicy(section, "PricingRules")
        };
        if (result.LocalDuration <= TimeSpan.Zero || result.LocalDuration > TimeSpan.FromSeconds(5) ||
            result.DistributedReadTimeout <= TimeSpan.Zero || result.DistributedReadTimeout > TimeSpan.FromSeconds(1) ||
            result.MaximumDuration < TimeSpan.FromHours(12) || result.MaximumDuration > TimeSpan.FromDays(30))
            throw new InvalidOperationException("Application cache L1 duration must be >0 and <=5s, read timeout >0 and <=1s, and maximum L2 duration 12h–30d.");
        foreach (var domain in Enum.GetValues<ApplicationCacheDomain>())
        {
            var policy = result.Policy(domain);
            if (policy.Duration <= TimeSpan.Zero || policy.Duration > result.MaximumDuration ||
                policy.MaximumDuration <= TimeSpan.Zero || policy.MaximumDuration > result.MaximumDuration)
                throw new InvalidOperationException("Domain durations must be positive and within ApplicationCache:MaximumDuration.");
        }
        if (result.Functions.Duration.HasValue)
            throw new InvalidOperationException("Functions TTL comes from participating configurations/explicit overrides. Configure only its MaximumDuration cap.");
        return result;
    }
    private static ApplicationCachePolicy ReadPolicy(IConfiguration section, string domain)
    {
        var policy = section.GetSection($"Domains:{domain}");
        return new() { Enabled = policy.GetValue("Enabled", true), Duration = policy.GetValue<TimeSpan?>("Duration"),
            MaximumDuration = policy.GetValue<TimeSpan?>("MaximumDuration") };
    }
}
