using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.PiecePriority;

// TASK 0.87 (F6, §2 / AD-87-01): configuration, frozen vocabularies and result
// model for the Gate-routed per-torrent piece-priority actuator. F6 is ACTUATION
// (unlike 0.86 F12 read-only diagnostics): it writes ONE engine option
// (bt-prioritize-piece) through the Gate. It registers NO C1 contributor and
// issues ZERO background bitfield/getPeers RPC.

// Shipped modes. Strict Sequential does not exist in aria2 1.37.0 (AD-87-01):
// it is deferred to a labelled head-heavy approximation / v2, never a shipped mode.
public enum PieceMode
{
    RarestFirst = 0,
    HeadTail = 1
}

// The ONLY legitimate sources of preview engagement — all user-initiated.
// None is never an engagement; there is no automatic engagement path (R-87-17/23).
public enum EngagementSource
{
    None = 0,
    NewDownloadDialog = 1,
    DownloadContextMenu = 2,
    PanelToggle = 3
}

public enum ApplyStatus
{
    NotRequested = 0,
    Applied = 1,
    GateBlocked = 2,
    Inert = 3,
    EngineUnavailable = 4
}

// §2.1 configuration. Percentages are validated, never silently clamped.
// Invalid config => inert + Doctor + journal (R-87-03/08).
public sealed record PiecePriorityConfig(
    int Version = 1,
    bool MasterEnabled = true,
    PieceMode DefaultMode = PieceMode.RarestFirst,
    double HeadPercent = 2.0,
    double TailPercent = 2.0,
    double PercentMax = 25.0,
    bool PreviewDefault = false)
{
    public static PiecePriorityConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (PercentMax <= 0 || PercentMax > 50) errors.Add("percent_max_out_of_range");
        if (HeadPercent <= 0 || HeadPercent > PercentMax) errors.Add("head_percent_out_of_range");
        if (TailPercent <= 0 || TailPercent > PercentMax) errors.Add("tail_percent_out_of_range");
        if (DefaultMode is < PieceMode.RarestFirst or > PieceMode.HeadTail) errors.Add("mode_out_of_range");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// A recorded user engagement. Source + timestamp are mandatory (R-87-18/21).
public sealed record EngagementRecord(
    string TorrentId,
    bool Engaged,
    EngagementSource Source,
    DateTimeOffset AtUtc);

// The persisted state: config + per-torrent engagement records. Versioned,
// atomically written (R-87-05/06/07/21).
public sealed record PiecePriorityState(
    int Version,
    PiecePriorityConfig Config,
    IReadOnlyDictionary<string, EngagementRecord> Engagements)
{
    public static PiecePriorityState CreateDefault() => new(
        1, PiecePriorityConfig.Default,
        new Dictionary<string, EngagementRecord>(StringComparer.OrdinalIgnoreCase));

    public PiecePriorityState WithConfig(PiecePriorityConfig config)
        => this with { Version = Math.Max(Version, 1), Config = config };

    public PiecePriorityState WithEngagement(EngagementRecord record)
    {
        var map = new Dictionary<string, EngagementRecord>(Engagements, StringComparer.OrdinalIgnoreCase);
        map[record.TorrentId] = record;
        return this with { Engagements = map };
    }
}

// The result of one Gate-routed apply request. All figures are Gannet
// derivations over engine inputs, labelled as such (§1.4). No result is an
// aria2 fact; PrioritizeValue is the exact string written to the engine.
public sealed record PieceApplyResult(
    string TorrentId,
    PieceMode Mode,
    long? HeadBytes,
    long? TailBytes,
    string PrioritizeValue,
    bool RestartRequired,
    bool Applied,
    ApplyStatus Status,
    string GateReason,
    bool SizeDeferred,
    string Disclosure,
    DateTimeOffset AsOfUtc,
    bool SequentialApproximation = false)
{
    public static readonly string NoPrioritizeValue = "";
}

// On-demand preview-ready result. Produced ONLY by an injected inspector read;
// this namespace never polls bitfield/getPeers (R-87-31/33/34).
public sealed record PiecePreviewReadyResult(
    string TorrentId,
    bool EstimatedReady,
    string Basis,
    DateTimeOffset AsOfUtc)
{
    public static readonly string DisclosureText =
        "Preview-ready is a Gannet estimate (on-demand bitfield or completedLength), not a playback guarantee.";
}

// Frozen honest-limits text for the panel (R-87-46) and journal disclosure.
public static class PieceFacts
{
    public const string HonestLimitsDisclosure =
        "Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. " +
        "v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. " +
        "Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled " +
        "head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate " +
        "cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. " +
        "No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated.";

    public const string SequentialDeferredDisclosure =
        "Sequential is deferred: aria2 1.37.0 has no strict ascending form for bt-prioritize-piece. " +
        "A Sequential request yields a labelled head-heavy approximation, never a true sequential download.";

    public const string SizeDeferredDisclosure =
        "File sizes were unknown at add time; aria2's 1M head/tail default is used until metadata arrives, " +
        "then head/tail bytes are recomputed (one restart).";
}

// Compile-time statement of the narrow-key discipline: F6 consumes ZERO
// background keys. bitfield/getPeers/files are forbidden on any cadence and may
// only be read on-demand by an explicit inspector caller (R-87-31/34).
public static class PieceNarrowKeys
{
    public static readonly string[] Consumed = Array.Empty<string>();

    public static bool IsForbidden(string key)
        => key is not null && (key.Equals("bitfield", StringComparison.OrdinalIgnoreCase)
            || key.Equals("getPeers", StringComparison.OrdinalIgnoreCase)
            || key.Equals("files", StringComparison.OrdinalIgnoreCase));

    public static bool IsNarrow(string key) => false; // F6 has no background consumption at all.
}
