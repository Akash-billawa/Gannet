using System;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Observer;

namespace Gannet.Core.Balance;

// TASK 0.85 (§4 / B10, R-85-41..46): the controller's composition root. It is
// instantiated once, SUBSCRIBES to the existing Observer snapshot cadence (it
// owns no timer and issues no RPC), drives the pure evaluator, and publishes the
// SOFT contribution through the C1 provider.
//
// Narrow-key provenance (AD-85-01): ObserverPollScheduler.NarrowKeys supplies
// numSeeders / connections / uploadSpeed / downloadSpeed; RequestsForbiddenKey
// forbids bitfield/getPeers, so the controller never requests them. The binding
// to the shipped host is a Shell concern (DP-09); harness construction alone is
// not claimed as shipped wiring.
public interface IBalanceSnapshotSource
{
    event EventHandler<BalanceSnapshot>? SnapshotPublished;
}

public sealed class BalanceService : IDisposable
{
    private IBalanceSnapshotSource? _source;
    private readonly BalanceContributor _contributor;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private bool _disposed;

    public BalanceService(
        IBalanceSnapshotSource source,
        BalanceContributor contributor,
        BalanceConfig config,
        Func<DateTimeOffset>? clock = null,
        CapResolver? resolver = null,
        TorrentJournal? journal = null)
    {
        _source = source;
        _contributor = contributor;
        Config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Resolver = resolver;
        _journal = journal;
        source.SnapshotPublished += OnSourceSnapshot;
    }

    public BalanceConfig Config { get; set; }
    public CapResolver? Resolver { get; }
    public BalanceContributor Contributor => _contributor;
    public BalanceDwellState State { get; private set; } = BalanceDwellState.Initial;
    public BalanceResult? LastResult { get; private set; }
    public int EvaluationCount { get; private set; }
    public bool IsSubscribed => _source is not null && !_disposed;

    private void OnSourceSnapshot(object? sender, BalanceSnapshot snapshot)
    {
        if (_disposed) return;
        OnObserverSnapshot(snapshot, Config, _clock());
    }

    // Driven by the Observer cadence only; no internal loop/timer exists.
    public BalanceResult OnObserverSnapshot(BalanceSnapshot snapshot, BalanceConfig config, DateTimeOffset now)
    {
        EvaluationCount++;
        var prevConcurrent = _contributor.GetCurrentContribution()?.MaxConcurrentDownloads ?? 0;
        var shouldRegister = config.MasterEnabled && config.IsValid;
        _contributor.SetRegistered(shouldRegister);

        var result = BalanceEvaluator.Evaluate(snapshot, config, State, now);
        State = result.NextState;
        LastResult = result;

        if (!shouldRegister)
        {
            _contributor.Withdraw(); // active removal, never expiry-dependent
        }
        else if (result.Contributions.Count == 0)
        {
            _contributor.Withdraw();
        }
        else
        {
            _contributor.Publish(result.Contributions, now, config.ContributionExpiryMs, result.Reason);
        }

        var nextConcurrent = _contributor.GetCurrentContribution()?.MaxConcurrentDownloads ?? 0;
        AppendJournals(result, config, prevConcurrent, nextConcurrent);

        return result;
    }

    private void AppendJournals(BalanceResult result, BalanceConfig config, long prevConcurrent, long nextConcurrent)
    {
        if (_journal is null || result.AllJournalKinds.Count == 0) return;

        var signal = result.UnknownSignals.FirstOrDefault();
        var hasContributionValues = prevConcurrent != nextConcurrent || nextConcurrent > 0;

        foreach (var kind in result.AllJournalKinds)
        {
            var isContributionKind = string.Equals(kind, "balance.contribution_changed", StringComparison.Ordinal);
            var option = (hasContributionValues || isContributionKind)
                ? BalanceEvaluator.OptionConcurrent
                : null;
            _journal.Append(BalanceJournal.Create(
                kind,
                result,
                config,
                signal: signal,
                option: option,
                oldValue: prevConcurrent,
                newValue: nextConcurrent));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_source is not null) _source.SnapshotPublished -= OnSourceSnapshot;
        _contributor.SetRegistered(false);
        _contributor.Withdraw();
        _source = null;
    }
}

// Compile-time assertion of AD-85-01's narrow-key contract. The controller never
// owns a polling loop; it only observes what the shipped scheduler already allows.
public static class BalanceNarrowKeys
{
    // The four narrow keys plus the active-row count consumed by the evaluator.
    public static readonly string[] Consumed =
    {
        "numSeeders", "connections", "uploadSpeed", "downloadSpeed", "status"
    };

    // AD-85-01 ¶5: bitfield/getPeers are forbidden and are never requested.
    public static bool IsForbidden(string key) => new ObserverPollScheduler().RequestsForbiddenKey(key);
}
