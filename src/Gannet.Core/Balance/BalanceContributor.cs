using System;
using System.Collections.Generic;
using Gannet.Core.Caps;

namespace Gannet.Core.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, §2.6 / §4, R-85-35..40, 45):
// ONE SOFT C1 contributor, id "balance.f4". Raw integer only (no suffix strings).
// Zero = no contribution. ContributionChanged fires only on a value change.
// ExpiresAt is belt-and-braces; withdrawal on release is ACTIVE, never
// expiry-dependent (R-81-03). Mirrors the 0.84 WatchdogContributor pattern.
//
// §4: IsRegistered and GetCurrentContribution() are reported SEPARATELY.
// Unregistering removes the contribution, but "registered" is its own observable
// state — the two are never conflated (0.83 R-83-04).
public sealed class BalanceContributor : ICapContributorProvider
{
    public const string SourceIdValue = "balance.f4";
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

    // Publish a contribution set. Only the raw -j integer is consumed; a missing
    // or zero value means "no contribution". Emits only when the value changes.
    public bool Publish(IReadOnlyDictionary<string, long> values, DateTimeOffset now,
        int expiryMs, string reason = "balance.f4")
    {
        var concurrent = values.TryGetValue(BalanceEvaluator.OptionConcurrent, out var c) && c > 0 ? (int)c : 0;

        lock (_gate)
        {
            if (!IsRegistered) return false;
            if (concurrent == 0)
            {
                if (_current is not null) WithdrawLocked();
                return false;
            }
            var next = new CapContributor(SourceIdValue, ContributorPriorityClass.SOFT,
                0, 0, concurrent, now,
                now.AddMilliseconds(Math.Max(0, expiryMs)), reason);
            if (SameValues(_current, next)) return false; // value-change-only emission
            _current = next;
            ContributionChanged?.Invoke(this, next);
            return true;
        }
    }

    // ACTIVE withdrawal on release. Does not touch IsRegistered and never relies
    // on ExpiresAt elapsing (R-85-40).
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
        => a is not null && a.MaxConcurrentDownloads == b.MaxConcurrentDownloads;
}
