using System;
using System.Collections.Generic;
using Gannet.Core.Rules; // TriBool / Kleene reused from F18 — never redefined here.

namespace Gannet.Core.Balance;

// TASK 0.85 (F4 -> Swarm Balance Controller, AD-85-01): ONE frozen composite,
// composed at BUILD time. The evaluator reads ONLY this frozen record — no live
// external reads — so it stays a pure function of (snapshot, config, state, now).
//
// AD-85-01: signals come exclusively from Observer NARROW keys:
//   numSeeders + connections -> seedRatio (connections is the "totalPeers" bound)
//   uploadSpeed + downloadSpeed -> uploadBalance
//   active running count -> activeTorrents
//   engine slot state -> engineRunning
// NO bitfield, NO getPeers, NO piece availability, NO new RPC.

// One signal with its own provenance (as-of) and health.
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

    public TriBool Known => Health == SignalHealth.Available ? TriBool.True : TriBool.Unknown;
}

public sealed record BalanceSnapshot(
    DateTimeOffset BuiltAtUtc,
    TimeSpan MaxFactAge,
    SignalSample Seeders,
    SignalSample Connections,
    SignalSample UploadSpeed,
    SignalSample DownloadSpeed,
    SignalSample ActiveTorrents,
    TriBool EngineRunning)
{
    public bool IsCoreStale(DateTimeOffset now) => now - BuiltAtUtc > MaxFactAge;

    // R-85-19: seedRatio = connected seeders / connected peers (numSeeders /
    // connections). A zero denominator means "not comparable" => null, which
    // exerts no pressure (Unknown is never zero or healthy).
    public double? SeedRatio =>
        Seeders.CanExertPressure && Connections.CanExertPressure && Connections.Value > 0
            ? (double)Seeders.Value / Connections.Value
            : null;

    public bool SeedRatioAvailable => SeedRatio is not null;

    // R-85-21: uploadBalance = aggregate uploadSpeed / aggregate downloadSpeed.
    // download == 0 with upload > 0 is a clearly non-leecher-heavy swarm, so it
    // is treated as good; both zero means "not comparable" => null.
    public double? UploadBalance =>
        UploadSpeed.CanExertPressure && DownloadSpeed.CanExertPressure
            ? DownloadSpeed.Value > 0
                ? (double)UploadSpeed.Value / DownloadSpeed.Value
                : UploadSpeed.Value > 0 ? double.MaxValue : (double?)null
            : null;

    public bool UploadBalanceAvailable => UploadBalance is not null;

    // The running-row count is only comparable when its sample is Available.
    public long? ActiveTorrentsValue => ActiveTorrents.CanExertPressure ? ActiveTorrents.Value : null;
}

// The ONLY place that touches external values. Two-level staleness:
//   * core snapshot older than MaxFactAge => GLOBAL hold/release (evaluator)
//   * an individual signal older than SignalMaxAge => that signal becomes Stale
//     (Unknown-equivalent for pressure), NOT a global block.
// The builder accepts plain values and provenance only — no engine/RPC handles.
public static class BalanceSnapshotBuilder
{
    public static readonly TimeSpan DefaultMaxFactAge = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SignalMaxAge = TimeSpan.FromSeconds(60);

    public static BalanceSnapshot Build(
        DateTimeOffset builtAtUtc,
        TimeSpan maxFactAge,
        long? numSeeders,
        long? connections,
        long? uploadSpeed,
        long? downloadSpeed,
        long? activeTorrents,
        TriBool engineRunning = TriBool.True,
        DateTimeOffset? coreAsOf = null,
        DateTimeOffset? seedersAsOf = null,
        DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? uploadSpeedAsOf = null,
        DateTimeOffset? downloadSpeedAsOf = null,
        DateTimeOffset? activeTorrentsAsOf = null,
        TimeSpan? signalMaxAge = null)
    {
        var maxAge = signalMaxAge ?? SignalMaxAge;
        var core = coreAsOf ?? builtAtUtc;

        return new BalanceSnapshot(
            builtAtUtc,
            maxFactAge,
            Sample(numSeeders, seedersAsOf ?? core, maxAge, builtAtUtc),
            Sample(connections, connectionsAsOf ?? core, maxAge, builtAtUtc),
            Sample(uploadSpeed, uploadSpeedAsOf ?? core, maxAge, builtAtUtc),
            Sample(downloadSpeed, downloadSpeedAsOf ?? core, maxAge, builtAtUtc),
            Sample(activeTorrents, activeTorrentsAsOf ?? core, maxAge, builtAtUtc),
            engineRunning);
    }

    // An unavailable provider is Unknown (never zero); a value older than the
    // signal bound is Stale. Both are non-pressure but still flagged in coverage.
    private static SignalSample Sample(long? value, DateTimeOffset asOf, TimeSpan maxAge, DateTimeOffset builtAtUtc)
    {
        if (value is null) return new SignalSample(SignalHealth.Unknown, asOf, 0);
        return builtAtUtc - asOf > maxAge
            ? new SignalSample(SignalHealth.Stale, asOf, value.Value)
            : new SignalSample(SignalHealth.Available, asOf, value.Value);
    }
}
