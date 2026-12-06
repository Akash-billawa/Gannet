using System.IO;

namespace Gannet.Core.Engine;

// Identity check for a candidate aria2 process we are about to classify as a
// Gannet engine orphan. Every input is observable from outside (process table,
// file system, a local pid record); nothing here trusts the engine alone.
// The gatekeeper rule: never kill an arbitrary process. An orphan is only
// ever killed when ALL of these agree: (a) image path equals the bundled
// aria2c.exe, (b) its recorded start tick matches the record (defeats pid
// reuse), (c) the record came from an earlier, now-dead Gannet process
// (single-instance mutex guarantees no active Gannet owns it).
public static class EngineProcessTrust
{
    public enum Decision
    {
        // Record/process mismatch on any leg: never terminate.
        NotOurs,
        // Identity verified for an earlier (hard-killed) session.
        VerifiedOrphan,
        // Record is stale (no such process); delete it, kill nothing.
        StaleRecord
    }

    // Deterministic match: full-path equality (case-insensitive, normalised)
    // and creation-tick equality within tolerance.
    public static Decision Decide(string bundledExePath, string? processImagePath,
        long recordedCreationTicks, long actualCreationTicks, long toleranceTicks = 2_000_000L)
    {
        if (string.IsNullOrWhiteSpace(bundledExePath) || string.IsNullOrWhiteSpace(processImagePath))
            return Decision.NotOurs;
        try
        {
            var bundled = Path.GetFullPath(bundledExePath).Replace('/', '\\').TrimEnd('\\');
            var actual = Path.GetFullPath(processImagePath).Replace('/', '\\').TrimEnd('\\');
            if (!string.Equals(bundled, actual, StringComparison.OrdinalIgnoreCase))
                return Decision.NotOurs;
        }
        catch { return Decision.NotOurs; }

        var delta = Math.Abs(actualCreationTicks - recordedCreationTicks);
        return delta <= toleranceTicks
            ? Decision.VerifiedOrphan
            : Decision.NotOurs;
    }

    public static string RecordName(int pid, long creationTicks) =>
        $"engine-{creationTicks}-{pid}.pid";

    // Parses the legacy/current single-line record format "<pid>|<creationTicks>".
    public static bool TryParseRecord(string content, out int pid, out long creationTicks)
    {
        pid = 0; creationTicks = 0;
        if (string.IsNullOrWhiteSpace(content)) return false;
        var parts = content.Split('|');
        if (parts.Length != 2) return false;
        return int.TryParse(parts[0], out pid) && long.TryParse(parts[1], out creationTicks);
    }
}
