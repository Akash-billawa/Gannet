using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Gannet.Core.Engine;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §2.4, PC-83-03): one immutable composite snapshot, composed and
// frozen at BUILD time. The evaluator reads ONLY this frozen record — no live
// external reads — so it stays a pure function of (snapshot, rules, now) and
// satisfies R-83-09 (single timestamp), R-83-19 (determinism), R-83-20 (purity).

// A single torrent's frozen facts. Each auxiliary fact carries its own as-of time.
public sealed record TorrentFactSnapshot(
    string TorrentId,
    string? Status,                       // raw aria2 status (for errorCode availability, C-83-02)
    string? DerivedLifecycle,             // Gannet derived label (stalled/probing/...), not authority for errorCode
    TriBool IsSeeder,
    TriBool DownloadSpeedKnown, long DownloadSpeed,
    TriBool UploadSpeedKnown, long UploadSpeed,
    TriBool ProgressKnown, double ProgressPercent,
    TriBool RatioKnown, double Ratio,
    TriBool NumSeedersKnown, int NumSeeders,
    TriBool NumConnectionsKnown, int NumConnections,
    TriBool ErrorCodeKnown, int ErrorCode,  // C-83-02: only from raw status in {paused,error,complete,removed}
    TriBool IsPrivate,                       // C-83-05(b): re-derived from CURRENT info-dict evidence
    string? LaneId,
    TriBool HoldReasonKnown, TorrentHoldReason HoldReason,
    DateTimeOffset CoreAsOf,
    DateTimeOffset RatioAsOf, DateTimeOffset PrivacyAsOf, DateTimeOffset LaneAsOf,
    DateTimeOffset HoldReasonAsOf);

// Environment facts are Gannet-side aggregates over the snapshot plus cached OS/network
// probes read once per snapshot via IEnvironmentFactProvider (no new RPC, no polling loop).
public sealed record EnvironmentFactSnapshot(
    int ActiveCount,
    long TotalDownloadSpeed,
    long TotalUploadSpeed,
    TriBool EngineRunning,
    string? AdapterType = null,
    TriBool Metered = TriBool.Unknown,
    TriBool OnBattery = TriBool.Unknown,
    string? ForegroundApp = null);

public interface IEnvironmentFactProvider
{
    EnvironmentFactSnapshot Read(DateTimeOffset now);
}

public sealed record RuleSnapshot(
    ImmutableArray<TorrentFactSnapshot> Torrents,
    EnvironmentFactSnapshot Environment,
    DateTimeOffset BuiltAtUtc,
    TimeSpan MaxFactAge)
{
    public bool IsStale(DateTimeOffset now) => now - BuiltAtUtc > MaxFactAge;
}

// Builder: captures the five external facts at build time with provenance, applying
// per-fact staleness (an auxiliary fact stale beyond its bound becomes Unknown, not
// a global block — PC-83-03 point 3). This factory is the ONLY place that touches
// the external sources; evaluation never does.
public static class RuleSnapshotBuilder
{
    public static readonly TimeSpan DefaultMaxFactAge = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan AuxiliaryMaxAge = TimeSpan.FromSeconds(30);

    // C-83-02: errorCode is meaningful only when the RAW aria2 status is one of these.
    public static readonly IReadOnlySet<string> ErrorCodeAuthoritativeStatuses =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "paused", "error", "complete", "removed" };

    public static TriBool PrivacyFromInfoDict(bool dictPresent, bool privateKeyPresent, bool privateValue)
    {
        // Reviewer C-83-05(b): absent private key INSIDE a present parsed dict genuinely means
        // public; absent DICT means Unknown. The original bug conflated the two.
        if (!dictPresent) return TriBool.Unknown;
        if (!privateKeyPresent) return TriBool.False;   // present dict, no private key => public
        return Kleene.FromBool(privateValue);
    }

    public static TriBool ErrorCodeAvailability(string? rawStatus)
    {
        if (rawStatus is null) return TriBool.Unknown;
        return ErrorCodeAuthoritativeStatuses.Contains(rawStatus) ? TriBool.True : TriBool.Unknown;
    }

    // C-83-01: holdReason mapping is total and value-checked against the existing 14.
    // TorrentQueueLane.LaneHoldReason is already typed TorrentHoldReason (same enum);
    // still value-check defensively (an out-of-range int cast must become Unknown).
    public static TriBool TryMapHoldReason(TorrentHoldReason candidate, out TorrentHoldReason mapped)
    {
        if (Enum.IsDefined(typeof(TorrentHoldReason), candidate))
        {
            mapped = candidate;
            return TriBool.True;
        }
        mapped = default;
        return TriBool.Unknown;
    }
}
