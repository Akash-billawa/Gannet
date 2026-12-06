using System;
using Gannet.Core.Caps;

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §4 / B13 / B24, R-84-43..48): the watchdog subsystem's
// composition root. It is instantiated once, SUBSCRIBES to the existing
// Observer snapshot cadence (it owns no timer and issues no RPC), drives the
// pure evaluator, and publishes the SOFT contribution through the C1 provider.
//
// Scope note: this is the Core-side root. The shipped-app host binding (B13 /
// DP-09, Shell composition) is outside this Core slice and must be proven in
// the shell task; harness-only construction is not claimed as shipped wiring.
public interface IResourceSnapshotSource
{
    event EventHandler<ResourceSnapshot>? SnapshotPublished;
}

public sealed class WatchdogService : IDisposable
{
    private IResourceSnapshotSource? _source;
    private readonly WatchdogContributor _contributor;
    private readonly Func<DateTimeOffset> _clock;
    private bool _disposed;

    public WatchdogService(
        IResourceSnapshotSource source,
        WatchdogContributor contributor,
        WatchdogConfig config,
        Func<DateTimeOffset>? clock = null,
        CapResolver? resolver = null)
    {
        _source = source;
        _contributor = contributor;
        Config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Resolver = resolver;
        source.SnapshotPublished += OnSourceSnapshot;
    }

    public WatchdogConfig Config { get; set; }
    public CapResolver? Resolver { get; }
    public WatchdogContributor Contributor => _contributor;
    public WatchdogDwellState State { get; private set; } = WatchdogDwellState.Initial;
    public WatchdogResult? LastResult { get; private set; }
    public int EvaluationCount { get; private set; }
    public bool IsSubscribed => _source is not null && !_disposed;

    private void OnSourceSnapshot(object? sender, ResourceSnapshot snapshot)
    {
        if (_disposed) return;
        OnObserverSnapshot(snapshot, Config, _clock());
    }

    // Driven by the Observer cadence only; no internal loop/timer exists.
    public WatchdogResult OnObserverSnapshot(ResourceSnapshot snapshot, WatchdogConfig config, DateTimeOffset now)
    {
        EvaluationCount++;
        var shouldRegister = config.MasterEnabled && config.IsValid;
        _contributor.SetRegistered(shouldRegister);

        var result = BrakeEvaluator.Evaluate(snapshot, config, State, now);
        State = result.NextState;
        LastResult = result;

        if (!shouldRegister)
        {
            _contributor.Withdraw(); // active removal, never expiry-dependent
            return result;
        }

        if (result.Contributions.Count == 0) _contributor.Withdraw();
        else _contributor.Publish(result.Contributions, now, config.ContributionExpiryMs, result.Reason);

        return result;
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
