using System;
using System.Collections.Generic;

namespace Gannet.Core.Engine;

// TASK 0.71 (P0 Review blockers R1/R3, W1/W6): the shared, reusable vocabulary
// that the 25-feature spec references but never defined. Every value here is
// pure and deterministic; nothing reads process state or settings files.
// Numeric values are stable and persisted-friendly (never reorder).

// R1: the canonical 14-value hold-reason list. The original spec listed 12;
// Scan (F24) was used but missing, and Parked/Cooldown gate states were
// undefined. These two were added explicitly per Review R1.
public enum TorrentHoldReason
{
    None = 0,
    UserPaused = 1,
    QueueSlotWait = 2,          // F5 lane concurrency slot full
    ScheduleHold = 3,           // F19 quiet/scheduled hold window
    LowDiskReserve = 4,         // F20 free space below reserve threshold
    DiskFullError = 5,          // F22 aria2 errorCode 9 disk full
    VpnAdapterDown = 6,         // F23 bound network adapter missing / IP lost
    ResourceBudgetHold = 7,     // F10 / F25 peer / RAM / open-file budget exceeded
    MetadataProbeWait = 8,      // F24 pause-metadata / preflight file-selection gate
    Scan = 9,                   // F24 filename/path/content security scan hold (Review R1)
    TrackerFailureBackoff = 10, // F2 / F16 all tiers failing, waiting for backoff retry
    IntegrityVerifyPending = 11,// verifyIntegrityPending hash check in progress
    DoctorQuarantine = 12,      // F1 / F22 Doctor diagnosis awaiting user AskFirst
    GateCooldown = 13           // shared Gate cool-down / circuit-breaker / flap guard
}

// R1: TorrentOperationalPosture defines the previously-undefined "Parked" and
// "NeedsAttention" states used as torrent destinations in three features.
public enum TorrentOperationalPosture
{
    Queued,
    ProbingMetadata,
    Downloading,
    Seeding,
    PausedByUser,
    Parked,
    NeedsAttention,
    Stalled,
    Completed,
    Error
}

// Core-side mirror of Shell's DownloadState (Saved integer values 0..8). Kept
// in Core so the shared classifier/policies never depend on the Shell layer.
// Map from DownloadState by value at the Shell boundary.
public enum TorrentLifecycleState
{
    Probing = 0,
    Running = 1,
    Paused = 2,
    Completed = 3,
    Cancelled = 4,
    Error = 5,
    Queued = 6,
    Seeding = 7,
    Stalled = 8
}

// R1: "Lane" governs queue behavior in features 5, 10, 20 and 22 but was never
// defined. A lane is a volume-and-class scheduling unit.
public sealed record TorrentQueueLane(
    string LaneId,
    string DisplayName,
    string VolumeRoot,
    int MaxActiveSlots,
    TorrentHoldReason LaneHoldReason)
{
    public bool IsLanePaused => LaneHoldReason != TorrentHoldReason.None;

    public TorrentQueueLane WithHold(TorrentHoldReason reason) => this with { LaneHoldReason = reason };
    public TorrentQueueLane WithRelease() => this with { LaneHoldReason = TorrentHoldReason.None };
}

// R1 / Section 4: four-level autonomy scheme. AskFirst is the mandatory
// default for private torrents and destructive/restart actions; Automatic is
// only for safe reversible actions and is still subject to the Gate.
public enum TorrentAutonomyLevel
{
    Off = 0,
    AdviseOnly = 1,
    AskFirst = 2,
    Automatic = 3
}

// R6/W6 + R7/W7 (P0 Review blockers): the Observer polling budget, Journal
// storage sizing, thinning/retention schedule, and the exact aria2 6-option
// live changeOption whitelist. Pure constants - the numbers a implementer can
// default, converted from the spec's "capped in Settings" statement.
public static class TorrentObserverSizingBudget
{
    // Observer polling (R3 Q3: explicit HTTP polling, no WebSocket push).
    public const int ActivePollIntervalMs = 1500;
    public const int IdlePollIntervalMs = 5000;

    // Journal database sizing (W6): per-torrent-per-day byte budget and the
    // hard cap on the whole journal database.
    public const int MaxJournalBytesPerTorrentPerDay = 65_536;
    public const long MaxJournalDatabaseBytes = 50L * 1024 * 1024;

