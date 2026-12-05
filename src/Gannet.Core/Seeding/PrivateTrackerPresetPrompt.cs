using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): private-tracker preset prompt. A known tracker host gets a
// recommendation only — never auto-applied without confirmation.
public sealed record PresetPrompt(bool Required, string Message, SeedGoal? Recommended);

public sealed class PrivateTrackerPresetPrompt
{
    public static readonly IReadOnlyList<string> DefaultPrivateHosts =
        new[] { "private.tracker.local", "localhost", "127.0.0.1" };

    private readonly IReadOnlyList<string> _hosts;
    private readonly TorrentJournal _journal;

    public PrivateTrackerPresetPrompt(TorrentJournal journal, IReadOnlyList<string>? hosts = null)
    { _journal = journal; _hosts = hosts ?? DefaultPrivateHosts; }

    public PresetPrompt Evaluate(string reaadmId, string trackerUrl, DateTimeOffset now,
        double recommendedRatio = 2.0, int recommendedMinutes = 1440)
    {
        string host;
        try { host = new Uri(trackerUrl).Host; } catch { return new PresetPrompt(false, "", null); }
        if (!_hosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)))
            return new PresetPrompt(false, "", null);

        var goal = new SeedGoal(SeedGoalMode.RatioOrTime, recommendedRatio, recommendedMinutes,
            SeedGoalSource.PrivateTrackerPreset, now);
        _journal.Append(JournalEvent.Create("seed.private_preset_prompted",
            evidence: new { reaadm_id = reaadmId, tracker_host = host, recommended_ratio = recommendedRatio }));
        return new PresetPrompt(true,
            $"Private tracker detected ({host}). Recommended: seed to ratio {recommendedRatio} or {recommendedMinutes} minutes. Set goal?",
            goal);
    }
}
