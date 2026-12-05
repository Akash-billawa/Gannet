using System;

namespace Gannet.Core.Journal;

// TASK 0.72 (Phase A): retention policy. Events kept >= 7 days for replay;
// env samples thinned (1/min for 24h, 1/5min to 7d, hourly roll-up to 90d);
// configurable size cap with roll-up that never drops events inside the replay
// window. Pure policy math so it is unit-testable without a store.
public sealed class JournalRetention
{
    public TimeSpan ReplayWindow { get; init; } = TimeSpan.FromDays(7);
    public TimeSpan EnvFineInterval { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan EnvFineWindow { get; init; } = TimeSpan.FromHours(24);
    public TimeSpan EnvMediumInterval { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan EnvMediumWindow { get; init; } = TimeSpan.FromDays(7);
    public TimeSpan EnvRollupInterval { get; init; } = TimeSpan.FromHours(1);
    public TimeSpan EnvRollupWindow { get; init; } = TimeSpan.FromDays(90);
    public long MaxDatabaseBytes { get; init; } = 50L * 1024 * 1024;

    public bool InReplayWindow(DateTime eventUtc, DateTime nowUtc)
        => eventUtc >= nowUtc - ReplayWindow;

    // Which thinning bucket an env sample at 'age' belongs to.
    public enum EnvBucket { Fine, Medium, Rollup, Drop }

    public EnvBucket BucketFor(TimeSpan age) => age <= EnvFineWindow ? EnvBucket.Fine
        : age <= EnvMediumWindow ? EnvBucket.Medium
        : age <= EnvRollupWindow ? EnvBucket.Rollup
        : EnvBucket.Drop;

    public bool ShouldKeepEnvSample(TimeSpan age, TimeSpan sinceLastKeptInBucket)
        => BucketFor(age) switch
        {
            EnvBucket.Fine => sinceLastKeptInBucket >= EnvFineInterval,
            EnvBucket.Medium => sinceLastKeptInBucket >= EnvMediumInterval,
            EnvBucket.Rollup => sinceLastKeptInBucket >= EnvRollupInterval,
            _ => false
        };

    public bool NeedsRollup(long currentBytes) => currentBytes > MaxDatabaseBytes;
}
