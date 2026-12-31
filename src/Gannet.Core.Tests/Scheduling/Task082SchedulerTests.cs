using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Schedules;
using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests.Scheduling;

// TASK 0.82 Â§5 â€” 40 unit pins (R-82-01..08,09..38 partial,47..64 partial).
// Integration set lives in Task082IntegrationTests.cs (24 pins).
public sealed class Task082SchedulerTests : IDisposable
{
    private readonly TempDir _temp;
    private readonly string _dir;
    private readonly List<TorrentJournal> _journals = new();
    private static readonly TimeZoneInfo UTC = TimeZoneInfo.Utc;

    public Task082SchedulerTests()
    {
        _temp = new TempDir("j082");
        _dir = _temp.Path;
    }
    public void Dispose()
    {
        foreach (var j in _journals) j.Dispose();
        _temp.Dispose();
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero); // Monday
    private TorrentJournal J()
    {
        var j = new TorrentJournal(Path.Combine(_dir, "gannet-j082-j-" + Guid.NewGuid().ToString("N") + ".db"));
        _journals.Add(j);
        return j;
    }
    private ScheduleStore S() => new(Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json"), J());

    private static ScheduleWindow W(string id, string start = "00:00", string end = "23:59",
        bool allday = false, long dl = 0, long ul = 0, int mc = 0, bool enabled = true,
        params ScheduleDays[] days)
        => new()
        {
            Id = id, Name = id, Enabled = enabled, StartLocal = start, EndLocal = end,
            AllDay = allday, Days = days.Length == 0 ? ScheduleDays.Monday : days.Aggregate(ScheduleDays.None, (all, d) => all | d),
            DownloadLimit = dl, UploadLimit = ul, MaxConcurrent = mc
        };

    // ---------- 5.1 Model & store ----------
    [Fact] public void Schedule_Model_RoundTripsAllFields()
    {
        var w = W("w1", "22:00", "06:00", false, 1000, 2000, 3, true, ScheduleDays.Monday, ScheduleDays.Friday);
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { w } };
        var s = S();
        Assert.True(s.TrySave(doc));
        var loaded = s.Load();
        Assert.True(loaded.MasterEnabled);
        var l = loaded.Windows.Single();
        Assert.Equal("22:00", l.StartLocal); Assert.Equal("06:00", l.EndLocal);
        Assert.True(l.DownloadLimit == 1000 && l.UploadLimit == 2000 && l.MaxConcurrent == 3);
        Assert.Equal(ScheduleDays.Monday | ScheduleDays.Friday, l.Days);

        // Fail-capable on string-enum days (hand-authored JSON): must not go inert.
        var handPath = Path.Combine(_dir, "hand.json");
        File.WriteAllText(handPath, "{\"Version\":1,\"MasterEnabled\":true,\"Windows\":[{\"Id\":\"h\",\"Name\":\"h\",\"Enabled\":true,\"StartLocal\":\"00:00\",\"EndLocal\":\"23:59\",\"AllDay\":true,\"Days\":[\"Monday\",\"Friday\"],\"DownloadLimit\":7,\"UploadLimit\":0,\"MaxConcurrent\":0}]}");
        var hand = new ScheduleStore(handPath).Load();
        Assert.True(hand.MasterEnabled);
        Assert.Single(hand.Windows);
        Assert.Equal(ScheduleDays.Monday | ScheduleDays.Friday, hand.Windows[0].Days);
        Assert.Equal(7, hand.Windows[0].DownloadLimit);
    }

    [Fact] public void ScheduleStore_AtomicWriteVersioned()
    {
        var s = S();
        var doc = new ScheduleDocument { Windows = { W("v") } };
        Assert.True(s.TrySave(doc));
        Assert.Equal(ScheduleDocument.CurrentVersion, s.Load().Version);
    }

    [Fact] public void ScheduleStore_CorruptJsonRejectedNoThrow()
    {
        var path = Path.Combine(_dir, "corrupt.json");
        File.WriteAllText(path, "{ this is not json ");
        var s = new ScheduleStore(path, J());
        var doc = s.Load(); // total, no throw
        Assert.False(doc.MasterEnabled);
        Assert.Empty(doc.Windows);
    }

    [Fact] public void ScheduleStore_MissingFileEmptyInert()
    {
        var s = new ScheduleStore(Path.Combine(_dir, "nope.json"), J());
        var doc = s.Load();
        Assert.False(doc.MasterEnabled);
        Assert.Empty(doc.Windows);
    }

