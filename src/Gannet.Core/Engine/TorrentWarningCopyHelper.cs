namespace Gannet.Core.Engine;

// TASK 0.47 (Feature F6 / A6, spec page 4, "Five explicit warning triggers"):
// the Page-4 warning copies, centralized so the spec, the Core model, and the
// Settings UI can never drift apart. Pure, deterministic — every predicate is
// a closed-form function of its inputs; nothing here reads process state,
// environment variables, or settings files.
public static class TorrentWarningCopyHelper
{
    // ---- Exact Page-4 strings (byte-for-byte) ----------------------------

    public const string DhtOffWarning =
        "Turning off DHT also turns off UDP trackers, which many public torrents rely on. Magnets may stop finding peers.";

    public const string RequireEncryptedPayloadWarning =
        "Peers without encryption support are skipped. Expect fewer peers and slower starts.";

    public const string UnlimitedUploadWhileSeedingWarning =
        "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";

    public const string EngineRestartWarning =
        "Applying this restarts the torrent engine. Active torrents pause for a few seconds, then resume.";

    // "When this torrent finishes, Gannet will delete N file(s) (X) that you
    // did not select." — the file / files pluralization is part of the exact
    // spec copy (page 4). formattedSize is pre-rendered by the caller.
    public static string FormatDeleteUnselectedFilesWarning(int fileCount, string formattedSize)
        => $"When this torrent finishes, Gannet will delete {fileCount} {(fileCount == 1 ? "file" : "files")} ({formattedSize}) that you did not select.";

    // ---- Warning predicates ------------------------------------------------

    // Warning 1: DHT off. Hidden when DHT is on (the default); shown when
    // the operator turns DHT (IPv4) off — DHT also silences UDP trackers.
    public static bool ShouldShowDhtOffWarning(bool enableDht) => !enableDht;

    // Warning 2: Require encrypted payload. Shown only when the encryption
    // mode is the third (RC4-payload) state; false for legacy/obfuscation.
    public static bool ShouldShowRequireEncryptedPayloadWarning(TorrentEncryptionMode mode)
        => mode == TorrentEncryptionMode.RequireEncryptedPayload;

    // Warning 3: Unlimited upload while seeding. Shown only when the seed
    // goal is something other than "Don't seed" AND BOTH upload limits are
    // unlimited (0 = inherit/unlimited). Hidden the moment a positive cap is
    // entered, or the seed goal returns to "Don't seed".
    public static bool ShouldShowUnlimitedUploadWhileSeedingWarning(
        TorrentSeedGoalMode seedGoal, long overallUploadLimitBytes, long perTorrentUploadLimitBytes)
        => seedGoal != TorrentSeedGoalMode.NoSeed
           && overallUploadLimitBytes <= 0
           && perTorrentUploadLimitBytes <= 0;

    // TASK 0.70 Safety Invariant 8: "one-time hint" - once acknowledged it
    // stays hidden until a reset/re-arm clears the flag.
    public static bool ShouldShowUnlimitedUploadHintOnce(
        bool warningApplies, bool hintDismissed) => warningApplies && !hintDismissed;
}

// One-time hint acknowledgement state (process-local; not a settings field so
// settings.json and golden exports stay byte-identical).
public sealed class UnlimitedUploadSeedingHintState
{
    public bool Dismissed { get; private set; }
    public void Dismiss() => Dismissed = true;
    public void ReArm() => Dismissed = false;
}
