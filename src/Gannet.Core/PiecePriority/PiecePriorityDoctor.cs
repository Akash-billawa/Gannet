using System;
using System.Collections.Generic;

namespace Gannet.Core.PiecePriority;

// TASK 0.87 (F6, §8 / R-87-48): Doctor cases. Each names its test, confidence
// basis and autonomy default; never auto-fixes payload or bypasses the Gate.
public sealed record PieceDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class PiecePriorityDoctor
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<PieceDoctorCase> Cases = new[]
    {
        new PieceDoctorCase("gate_budget_blocked",
            "Repeated applies blocked by Gate cool-down/cap/flap guard",
            "Gate decision reason + budget counters", "AskFirst",
            "Mode change is not instant; the UI shows the Gate reason and next-eligible latency."),
        new PieceDoctorCase("private_restart_ask_first",
            "Restart-scope apply on a private tracker torrent",
            "is_private + Gate EffectiveLevel", "AskFirst",
            "Private torrents require explicit consent before a restart-based apply; never auto-restart."),
        new PieceDoctorCase("metadata_pending_size",
            "Magnet-added download with unknown file sizes at apply time",
            "fileSize null + aria2 SIZE=1M default", "AdviseOnly",
            "Uses the 1M head/tail default, journals piece.size_deferred, recomputes on metadata completion."),
        new PieceDoctorCase("invalid_config_store",
            "Load/validate piece-priority config JSON",
            "parse + strict percent/mode validation", "AskFirst",
            "Invalid config leaves the actuator inert; no value is silently clamped."),
        new PieceDoctorCase("piece_disabled_while_expected",
            "MasterEnabled false with a persisted config/engagement",
            "config flag + store presence", "AskFirst",
            "User may expect head/tail priority but the actuator is inert."),
        new PieceDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer store version not understood; actuator inert."),
        new PieceDoctorCase("sequential_requested",
            "User requested a mode aria2 cannot provide (strict sequential)",
            "AD-87-01 capability binding (aria2 1.37.0)", "AdviseOnly",
            "Delivered as a labelled head-heavy approximation or deferred to v2; never claimed as true sequential.")
    };
}

// §8: centrally registered event kinds for the redaction byte-scan and Shell
// timeline (R-87-49/50/51).
public static class PieceJournalKinds
{
    public static readonly string[] All =
    {
        "piece.mode_changed", "piece.apply_requested", "piece.gate_blocked",
        "piece.restart_pending", "piece.preview_engaged", "piece.preview_disengaged",
        "piece.config_changed", "piece.flag_changed", "piece.recovered",
        "piece.invalid_store", "piece.size_deferred"
    };

    public static bool IsPieceKind(string kind) => Array.IndexOf(All, kind) >= 0;
}
