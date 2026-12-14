using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Core.Options;

/// <summary>Retention thresholds for both hosts and scheduling options for the Gateway worker.</summary>
public sealed class AsyncTaskRetentionOptions
{
    public const string SectionName = "AsyncTaskRetention";

    public bool Enabled { get; set; } = true;
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan ArchiveCompletedAfter { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan DeleteArchivedAfter { get; set; } = TimeSpan.FromDays(30);
    public TimeSpan ArchiveStaleAfter { get; set; } = TimeSpan.FromDays(7);
    public int BatchSize { get; set; } = 500;

    /// <summary>Manual cleanup can override only the age of completed tasks to archive.</summary>
    public AsyncTaskRetentionPolicy ToPolicy(TimeSpan? completedAgeOverride = null) =>
        new(completedAgeOverride ?? ArchiveCompletedAfter, DeleteArchivedAfter, ArchiveStaleAfter, BatchSize);
}
