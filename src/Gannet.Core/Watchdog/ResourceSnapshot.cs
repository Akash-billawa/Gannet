using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Rules; // TriBool / Kleene reused from F18.

namespace Gannet.Core.Watchdog;

// TASK 0.84 (F25, §2.2/§2.3): one frozen composite snapshot, composed at BUILD
// time. The evaluator reads ONLY this frozen record — no live external reads —
// so it stays a pure function of (snapshot, config, dwellState, now).
// Mirrors the 0.83 F18 RuleSnapshot / RuleSnapshotBuilder pattern.

// One signal with its own provenance ('as-of' timestamp) and health.
public sealed record SignalSample(
    SignalHealth Health,
    DateTimeOffset AsOfUtc,
    long Value = 0)
{
    public bool IsAvailable => Health == SignalHealth.Available;
    public bool IsUnknown => Health == SignalHealth.Unknown;
    public bool IsStale => Health == SignalHealth.Stale;

    // Only an Available value may exert pressure. Unknown/Stale => no pressure.
    public bool CanExertPressure => Health == SignalHealth.Available;

    // Reuse F18's TriBool: an absent/unavailable signal is Unknown, never zero.
    public TriBool Known => Health == SignalHealth.Available ? TriBool.True : TriBool.Unknown;
}

// §2.6: a per-torrent bt-max-peers read. 'Unset' is positive knowledge that the
// documented default applies (default-derived); 'ReadFailure' is missing evidence
// (Unknown). These two states must never be conflated (B8 / R-84-19).
public enum PeerMaxPeersState { UnsetDefaultDerived = 0, ReadValue = 1, ReadFailure = 2 }

public sealed record PeerMaxPeersRead(string TorrentId, PeerMaxPeersState State, int Value = 0)
{
    public bool IsDefaultDerived => State == PeerMaxPeersState.UnsetDefaultDerived;
    public bool IsReadFailure => State == PeerMaxPeersState.ReadFailure;

    public int? EffectiveValue => State switch
    {
        PeerMaxPeersState.UnsetDefaultDerived => WatchdogBudgetFacts.DefaultBtMaxPeers,
        PeerMaxPeersState.ReadValue => Value,
        _ => null
    };
}

public sealed record ResourceSnapshot(
    DateTimeOffset BuiltAtUtc,
    TimeSpan MaxFactAge,
    SignalSample AggregateConnections,
    SignalSample ActiveCount,
    SignalSample ActiveLeecherCount,
    SignalSample EffectivePeersSum,
    SignalSample WorkingSetBytes,
    TriBool EngineRunning,
    IReadOnlyList<PeerMaxPeersRead> PeerReads,
    SignalSample AvailableDiskBytes)
{
    public bool IsCoreStale(DateTimeOffset now) => now - BuiltAtUtc > MaxFactAge;

    // §2.6: pressure uses OBSERVED aggregateConnections, never the nominal sum.
    public long ObservedConnections => AggregateConnections.CanExertPressure ? AggregateConnections.Value : 0;

    // D-84-02 / D-84-04: working-set availability is a TriBool from F18's Kleene.
    public TriBool WorkingSetKnown => WorkingSetBytes.Known;

    public bool OverSubscriptions =>
        EffectivePeersSum.CanExertPressure && EffectivePeersSum.Value > 0; // advisory threshold applied by evaluator vs budget
}

// The ONLY place that touches external sources. Two-level staleness:
//   * core snapshot stale beyond MaxFactAge  => GLOBAL hold/release (evaluator).
//   * an auxiliary signal older than AuxiliaryMaxAge => that signal becomes
//     Stale (Unknown-equivalent for pressure), NOT a global block.
public static class ResourceSnapshotBuilder
{
    public static readonly TimeSpan DefaultMaxFactAge = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan AuxiliaryMaxAge = TimeSpan.FromSeconds(60);

    public static ResourceSnapshot Build(
        DateTimeOffset builtAtUtc,
        TimeSpan maxFactAge,
        long? aggregateConnections,
        long? activeCount = null,
        long? activeLeecherCount = null,
        TriBool engineRunning = TriBool.True,
        long? workingSetBytes = null,
        DateTimeOffset? coreAsOf = null,
        DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? activeCountAsOf = null,
        DateTimeOffset? activeLeecherCountAsOf = null,
        DateTimeOffset? workingSetAsOf = null,
        IReadOnlyList<PeerMaxPeersRead>? peerReads = null,
        TimeSpan? auxiliaryMaxAge = null,
        long? availableDiskBytes = null,
        DateTimeOffset? availableDiskAsOf = null)
    {
        var aux = auxiliaryMaxAge ?? AuxiliaryMaxAge;
        var core = coreAsOf ?? builtAtUtc;

        var connections = Sample(aggregateConnections, connectionsAsOf ?? builtAtUtc, aux, builtAtUtc);
        var active = Sample(activeCount, activeCountAsOf ?? builtAtUtc, aux, builtAtUtc);
        var leechers = Sample(activeLeecherCount, activeLeecherCountAsOf ?? builtAtUtc, aux, builtAtUtc);
        var workingSet = Sample(workingSetBytes, workingSetAsOf ?? builtAtUtc, aux, builtAtUtc);
        var disk = Sample(availableDiskBytes, availableDiskAsOf ?? builtAtUtc, aux, builtAtUtc);
        var peers = (peerReads ?? Array.Empty<PeerMaxPeersRead>()).ToArray();

        // effectivePeersSum = Σ per-torrent effective bt-max-peers. Any read failure
        // makes the sum incomplete => Unknown (advisory only, never pressure).
        var effective = EffectivePeers(peers, builtAtUtc, aux);

        return new ResourceSnapshot(builtAtUtc, maxFactAge, connections, active, leechers,
            effective, workingSet, engineRunning, peers, disk);
    }

    // Staleness is applied relative to the build time. An unavailable provider is
    // Unknown (never zero); a value older than the auxiliary bound is Stale.
    private static SignalSample Sample(long? value, DateTimeOffset asOf, TimeSpan maxAge, DateTimeOffset builtAtUtc)
    {
        if (value is null) return new SignalSample(SignalHealth.Unknown, asOf, 0);
        return builtAtUtc - asOf > maxAge
            ? new SignalSample(SignalHealth.Stale, asOf, value.Value)
            : new SignalSample(SignalHealth.Available, asOf, value.Value);
    }

    private static SignalSample EffectivePeers(IReadOnlyList<PeerMaxPeersRead> peers,
        DateTimeOffset builtAtUtc, TimeSpan auxMaxAge)
    {
        if (peers.Count == 0) return new SignalSample(SignalHealth.Available, builtAtUtc, 0);
        if (peers.Any(p => p.IsReadFailure))
            return new SignalSample(SignalHealth.Unknown, builtAtUtc, 0);
        var sum = peers.Sum(p => (long)(p.EffectiveValue ?? 0));
        return new SignalSample(SignalHealth.Available, builtAtUtc, sum);
    }
}