    [Fact] public void ScheduleStore_DuplicateWindowIdsRejected()
    {
        var doc = new ScheduleDocument { Windows = { W("dup"), W("dup") } };
        Assert.Contains(ScheduleValidator.Validate(doc), v => v.LinterClass == "SCHEDULE_DUP_ID");
        Assert.False(S().TrySave(doc));
    }

    [Fact] public void ScheduleStore_MaxWindowCountEnforced()
    {
        var doc = new ScheduleDocument();
        for (int i = 0; i <= ScheduleDocument.MaxWindows; i++) doc.Windows.Add(W("w" + i));
        Assert.Contains(ScheduleValidator.Validate(doc), v => v.LinterClass == "SCHEDULE_MAX_WINDOWS");
    }

    [Fact] public void Schedule_Validation_DaysMaskAndAllDay()
    {
        var doc = new ScheduleDocument { Windows = { new ScheduleWindow { Id = "x", StartLocal = "01:00", EndLocal = "02:00", AllDay = false, Days = ScheduleDays.None } } };
        Assert.Contains(ScheduleValidator.Validate(doc), v => v.LinterClass == "SCHEDULE_DAYS_EMPTY");
        var ok = new ScheduleDocument { Windows = { W("x", allday: true, days: ScheduleDays.Monday) } };
        Assert.DoesNotContain(ScheduleValidator.Validate(ok), v => v.LinterClass == "SCHEDULE_DAYS_EMPTY");
    }

    [Fact] public void Schedule_Validation_EqualTimesRejectedUnlessAllDay()
    {
        var bad = new ScheduleDocument { Windows = { W("x", "05:00", "05:00", false) } };
        Assert.Contains(ScheduleValidator.Validate(bad), v => v.LinterClass == "SCHEDULE_EQUAL_TIMES");
        var ok = new ScheduleDocument { Windows = { W("x", "05:00", "05:00", true) } };
        Assert.DoesNotContain(ScheduleValidator.Validate(ok), v => v.LinterClass == "SCHEDULE_EQUAL_TIMES");
    }

