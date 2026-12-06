using System;
using Gannet.Core.Caps;

namespace Gannet.Core.Schedules;

// TASK 0.82 (F19, §3): the scheduler's C1 MEDIUM contributor.
// Registers ONCE as ICapContributorProvider, source id "scheduler.f19", raw bytes
// only. ZERO direct calls to GlobalApplier / CapApplyService / Gate / RPC (R-82-46).
// Emission is change-only (R-82-40/41); ExpiresAt is the active window end
// (belt-and-braces; withdrawal at t==End is driven by membership, CN-82-02).
public sealed class SchedulerCapContributor : ICapContributorProvider, IDisposable
{
    public const string SourceId = "scheduler.f19";

    private readonly object _gate = new();
    private CapContributor? _current;
    private bool _registered;

    public string Source => SourceId;                       // ICapContributorProvider.SourceId
    string ICapContributorProvider.SourceId => SourceId;
    public ContributorPriorityClass PriorityClass => ContributorPriorityClass.MEDIUM;

    public event EventHandler<CapContributor?>? ContributionChanged;

    public CapContributor? GetCurrentContribution()
    {
        lock (_gate) return _current;
    }

    public bool IsRegistered
    {
        get { lock (_gate) return _registered; }
    }

    // Called by the host when the schedule engine registers/unregisters.
    public void SetRegistered(bool registered)
    {
        lock (_gate) { _registered = registered; }
    }

    // Publish a resolved window contribution. R-82-40: emit only on value change;
    // R-82-41: no change => no event. Returns true iff a change was emitted.
    public bool Publish(WindowContribution contribution, DateTimeOffset now, DateTimeOffset? expiresAt)
    {
        var next = contribution.Any
            ? new CapContributor(
                SourceId, ContributorPriorityClass.MEDIUM,
                contribution.DownloadLimit, contribution.UploadLimit, contribution.MaxConcurrent,
                now, expiresAt, FormatReason(contribution))
            : null;

        bool changed;
        lock (_gate)
        {
            changed = !Equals(_current, next);
            if (!changed) return false;
            _current = next;
        }
        ContributionChanged?.Invoke(this, _current);
        return true;
    }

    // withdraw on master-disable / flag-off / dispose (R-82-43).
    public bool Withdraw()
    {
        lock (_gate)
        {
            if (_current is null) return false;
            _current = null;
        }
        ContributionChanged?.Invoke(this, null);
        return true;
    }

    public void Dispose()
    {
        Withdraw();
        ContributionChanged = null;
    }

    internal static string FormatReason(WindowContribution c)
        => $"scheduler windows: dl={c.BindingDownloadId}, ul={c.BindingUploadId}, j={c.BindingConcurrentId}";

    private static bool Equals(CapContributor? a, CapContributor? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return a.MaxOverallDownloadLimit == b.MaxOverallDownloadLimit
            && a.MaxOverallUploadLimit == b.MaxOverallUploadLimit
            && a.MaxConcurrentDownloads == b.MaxConcurrentDownloads
            && a.ExpiresAt == b.ExpiresAt
            && string.Equals(a.ReasonString, b.ReasonString, StringComparison.Ordinal);
    }
}
