using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.78 (R3, the critical phase): apply a non-path option to active
// torrents. Requires engine >= 1.36 (version gate). Count is a real
// enumeration (Locked / in-flight magnets / paused excluded). After each
// engine-internal restart, PositionRestorer (0.77) restores queue position in
// the same Gate transaction — this is DP-78-04, the queue invariant.
public sealed class RestartResumeApplier
{
    public delegate bool ChangeOption(string gid, string option, string value);
    public delegate string? GetOption(string gid, string option);
    public delegate bool RestorePosition(string reaadmId, string gid);

    private readonly TorrentJournal _journal;

    public RestartResumeApplier(TorrentJournal journal) { _journal = journal; }

    public sealed record Target(string ReaadmId, string Gid, bool IsSeeding);

    // aria2 1.36.0 is the minimum engine that accepts non-path options on an
    // active download and restarts from the control file.
    public static bool VersionAllows(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var core = version.Split('-')[0];
        if (!Version.TryParse(core, out var v)) return false;
        return v.Major > 1 || (v.Major == 1 && v.Minor >= 36);
    }

    public sealed record CountResult(int Count, IReadOnlyList<string> SkippedReasons);

    // The count preview is an enumeration, never a heuristic.
    public CountResult Count(
        IReadOnlyList<Target> active,
        string option,
        bool isSeedOption,
        Func<string, string, bool> isLocked,
        HashSet<string> inflightMagnetIds,
        HashSet<string> pausedIds,
        bool versionOk)
    {
        var skipped = new List<string>();
        if (!versionOk) skipped.Add("version_gate<1.36");
        if (!versionOk) return new CountResult(0, skipped);

        var count = 0;
        foreach (var t in active)
        {
            if (isLocked(t.ReaadmId, option)) { skipped.Add($"locked:{t.ReaadmId}"); continue; }
            if (inflightMagnetIds.Contains(t.ReaadmId)) { skipped.Add($"inflight_magnet:{t.ReaadmId}"); continue; }
            if (pausedIds.Contains(t.ReaadmId)) { skipped.Add($"paused:{t.ReaadmId}"); continue; }
            if (!isSeedOption && t.IsSeeding) { skipped.Add($"seeder:{t.ReaadmId}"); continue; }
            count++;
        }
        return new CountResult(count, skipped);
    }

    public sealed record ApplyResult(int Applied, int Restored, int Failed, IReadOnlyList<SettingApplyReceipt> Receipts);

    // Apply to each eligible target with read-back; after each success restore
    // the queue position. A per-target failure rolls back only that target and
    // does not interrupt the others (multicall is not atomic).
    public ApplyResult Apply(
        IReadOnlyList<Target> targets, string option, string value,
        ChangeOption change, GetOption get, RestorePosition restore, DateTimeOffset now,
        Func<string, string?, bool>? rollback = null)
    {
        var receipts = new List<SettingApplyReceipt>();
        var applied = 0; var restored = 0; var failed = 0;
        foreach (var t in targets)
        {
            if (!change(t.Gid, option, value))
            {
                receipts.Add(new SettingApplyReceipt(option, value, null, "engine_error", $"changeOption failed for {t.Gid}", now));
                failed++;
                continue;
            }
            var readBack = get(t.Gid, option);
            if (!string.Equals(readBack, value, StringComparison.Ordinal)
                && !OptionValueNormalizer.IsNormalization(value, readBack, out _))
            {
                receipts.Add(new SettingApplyReceipt(option, value, readBack, "drift_detected", "read-back mismatch", now));
                if (rollback is not null) rollback(t.ReaadmId, null);
                failed++;
                continue;
            }
            applied++;
            var ok = restore(t.ReaadmId, t.Gid);
            if (ok) restored++;
            receipts.Add(SettingApplyReceipt.Applied(option, value, readBack, 0, now,
                !string.Equals(readBack, value, StringComparison.Ordinal)));
        }
        Journal("settings.restart_resume", new { torrent_count = targets.Count,
            applied, position_restored = restored, failed, option });
        return new ApplyResult(applied, restored, failed, receipts);
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
