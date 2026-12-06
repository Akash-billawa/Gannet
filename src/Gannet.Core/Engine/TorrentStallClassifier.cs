namespace Gannet.Core.Engine;

// TASK 0.53 (Feature F12 / B6, spec pages 9, 16, 19, 24, 26):
// The stall classifier. aria2 aborts a BitTorrent download that sits at
// zero download speed for bt-stop-timeout seconds while the payload is
// incomplete (BtStopDownloadCommand.cc). That stop is NOT an error - the
// spec mandates a dedicated "Stalled" state with a Retry action.
//
// This class is deliberately pure (no clocks, no engine, no settings
// reads) so the Shell's engine-event handler can call it from any thread
// and the unit tests can pin its truth table exhaustively.
public static class TorrentStallClassifier
{
    /// <summary>Visible UI status text (spec: the status column/badge reads "Stalled", never "Error").</summary>
    public const string StalledStatusText = "Stalled";

    // aria2 errorCodes associated with a bt-stop-timeout stop:
    //   24 - "Download aborted."
    //   28 - "Timeout."
    //   8  - "No URI available." - the error this aria2 build (1.37.0,
    //         BtStopDownloadCommand abort) actually reports for a torrent
    //         that sat at zero download speed for bt-stop-timeout seconds.
    //         Verified live on 2026-11-16 in the task-0.53 disposable run:
    //         bt-stop-timeout=5, no seeder, payload incomplete -> the GID
    //         transitions to status=error, errorCode=8, numSeeders=0.
    // The message fallback covers patched/translated strings. Other codes
    // (notably 13 / 18 - disk/file faults, or 1/2 - generic network) are
    // never stalls.
    private static bool IsTimeoutCode(string? code)
        => code?.Trim() is "24" or "28" or "8";

    private static bool IsHardFaultCode(string? code)
        => code?.Trim() is "13" or "18";

    private static bool IsTimeoutMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var m = message.Trim();
        return m.Contains("Download aborted", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Timeout", StringComparison.OrdinalIgnoreCase)
            || m.Contains("No URI available", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when an aria2 stop of an incomplete BitTorrent job is a
    /// bt-stop-timeout stall (the job was submitted with a positive stall
    /// timeout, the payload never completed, and the stop is a timeout
    /// abort) rather than a generic failure. Never true for HTTP jobs,
    /// for StallTimeoutSeconds == 0 (Off), or once the payload completed.
    /// </summary>
    public static bool IsStallTimeoutStop(
        bool isTorrent,
        int configuredStallTimeoutSeconds,
        bool isPayloadComplete,
        string? aria2Status,
        string? aria2ErrorCode,
        string? aria2ErrorMessage,
        TimeSpan? zeroSpeedElapsed = null)
    {
        if (!isTorrent) return false;
        if (configuredStallTimeoutSeconds <= 0) return false;
        if (isPayloadComplete) return false;

        // Hard faults are never stalls.
        if (IsHardFaultCode(aria2ErrorCode)) return false;

        // A proven zero-speed duration at or beyond the configured window
        // is a stall regardless of the error surface.
        if (zeroSpeedElapsed.HasValue &&
            zeroSpeedElapsed.Value >= TimeSpan.FromSeconds(configuredStallTimeoutSeconds))
        {
            return true;
        }

        var status = aria2Status?.Trim();
        var isStopped = string.Equals(status, "error", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "removed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "stopped", StringComparison.OrdinalIgnoreCase);
        if (!isStopped) return false;

        return IsTimeoutCode(aria2ErrorCode) || IsTimeoutMessage(aria2ErrorMessage);
    }

    /// <summary>
    /// Builds the row diagnostic persisted on a Stalled transition, e.g.
    /// "Stalled (no download progress for 5 s). Click Retry to try again."
    /// </summary>
    public static string FormatStalledDiagnostic(int timeoutSeconds)
        => $"{StalledStatusText} (no download progress for {FormatDuration(timeoutSeconds)}). Click Retry to try again.";

    /// <summary>Whole-second durations ("5 s", "30 min", "1 h 30 min").</summary>
    public static string FormatDuration(int totalSeconds)
    {
        if (totalSeconds <= 0) return "0 s";
        var t = TimeSpan.FromSeconds(totalSeconds);
        if (t.TotalHours >= 1)
            return t.Minutes > 0 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalHours} h";
        if (t.TotalMinutes >= 1)
            return t.Seconds > 0 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{(int)t.TotalMinutes} min";
        return $"{t.Seconds} s";
    }
}
