using System;
using System.Collections.Generic;

namespace Gannet.Core.SwarmRecovery;

// TASK 0.88 (F2, §8): Doctor cases. Each names its test, confidence basis and
// autonomy default; never auto-fixes payload or bypasses the Gate (R-88-47).
public sealed record SwarmDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class SwarmRecoveryDoctor
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<SwarmDoctorCase> Cases = new[]
    {
        new SwarmDoctorCase("recovery_attempts_exhausted",
            "Consecutive stalls with no progress after MaxRecoveryAttempts",
            "injected progress state + attempt count", "AskFirst",
            "Circuit-break after the budget; the swarm may be genuinely dead. No endless restart loop."),
        new SwarmDoctorCase("private_torrent_stalled",
            "Stalled torrent whose privacy is Private or Unknown",
            "metadata-derived TorrentPrivacy tri-state", "AdviseOnly",
            "Private/Unknown torrents are advisory only — no tracker substitution, no auto restart."),
        new SwarmDoctorCase("dht_disabled",
            "Global DHT-enabled flag false",
            "settings-derived global flag (not engine-observed)", "AdviseOnly",
            "Recommend enabling DHT; never restart aria2 or rotate bootstrap nodes (aria2 CANNOT)."),
        new SwarmDoctorCase("substitute_list_invalid",
            "Substitute-tracker list empty or malformed",
            "URI well-formedness validation", "AskFirst",
            "Invalid policy/data leaves tracker substitution inert; no value is silently clamped."),
        new SwarmDoctorCase("swarm_recovery_disabled_while_expected",
            "MasterEnabled false with a persisted config",
            "config flag + store presence", "AskFirst",
            "User may expect recovery but the actuator is inert."),
        new SwarmDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer store version not understood; actuator inert."),
        new SwarmDoctorCase("pex_lsd_global_add_only",
            "Global PEX/LSD disabled while a public torrent stalls",
            "aria2 1.37.0 ADD_ONLY option classification", "AdviseOnly",
            "PEX/LSD are global add-time options; F2 advises only and never toggles them per torrent.")
    };
}
