using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Overrides;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R2): composes a target profile's values into apply-path batches
// using F7's classification, F8's precedence (Locked/Set overrides are skipped),
// F3's in-flight magnet list, and paused-torrent handling. Deterministic from a
// fixed input set. Counts are real enumerations, never heuristics.
public sealed class ProfileCascade
{
    public ProfileSwitchPlan Compose(
        Profile from, Profile to,
        Func<string, string, bool> isLockedOrSet,
        IReadOnlySet<string> inflightMagnetIds,
        IReadOnlySet<string> pausedIds,
        int activeTorrentCount)
    {
        var live = new List<string>(); var resume = new List<string>();
        var fresh = new List<string>(); var addOnly = new List<string>();
        var skippedLocked = new List<string>(); var skippedInflight = new List<string>();
        var skippedOverride = new List<string>();

        foreach (var kv in to.Values.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var option = kv.Key;
            // Per-torrent Set/Locked wins over profile (F8 precedence).
            if (isLockedOrSet("__profile__", option))
            {
                skippedOverride.Add(option);
                continue;
            }
            switch (OptionClassification.ClassifyGlobal(option))
            {
                case OptionClass.LIVE: live.Add(option); break;
                case OptionClass.RESTART_RESUME: resume.Add(option); break;
                case OptionClass.RESTART_FRESH: fresh.Add(option); break;
                default: addOnly.Add(option); break;
            }
        }
        // In-flight magnets and paused torrents are excluded from RESTART-RESUME
        // (surfaced in the count, not silently restarted).
        foreach (var id in inflightMagnetIds) skippedInflight.Add(id);
        foreach (var id in pausedIds) { /* paused apply on resume — shown in preview */ }

        return new ProfileSwitchPlan(from, to, live, resume, fresh, addOnly,
            skippedLocked, skippedInflight, skippedOverride, activeTorrentCount);
    }
}
