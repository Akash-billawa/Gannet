using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Rules; // TriBool is REUSED from F18 — never redefined here.

namespace Gannet.Core.Health;

// TASK 0.86 (F12, §2.1/§2.2): ONE frozen composite per torrent, composed at
// BUILD time from Observer NARROW keys only. The evaluator reads ONLY this
// frozen record — no live external reads — so it stays a pure function of
// (snapshot, config, now). Mirrors 0.84 ResourceSnapshot / 0.85 BalanceSnapshot.
//
// Narrow keys consumed: numSeeders, connections, seeder, status, downloadSpeed,
// uploadSpeed, completedLength, totalLength. NO bitfield, NO getPeers, NO RPC.

// One numeric signal with its own provenance (as-of) and health.
public sealed record SignalSample(
    SignalHealth Health,
    DateTimeOffset AsOfUtc,
    long Value = 0)
{
    public bool IsAvailable => Health == SignalHealth.Available;
    public bool IsUnknown => Health == SignalHealth.Unknown;
    public bool IsStale => Health == SignalHealth.Stale;

    // Only an Available sample may exert influence. Unknown/Stale => excluded
    // from the weighted numerator, never silently read as zero.
    public bool CanContribute => Health == SignalHealth.Available;
}

// The string-valued `status` narrow key carries the same provenance.
public sealed record StatusSample(SignalHealth Health, DateTimeOffset AsOfUtc, string? Value = null)
{
    public bool IsAvailable => Health == SignalHealth.Available && !string.IsNullOrEmpty(Value);
    public bool IsUnknown => !IsAvailable;
    public bool IsStale => Health == SignalHealth.Stale;
    public bool CanContribute => IsAvailable;
}

public sealed record HealthSnapshot(
    string TorrentId,
    DateTimeOffset BuiltAtUtc,
    TimeSpan MaxFactAge,
    SignalSample NumSeeders,
    SignalSample Connections,
    SignalSample Seeder,
    StatusSample Status,
    SignalSample DownloadSpeed,
    SignalSample UploadSpeed,
    SignalSample CompletedLength,
    SignalSample TotalLength,
    SignalSample TrackerAnnounce,
    SignalSample SwarmAge,
    TriBool EngineRunning = TriBool.True)
{
    public bool IsCoreStale(DateTimeOffset now) => now - BuiltAtUtc > MaxFactAge;

    // R-86-09/R-86-10: seed ratio = numSeeders / connections, among CONNECTED
    // peers. connections == 0 => Unknown (null), never 0 and never a divide-by-zero.
    public double? SeedRatio =>
        NumSeeders.CanContribute && Connections.CanContribute && Connections.Value > 0
            ? (double)NumSeeders.Value / Connections.Value
            : null;

    public bool SeedRatioAvailable => SeedRatio is not null;

    // R-86-14/R-86-15: progress = completedLength / totalLength. totalLength == 0
    // => Unknown (null), never 0.
    public double? Progress =>
        CompletedLength.CanContribute && TotalLength.CanContribute && TotalLength.Value > 0
            ? (double)CompletedLength.Value / TotalLength.Value
            : null;

    public bool ProgressAvailable => Progress is not null;

    // R-86-11: transfer activity from the two speed narrow keys. If neither is
    // Available the figure is Unknown; if only one is Available the missing one
    // contributes 0 bytes/s (a known absence of that reading, not a fabricated
    // speed). This is a Gannet derivation, never an engine fact.
    public double? TransferBytesPerSec
    {
        get
        {
            if (!DownloadSpeed.CanContribute && !UploadSpeed.CanContribute) return null;
            var d = DownloadSpeed.CanContribute ? DownloadSpeed.Value : 0;
            var u = UploadSpeed.CanContribute ? UploadSpeed.Value : 0;
            return d + u;
        }
    }

    public bool HasEngineError => Status.CanContribute
        && string.Equals(Status.Value, "error", StringComparison.OrdinalIgnoreCase);
}

