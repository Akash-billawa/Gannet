using System;
using System.Collections.Generic;
using Gannet.Core.Caps;

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §2.8 / §4, R-84-37..42, R-84-45): ONE SOFT C1 contributor
// id "watchdog.f25". Raw bytes/integers only (no suffix strings). Zero = no
// contribution. ContributionChanged fires only on a value change. ExpiresAt is
// belt-and-braces; withdrawal on release is ACTIVE, never expiry-dependent
// (R-81-03). Mirrors the 0.83 RulesContributor pattern.
//
// §4 / R-83-04: IsRegistered and GetCurrentContribution() are reported
// SEPARATELY. Unregistering removes the contribution, but "registered" is its
// own observable state — the two are never conflated into one flag.
public sealed class WatchdogContributor : ICapContributorProvider
{
    public const string SourceIdValue = "watchdog.f25";
    private readonly object _gate = new();
    private CapContributor? _current;

    public string SourceId => SourceIdValue;
    public ContributorPriorityClass PriorityClass => ContributorPriorityClass.SOFT;
    public event EventHandler<CapContributor?>? ContributionChanged;

    public CapContributor? GetCurrentContribution() => _current;

    public bool IsRegistered { get; private set; }

    public void SetRegistered(bool registered)
    {
        lock (_gate)
        {
            if (IsRegistered == registered) return;
            IsRegistered = registered;
            if (!registered)
            {
                _current = null;
                ContributionChanged?.Invoke(this, null);
            }
        }
    }

    // Publish a contribution set. Values are raw bytes/integers; a missing/zero
    // option means "no contribution". Emits only when the three values change.
    public bool Publish(IReadOnlyDictionary<string, long> values, DateTimeOffset now,
        int expiryMs, string reason = "watchdog")
    {
        var download = values.TryGetValue(BrakeEvaluator.OptionDownload, out var d) && d > 0 ? d : 0;
        var upload = values.TryGetValue(BrakeEvaluator.OptionUpload, out var u) && u > 0 ? u : 0;
        var concurrent = values.TryGetValue(BrakeEvaluator.OptionConcurrent, out var c) && c > 0 ? (int)c : 0;

        lock (_gate)
        {
            if (!IsRegistered) return false;
            if (download == 0 && upload == 0 && concurrent == 0)
            {
                if (_current is not null) WithdrawLocked();
                return false;
            }
            var next = new CapContributor(SourceIdValue, ContributorPriorityClass.SOFT,
                download, upload, concurrent, now,
                now.AddMilliseconds(Math.Max(0, expiryMs)), reason);
            if (SameValues(_current, next)) return false; // value-change-only emission
            _current = next;
            ContributionChanged?.Invoke(this, next);
            return true;
        }
    }

    // ACTIVE withdrawal on release. Does not touch IsRegistered and never relies
    // on ExpiresAt elapsing (R-84-42).
    public void Withdraw()
    {
        lock (_gate) { WithdrawLocked(); }
    }

    private void WithdrawLocked()
    {
        if (_current is null) return;
        _current = null;
        ContributionChanged?.Invoke(this, null);
    }

    private static bool SameValues(CapContributor? a, CapContributor b)
        => a is not null && a.MaxOverallDownloadLimit == b.MaxOverallDownloadLimit
           && a.MaxOverallUploadLimit == b.MaxOverallUploadLimit
           && a.MaxConcurrentDownloads == b.MaxConcurrentDownloads;
}
