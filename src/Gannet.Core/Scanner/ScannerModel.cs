using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Scanner;

// TASK 0.90 (F24, §2.2): scan result vocabulary. Unknown/Error are never
// rendered as clean or infected.
public enum ScanResult
{
    Clean = 0,
    ThreatDetected = 1,
    Unknown = 2,
    Error = 3
}

public enum ScannerType
{
    Defender = 0,
    Custom = 1
}

public enum FileAction
{
    Quarantine = 0,
    Restore = 1
}

// AD-90-02: defaults respect the shared Gate (cap 6, cooldown 300 s). Config
// values are advisory hints that must be >= the Gate limits.
public sealed record ScannerConfig(
    int Version = 1,
    bool MasterEnabled = true,
    bool ScanOnCompletion = true,
    ScannerType ScannerType = ScannerType.Defender,
    string CustomCommandTemplate = "",
    string QuarantineDirectory = "",
    bool AutoQuarantine = false,
    int ScanTimeoutMs = 300000,
    int MaxQuarantinePerDay = 6,
    int QuarantineCooldownMs = 300000)
{
    public const int GateDailyCap = 6;
    public const int GateCooldownMs = 300000;

    public static ScannerConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (ScanTimeoutMs <= 0) errors.Add("timeout_out_of_range");
        if (MaxQuarantinePerDay < GateDailyCap) errors.Add("quarantine_cap_below_gate");
        if (QuarantineCooldownMs < GateCooldownMs) errors.Add("quarantine_cooldown_below_gate");
        if (ScannerType == ScannerType.Custom && string.IsNullOrWhiteSpace(CustomCommandTemplate))
            errors.Add("empty_custom_command");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// Injected scan observation (exit code + parsed output are real engine results,
// labelled as such).
public sealed record ScanObservation(
    string TorrentId,
    string FilePath,
    ScanResult Result,
    int ExitCode,
    IReadOnlyList<string> ThreatNames,
    DateTimeOffset AsOfUtc);

// Gate-attributed file action. The shipped host performs the MOVE and reports
// the resulting paths.
public sealed record FileActionResult(
    FileAction Action,
    string TorrentId,
    bool Applied,
    string GateReason,
    string SourcePath,
    string DestinationPath,
    bool RecordedOptIn,
    string Disclosure,
    DateTimeOffset AsOfUtc);

// AD-90-04: allowlist validation result. Tokens are already shell-free.
public sealed record CommandValidation(
    bool Valid,
    IReadOnlyList<string> Tokens,
    string Reason);

public static class ScannerFacts
{
    public const string HonestLimitsDisclosure =
        "F24 scans post-completion, not on-access — there is no real-time engine hook. " +
        "Quarantine is a MOVE, never a delete: the file leaves its original path but remains recoverable " +
        "through user-initiated restore. Quarantine requires a recorded per-torrent opt-in; it is never " +
        "automatic. The shared Gate governs (daily cap 6, cool-down 300 s); config values are advisory " +
        "hints that may only tighten it. Custom commands use an allowlist of {path}/{file} tokens and " +
        "ProcessStartInfo.ArgumentList with no shell; only & | ; < > are rejected. An Unknown scan " +
        "result (timeout/error) is never clean, and the file stays held. Windows Defender may be absent; " +
        "no third-party scanner is bundled.";

    public static readonly string[] JournalKinds =
    {
        "scanner.scan_started", "scanner.scan_completed", "scanner.quarantine_requested",
        "scanner.quarantine_completed", "scanner.restore_requested", "scanner.restore_completed",
        "scanner.config_changed", "scanner.flag_changed", "scanner.recovered", "scanner.invalid_store"
    };
}

// F24 adds no background polling and no forbidden key.
public static class ScannerNarrowKeys
{
    public static readonly string[] Consumed = Array.Empty<string>();
    public static bool IsForbidden(string key)
        => key is not null && (key.Equals("bitfield", StringComparison.OrdinalIgnoreCase)
            || key.Equals("getPeers", StringComparison.OrdinalIgnoreCase)
            || key.Equals("files", StringComparison.OrdinalIgnoreCase)
            || key.Equals("scannerPoll", StringComparison.OrdinalIgnoreCase));
}