    // Retention / thinning schedule (W6).
    public const int ThinAfterDays = 7;
    public const int RetainSummaryDays = 30;

    // Section 3 Table 2: exactly six per-torrent options change live on a
    // running download without an engine restart; every other option is
    // restart- or add-time only.
    public static readonly IReadOnlySet<string> LivePerTorrentOptions =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "bt-max-peers", "bt-request-peer-speed-limit", "bt-remove-unselected-file",
            "force-save", "max-download-limit", "max-upload-limit"
        };

    public static bool IsLivePerTorrentOption(string key)
        => !string.IsNullOrWhiteSpace(key) && LivePerTorrentOptions.Contains(key);
}

// R2: machine-readable 7-phase build order (the spec shipped this only as a
// low-resolution raster). Phase 1 is the shared-system foundation this task
// delivers; phases 2-7 are future features built on top of it.
public static class TorrentBuildOrder
{
    public sealed record Phase(int Number, string Name, string Features);

    public static readonly IReadOnlyList<Phase> Phases = new[]
    {
        new Phase(1, "Shared System (Observer, Journal, HoldReason, Gate)", "F0 foundation"),
        new Phase(2, "Engine & Doctor Casebook", "F1-F6"),
        new Phase(3, "Configuration, Lineage & Linter", "F7-F11"),
        new Phase(4, "Diagnostics & Health Score", "F12-F17"),
        new Phase(5, "Automation, Rules & Storage Manager", "F18-F22"),
        new Phase(6, "Security, VPN Guard, Scanner & Resource Budget", "F23-F25"),
        new Phase(7, "End-to-End Verification", "all")
    };
}

// R3: settled Open Questions that gate the Observer. HTTP polling budget is
// explicit because aria2 pushes notifications over WebSocket only, while
// Gannet's RPC client is loopback HTTP JSON-RPC (POST /jsonrpc, system.multicall).
public static class TorrentObserverContract
{
    // Aliases of TorrentObserverSizingBudget so the polling/live-option facts
    // have a single source of truth (R3 Q3 + Section 3 Table 2).
    public const int ActivePollMilliseconds = TorrentObserverSizingBudget.ActivePollIntervalMs;
    public const int IdlePollMilliseconds = TorrentObserverSizingBudget.IdlePollIntervalMs;

    // Q4: exactly six per-torrent options change live without an engine restart.
    public static readonly IReadOnlySet<string> LivePerTorrentOptions = TorrentObserverSizingBudget.LivePerTorrentOptions;

    // Q4: live global options (disk-cache is startup-only).
    public static readonly IReadOnlySet<string> LiveGlobalOptions =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "max-concurrent-downloads", "max-overall-download-limit",
            "max-overall-upload-limit", "bt-max-open-files", "log-level"
        };

    // Q7: Gannet stops its managed child aria2c.exe on exit and reconciles the
    // session on startup.
    public const bool StopsEngineOnExit = true;
}

// R2: the engineered vocabulary glossary (Lane / NeedsAttention / Parked /
// Scan) so the UI and docs can render a single source of truth.
public static class TorrentVocabulary
{
    public sealed record Term(string Name, string Definition);

    public static readonly IReadOnlyList<Term> Terms = new[]
    {
        new Term("Lane", "A volume-and-class scheduling unit (id, display name, volume root, max active slots, hold reason) governing concurrency, quota, low-disk and disk-full policy."),
        new Term("Parked", "A torrent held by an automatic, recoverable guard that clears on its own (slot wait, schedule, low-disk reserve, resource budget, metadata probe, tracker backoff, integrity verify, gate cooldown)."),
        new Term("NeedsAttention", "A torrent held by a user-decision, security or hardware condition requiring intervention (disk full, VPN down, security scan flagged, doctor quarantine, or any hold needing user action)."),
        new Term("Scan", "F24 post-metadata filename/path/content security scan hold; added to the canonical hold-reason list per Review R1.")
    };
}

// F10 / F25: shared quota vocabulary used by the resource lint and connection
// budget. Pure constants; policy decisions stay with the owning feature.
public static class TorrentQuotaPolicy
{
    public const int DefaultMaxOpenFiles = 100;
    public const int DefaultMaxOverallPeers = 200;
    public const long DefaultDiskReserveBytes = 512L * 1024 * 1024;

    public static bool IsBudgetExceeded(int current, int limit)
        => limit > 0 && current >= limit;
}