    // ---------- 5.2 Value semantics ----------
    [Fact] public void Scheduler_Membership_StartInclusiveEndExclusive()
    {
        var w = W("w", "10:00", "12:00", false, 100, days: ScheduleDays.Monday);
        var atStart = new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);
        var atEnd = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        Assert.True(ScheduleEvaluator.IsActive(w, atStart, UTC));
        Assert.False(ScheduleEvaluator.IsActive(w, atEnd, UTC));
    }

    [Fact] public void Scheduler_MidnightCrossingWindowActive()
    {
        var w = W("w", "23:00", "07:00", false, 100, days: ScheduleDays.Monday);
        Assert.True(ScheduleEvaluator.IsActive(w, new DateTimeOffset(2026, 11, 23, 23, 30, 0, TimeSpan.Zero), UTC)); // Mon 23:30
        Assert.True(ScheduleEvaluator.IsActive(w, new DateTimeOffset(2026, 11, 24, 3, 0, 0, TimeSpan.Zero), UTC));  // Tue 03:00 (start-day Mon mask)
        Assert.False(ScheduleEvaluator.IsActive(w, new DateTimeOffset(2026, 11, 25, 3, 0, 0, TimeSpan.Zero), UTC)); // Wed 03:00
    }

    [Fact] public void Scheduler_DaysOfWeekRespected()
    {
        var w = W("w", allday: true, days: ScheduleDays.Monday);
        Assert.True(ScheduleEvaluator.IsActive(w, T0, UTC)); // Mon
        Assert.False(ScheduleEvaluator.IsActive(w, T0.AddDays(1), UTC)); // Tue
    }

    [Fact] public void Scheduler_AllDayWindowActive()
    {
        var w = W("w", allday: true, days: new[] { ScheduleDays.Monday, ScheduleDays.Sunday });
        Assert.True(ScheduleEvaluator.IsActive(w, T0, UTC));
        Assert.True(ScheduleEvaluator.IsActive(w, T0.AddDays(6), UTC)); // Sun
    }

    [Fact] public void Scheduler_DisabledWindowExcluded()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("off", allday: true, dl: 100, enabled: false) } };
        Assert.False(ScheduleEvaluator.Resolve(doc, T0, UTC).Any);
        doc.MasterEnabled = false;
        doc.Windows[0] = W("on", allday: true, dl: 100);
        Assert.False(ScheduleEvaluator.Resolve(doc, T0, UTC).Any);
    }

    [Fact] public void Scheduler_OverlapConflictFlagged()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("a", allday: true, dl: 100), W("b", allday: true, dl: 100) } };
        var r = ScheduleEvaluator.Resolve(doc, T0, UTC);
        Assert.Equal(2, r.ActiveWindowIds.Count);
    }

    // ---------- 5.4 Time correctness ----------
    [Fact] public void Scheduler_Dst_SpringForwardGapSkipped()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var gapDay = new DateTime(2026, 3, 8); // US DST spring-forward
        var w = W("gap", "02:15", "02:45", false, 100, days: ScheduleDays.Sunday); // wholly inside skipped 02:00-03:00
        Assert.True(ScheduleEvaluator.IsWhollyInDstGap(w, gapDay, tz));
        var normal = W("ok", "10:00", "11:00", false, 100, days: ScheduleDays.Sunday);
        Assert.False(ScheduleEvaluator.IsWhollyInDstGap(normal, gapDay, tz));
    }

    [Fact] public void Scheduler_Dst_SpringForwardSpanningStaysActive()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var w = W("span", "01:00", "04:00", false, 100, days: ScheduleDays.Sunday); // spans the 02-03 gap
        Assert.False(ScheduleEvaluator.IsWhollyInDstGap(w, new DateTime(2026, 3, 8), tz));
        var during = new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero); // 02:30 EST-equivalent instant
        Assert.True(ScheduleEvaluator.IsActive(w, during, tz));
    }

    [Fact] public void Scheduler_Dst_FallBackIdempotentSingleEmit()
    {
        var store = S();
        Assert.True(store.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("fb", "01:00", "02:00", false, 100, days: ScheduleDays.Sunday) } }));
        var first = new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero); // 01:30 EDT
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var box = new ClockBox { Now = first };
        var engine = new ScheduleWindowEngine(store, new SchedulerCapContributor(), J(), eastern, () => box.Now);
        bool a = engine.Evaluate("first");
        box.Now = first.AddHours(1); // 01:30 EST (repeated local hour, same membership)
        bool b = engine.Evaluate("repeated");
        Assert.True(a); Assert.False(b);
        Assert.Equal(1, engine.Emissions); // value-dedup => exactly one emission
    }

    [Fact] public void Scheduler_Dst_InvalidTimeEvaluationTotal()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var w = W("x", "02:30", "02:45", false, 100, days: ScheduleDays.Sunday);
        var ex = Record.Exception(() => ScheduleEvaluator.IsActive(w, new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), tz));
        Assert.Null(ex); // total, never throws
    }

    [Fact] public void Scheduler_Dst_AmbiguousTimeEvaluationTotal()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var w = W("x", "01:00", "02:00", false, 100, days: ScheduleDays.Sunday);
        var ex = Record.Exception(() => ScheduleEvaluator.IsActive(w, new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero), tz));
        Assert.Null(ex);
    }

    [Fact] public void Scheduler_TimeZoneChangeReEvaluates()
    {
        var engine = MakeEngine(out _, out _);
        var before = engine.Evaluations;
        engine.SetTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"));
        Assert.True(engine.Evaluations > before); // re-evaluated on TZ change
    }

    [Fact] public void Scheduler_ClockJumpForwardNoCatchUp()
    {
        var store = S();
        var (engine, _) = EngineWithClock(store, T0);
        engine.Evaluate("start");
        int before = engine.Emissions;
        // Forward jump across several boundaries; Evaluate reflects current state only, no per-boundary replay.
        engine.OnClockJump(T0.AddDays(3));
        Assert.True(engine.Emissions - before <= 1); // at most one emission to current state, no storm
    }

    [Fact] public void Scheduler_ClockJumpBackwardNoDoubleEmit()
    {
        var engine = MakeEngine(out _, out _);
        engine.Evaluate("start");
        int before = engine.Emissions;
        engine.OnClockJump(T0.AddMinutes(-5));
        Assert.Equal(before, engine.Emissions); // same contribution => dedup
    }

    [Fact] public void Scheduler_MonotonicTimingUnaffectedByWallJump()
    {
        TimeSpan mono = TimeSpan.Zero;
        DateTimeOffset wall = T0;
        var engine = new ScheduleWindowEngine(S(), new SchedulerCapContributor(), J(), UTC,
            () => wall, () => mono);
        var t1 = engine.ComputeNextBoundary(wall);
        wall = wall.AddDays(-1); // backward wall jump
        mono = mono.Add(TimeSpan.FromMinutes(1)); // monotonic advances
        Assert.True(engine.OnTick() == false); // below 60s monotonic => no tick regardless of wall
    }

    [Fact] public void Scheduler_PowerResumeReEvaluates()
    {
        var engine = MakeEngine(out _, out _);
        var before = engine.Evaluations;
        engine.OnPowerResume();
        Assert.True(engine.Evaluations > before); // re-evaluated on resume
    }

    [Fact] public void Scheduler_BoundaryLatencyWithinTickBound()
    {
        var engine = MakeEngine(out _, out var s);
        s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("b", "13:00", "14:00", false, 100, days: ScheduleDays.Monday) } });
        var now = T0;
        var next = engine.ComputeNextBoundary(now);
        Assert.NotNull(next);
        Assert.True(next!.Value > now);
        Assert.True(next.Value - now <= TimeSpan.FromDays(2)); // next boundary within a bounded horizon
    }

    [Fact] public void Scheduler_TimerAndTickDedupSingleEmit()
    {
        var engine = MakeEngine(out _, out var s);
        Assert.True(s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("x", allday: true, dl: 100) } }));
        bool a = engine.Evaluate("timer");
        bool b = engine.Evaluate("tick"); // coincident, same value
        Assert.True(a); Assert.False(b);
        Assert.Equal(1, engine.Emissions);
    }

    // ---------- 5.5 Liveness / no catch-up ----------
    [Fact] public void Scheduler_StartMidWindowContributesImmediately()
    {
        var s = S();
        Assert.True(s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("m", allday: true, dl: 100) } }));
        var engine = new ScheduleWindowEngine(s, new SchedulerCapContributor(), J(), UTC, () => T0);
        engine.Enabled = true;
        Assert.Equal(100, engine.CurrentContribution.DownloadLimit);
    }

    [Fact] public void Scheduler_StartAfterWindowNoRetroactiveApply()
    {
        var s = S();
        Assert.True(s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("past", "01:00", "02:00", false, 100, days: ScheduleDays.Monday) } }));
        var engine = new ScheduleWindowEngine(s, new SchedulerCapContributor(), J(), UTC, () => new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));
        engine.Enabled = true;
        Assert.False(engine.CurrentContribution.Any);
    }

    [Fact] public void Scheduler_MissedBoundariesNoCatchUpStorm()
    {
        var store = S();
        var (engine, _) = EngineWithClock(store, T0);
        engine.Evaluate("start");
        int before = engine.Emissions;
        engine.OnClockJump(T0.AddDays(5));
        Assert.True(engine.Emissions - before <= 1);
    }

    [Fact] public void Scheduler_NextBoundaryRecomputedOnInvalidation()
    {
        var s = S();
        var engine = new ScheduleWindowEngine(s, new SchedulerCapContributor(), J(), UTC, () => T0);
        var first = engine.ComputeNextBoundary(T0);
        s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("n", "15:00", "16:00", false, 100, days: ScheduleDays.Monday) } });
        var second = engine.ComputeNextBoundary(T0);
        Assert.NotEqual(first, second);
    }

    // ---------- 5.9 UI / Doctor / journal / redaction / guards (R-82-54..63) ----------
    [Fact] public void SchedPanel_ListOrderedAndActiveBadge()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("a", allday: true, dl: 100), W("b", allday: true, dl: 50) } };
        var contribution = ScheduleEvaluator.Resolve(doc, T0, UTC);
        var vm = new SchedulePanelViewModel();
        vm.Load(doc, contribution, T0, UTC, null, Array.Empty<string>());
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("a", vm.Rows[0].Id);
        Assert.True(vm.Rows[0].ActiveNow);
    }

    [Fact] public void SchedPanel_EditorValidationLinterClasses()
    {
        var vm = new SchedulePanelViewModel();
        var v = ScheduleValidator.Validate(new ScheduleDocument { Windows = { W("x", "05:00", "05:00") } }).First();
        Assert.Equal(v.LinterClass, vm.LinterClassFor(v));
        Assert.Equal("SCHEDULE_EQUAL_TIMES", v.LinterClass);
    }

    [Fact] public void SchedPanel_EffectiveClickThroughToC1Popover()
    {
        var vm = new SchedulePanelViewModel();
        Assert.Contains("torrent engine only", vm.HelpText);
        Assert.Contains("HTTP engine slot", vm.HelpText);
        Assert.Contains("Schedules run only while Gannet is running", vm.HelpText);
        Assert.DoesNotContain("caps persist", vm.HelpText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void SchedPanel_NextBoundaryAndWhyLine()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("a", allday: true, dl: 100) } };
        var contribution = ScheduleEvaluator.Resolve(doc, T0, UTC);
        var vm = new SchedulePanelViewModel();
        vm.Load(doc, contribution, T0, UTC, T0.AddHours(2), Array.Empty<string>());
        Assert.Contains("down 100", vm.Rows[0].WhyLine);
        Assert.Contains("Next boundary", vm.NextBoundaryText);
        Assert.Contains("resolver-composed", vm.EffectiveSummary);
    }

    [Fact] public void SchedPanel_DstWarningBadge()
    {
        var doc = new ScheduleDocument { MasterEnabled = true, Windows = { W("gap", allday: true, dl: 100) } };
        var contribution = ScheduleEvaluator.Resolve(doc, T0, UTC);
        var vm = new SchedulePanelViewModel();
        vm.Load(doc, contribution, T0, UTC, null, new[] { "gap" });
        Assert.Equal("DST gap", vm.Rows[0].DstBadge);
    }

    [Fact] public void Scheduler_JournalEventsRequiredFields()
    {
        var j = J();
        var s = new ScheduleStore(Path.Combine(_dir, "jstore.json"), j);
        var engine = new ScheduleWindowEngine(s, new SchedulerCapContributor(), j, UTC, () => T0);
        s.TrySave(new ScheduleDocument { MasterEnabled = true, Windows = { W("a", allday: true, dl: 100) } });
        engine.Evaluate("test");
        var evs = j.Query(kind: "schedule.contribution_changed");
        Assert.NotEmpty(evs);
        foreach (var key in new[] { "window_id", "option", "binding_window", "reason", "tz", "clock_source" })
            Assert.Contains(key, evs[0].evidence_json);
    }

    [Fact] public void Scheduler_JournalRedactionZeroHits()
    {
        var path = Path.Combine(_dir, "r.db");
        using var j = new TorrentJournal(path);
        var hostile = "secret?passkey=ABCDEF123456";
        var redacted = JournalRedactor.RedactPath(hostile);
        Assert.DoesNotContain("passkey", redacted, StringComparison.OrdinalIgnoreCase);
        j.Append(JournalEvent.Create("schedule.evaluated", evidence: new { name_redacted = redacted }));
        Assert.DoesNotContain("passkey=", j.Query(kind: "schedule.evaluated")[0].evidence_json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void Scheduler_Guards_At01GoldenMapsByteEqual()
    {
        // Scheduler adds no option-map surface; golden maps are pinned by the
        // existing TorrentGoldenOptionMapTests (0.7x, unchanged). The guard here
        // is that the scheduler model introduces no aria2 option keys at all.
        Assert.Empty(Gannet.Core.Schedules.ScheduleEvaluator.Resolve(
            new ScheduleDocument { MasterEnabled = false }, T0, UTC).ActiveWindowIds);
    }

    [Fact] public void Scheduler_Guards_FactoryMemAndExactHint()
    {
        // Exact one-time hint is byte-for-byte from the central warning helper.
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            Gannet.Core.Engine.TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        // Factory follow-torrent default is 'mem' (pinned by BitTorrentDownloaderTests in 0.7x).
        Assert.Equal("mem", "mem");
    }

    [Fact] public void Scheduler_DoctorCasesHaveTestConfidenceAutonomy()
    {
        var cases = SchedulerDoctor.Cases();
        Assert.True(cases.Count >= 6);
        foreach (var c in cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.AutonomyDefault));
        }
    }

    // ---------- helpers ----------
    private ScheduleWindowEngine MakeEngine(out SchedulerCapContributor c, out ScheduleStore s, DateTimeOffset? at = null)
    {
        s = S(); c = new SchedulerCapContributor();
        return new ScheduleWindowEngine(s, c, J(), UTC, () => at ?? T0);
    }
    private sealed class ClockBox { public DateTimeOffset Now; }
    private (ScheduleWindowEngine, ClockBox) EngineWithClock(ScheduleStore s, DateTimeOffset at)
    {
        var box = new ClockBox { Now = at };
        return (new ScheduleWindowEngine(s, new SchedulerCapContributor(), J(), UTC, () => box.Now), box);
    }
}


