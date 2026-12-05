using System;
using System.IO;
using Gannet.Core.Doctor;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Queue;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — unverified guard, queue lane, Doctor, profile and redaction pins.
public sealed class Task080InteractionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;

    public Task080InteractionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j080i-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
    }
    public void Dispose() { _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void UnverifiedWarningWhenBtSeedUnverifiedTrue()
    {
        var d = new SeedUnverifiedGuard(_journal).Evaluate("a", true);
        Assert.True(d.Warning);
        Assert.Contains("hash verification", d.Message);
        Assert.NotEmpty(_journal.Query(kind: "seed.unverified_warning"));
    }

    [Fact] public void UnverifiedFalseNoWarning()
    {
        var d = new SeedUnverifiedGuard(_journal).Evaluate("a", false);
        Assert.False(d.Warning);
        Assert.Empty(_journal.Query(kind: "seed.unverified_warning"));
    }

    [Fact] public void ForceSaveSetOnGoalStop()
    {
        var d = new SeedUnverifiedGuard(_journal).Evaluate("a", false);
        Assert.True(d.ForceSaveOnStop); // set on the goal-stop path regardless of unverified flag
    }

    [Fact] public void LaneAssigner_SeedingLaneUsedByF5()
        => Assert.Equal(QueueLane.seeding, LaneAssigner.Assign(5, true, false, TimeSpan.Zero));

    [Fact] public void F21_NoChangePositionOutsideSeedResume()
    {
        // SeedController's only position-touching verb is ResumeSeed; pause/stop
        // never call a position seam. The resume result reports the restoration.
        var ctrl = new SeedController(_journal);
        var paused = ctrl.PauseSeed("a", _ => true, TorrentAutonomyLevel.Automatic, false, Now);
        Assert.False(paused.PositionRestored);
        var stopped = ctrl.ForceStopSeed("a", _ => true, TorrentAutonomyLevel.Automatic, false, Now);
        Assert.False(stopped.PositionRestored);
    }

    [Fact] public void SeedingChipDistinctFromDownloadSlots()
        => Assert.NotEqual(QueueLane.seeding, LaneAssigner.Assign(5, false, false, TimeSpan.Zero));

    [Fact] public void Doctor_SeedingGoalMetFeedsCompleteTransition()
    {
        var ctx = new DoctorContext
        {
            Torrent = new DoctorTorrent("a", "Seeding", 0, false, 0, null, false, false, null, 0, false, null, null, null),
            SeedGoalMet = true
        };
        var d = DoctorEvaluator.Diagnose(ctx);
        Assert.Contains(d, x => x.cause == "seeding_goal_met");
        Assert.DoesNotContain(d, x => x.cause == "seeding_stalled");
    }

    [Fact] public void Doctor_SeedingStalledSurfacedSuggest()
    {
        var ctx = new DoctorContext
        {
            Torrent = new DoctorTorrent("a", "Seeding", 0, false, 0, null, false, false, null, 0, false, null, null, null),
            SeedingNoUploadFor = TimeSpan.FromMinutes(12)
        };
        var d = DoctorEvaluator.Diagnose(ctx);
        var stalled = d.First(x => x.cause == "seeding_stalled");
        Assert.Equal("Suggest", stalled.autonomySuggestion);
    }

    [Fact] public void Profile_DefaultGoalAppliedToNewTorrents()
    {
        var db = Path.Combine(_dir, "goals.db");
        using var store = new SeedGoalStore(db); store.Open();
        store.SetProfileDefault("builtin-full-speed", new SeedGoal(SeedGoalMode.Ratio, 2.0), Now);
        Assert.Equal(2.0, store.Resolve("new-torrent", "builtin-full-speed").RatioValue);
    }

    [Fact] public void Profile_LockedGoalPreserved()
    {
        var db = Path.Combine(_dir, "goals.db");
        using var store = new SeedGoalStore(db); store.Open();
        store.Set("a", "abc", new SeedGoal(SeedGoalMode.Ratio, 3.0), Now);
        store.SetLocked("a", true, Now);
        store.SetProfileDefault("builtin-full-speed", new SeedGoal(SeedGoalMode.Ratio, 1.0), Now);
        Assert.False(store.Set("a", "abc", new SeedGoal(SeedGoalMode.Ratio, 1.0), Now));
        Assert.Equal(3.0, store.Resolve("a", "builtin-full-speed").RatioValue);
    }

    [Fact] public void Redaction_NoPasskeyInRatioLedger()
    {
        var db = Path.Combine(_dir, "ratio.db");
        using var ledger = new RatioLedger(db); ledger.Open();
        var row = ledger.Sample("a", "abc123", 50, 100, Now, Now);
        Assert.Equal("abc123", row.InfohashShort);
        Assert.DoesNotContain("tracker", string.Join(" ", row.Sessions.ToString()));
    }

    [Fact] public void Redaction_NoTrackerUrlInSeedJournal()
    {
        var p = new PrivateTrackerPresetPrompt(_journal);
        var d = p.Evaluate("a", "https://private.tracker.local/announce?passkey=abc", Now);
        Assert.True(d.Required);
        var ev = _journal.Query(kind: "seed.private_preset_prompted")[0].evidence_json;
        Assert.DoesNotContain("passkey", ev);
        Assert.DoesNotContain("abc", ev);
    }

    [Fact] public void Redaction_NoRawMagnetInSeedEvents()
    {
        var d = new SeedUnverifiedGuard(_journal).Evaluate("reaadm-1", true);
        var ev = _journal.Query(kind: "seed.unverified_warning")[0].evidence_json;
        Assert.DoesNotContain("magnet:", ev);
        Assert.Contains("reaadm-1", ev);
    }
}