// The ONLY place that touches narrow-key values. Two-level staleness:
//   * core older than MaxFactAge => whole result stale/unknown (service/evaluator)
//   * a signal older than SignalMaxAge => that signal becomes Stale
//     (Unknown-equivalent), NOT a global block.
// The builder accepts plain values and provenance only — no engine/RPC handles.
// Tracker health and swarm age are deliberately NOT inputs: v1 CANNOT observe
// them (B5/B6/B7), so both samples are always constructed Unknown.
public static class HealthSnapshotBuilder
{
    public static readonly TimeSpan DefaultMaxFactAge = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SignalMaxAge = TimeSpan.FromSeconds(60);

    public static HealthSnapshot Build(
        string torrentId,
        DateTimeOffset builtAtUtc,
        TimeSpan maxFactAge,
        long? numSeeders,
        long? connections,
        long? downloadSpeed,
        long? uploadSpeed,
        long? completedLength,
        long? totalLength,
        string? status = null,
        bool? seeder = null,
        TriBool engineRunning = TriBool.True,
        DateTimeOffset? coreAsOf = null,
        DateTimeOffset? numSeedersAsOf = null,
        DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? seederAsOf = null,
        DateTimeOffset? statusAsOf = null,
        DateTimeOffset? downloadSpeedAsOf = null,
        DateTimeOffset? uploadSpeedAsOf = null,
        DateTimeOffset? completedLengthAsOf = null,
        DateTimeOffset? totalLengthAsOf = null,
        TimeSpan? signalMaxAge = null)
    {
        var maxAge = signalMaxAge ?? SignalMaxAge;
        var core = coreAsOf ?? builtAtUtc;

        return new HealthSnapshot(
            torrentId,
            builtAtUtc,
            maxFactAge,
            Sample(numSeeders, numSeedersAsOf ?? core, maxAge, builtAtUtc),
            Sample(connections, connectionsAsOf ?? core, maxAge, builtAtUtc),
            Sample(seeder is null ? (long?)null : seeder.Value ? 1 : 0, seederAsOf ?? core, maxAge, builtAtUtc),
            StatusSampleOf(status, statusAsOf ?? core, maxAge, builtAtUtc),
            Sample(downloadSpeed, downloadSpeedAsOf ?? core, maxAge, builtAtUtc),
            Sample(uploadSpeed, uploadSpeedAsOf ?? core, maxAge, builtAtUtc),
            Sample(completedLength, completedLengthAsOf ?? core, maxAge, builtAtUtc),
            Sample(totalLength, totalLengthAsOf ?? core, maxAge, builtAtUtc),
            // B5 CANNOT: no scrape/announce result observable in v1.
            new SignalSample(SignalHealth.Unknown, builtAtUtc, 0),
            // B7 CANNOT: no Gannet-side torrent-added timestamp in v1.
            new SignalSample(SignalHealth.Unknown, builtAtUtc, 0),
            engineRunning);
    }

    private static SignalSample Sample(long? value, DateTimeOffset asOf, TimeSpan maxAge, DateTimeOffset builtAtUtc)
    {
        if (value is null) return new SignalSample(SignalHealth.Unknown, asOf, 0);
        return builtAtUtc - asOf > maxAge
            ? new SignalSample(SignalHealth.Stale, asOf, value.Value)
            : new SignalSample(SignalHealth.Available, asOf, value.Value);
    }

    private static StatusSample StatusSampleOf(string? value, DateTimeOffset asOf, TimeSpan maxAge, DateTimeOffset builtAtUtc)
    {
        if (string.IsNullOrEmpty(value)) return new StatusSample(SignalHealth.Unknown, asOf, null);
        return builtAtUtc - asOf > maxAge
            ? new StatusSample(SignalHealth.Stale, asOf, value)
            : new StatusSample(SignalHealth.Available, asOf, value);
    }
}
