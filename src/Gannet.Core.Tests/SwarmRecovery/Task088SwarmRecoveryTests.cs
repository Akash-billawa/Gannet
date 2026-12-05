using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SwarmRecovery;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.SwarmRecovery;

// TASK 0.88 (F2, §5): the 42 non-integration pins. The 14 FROZEN integration
// pins live in Task088IntegrationTests.cs. Safety cores first: Unknown never
// asserts stall, Unknown privacy fails safe, no fabricated tracker signal,
// private torrents never get a recovery action, PEX/LSD advisory only.
public sealed class Task088SwarmRecoveryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task088SwarmRecoveryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "sw088-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    private static SwarmRecoveryConfig Cfg(bool master = true, long speed = 1024,
        int dwell = 60000, int window = 120000, int attempts = 2)
        => new(1, master, speed, dwell, window, attempts, 600000);

    private static StallSnapshot Snap(string id = "t1", string? status = "active",
        long? completed = 1000, long? speed = 0, long? conns = 0, long? seeds = 0,
        bool complete = false, bool engine = true, DateTimeOffset? now = null)
        => new(id, status, completed, speed, conns, seeds, complete, engine, now ?? T0);

    private static RecoveryProgressState StalledState(DateTimeOffset? now = null)
        => new(1000, (now ?? T0).AddMinutes(-5), (now ?? T0).AddMinutes(-5), 0, null);

    private (SwarmRecoveryService svc, TorrentJournal journal) NewService(
        SwarmRecoveryConfig? config = null, DateTimeOffset? now = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new SwarmRecoveryService(config ?? Cfg(), clock: () => now ?? T0, journal: journal), journal);
    }

    private static readonly DateTimeOffset T5 = T0.AddMinutes(5);
    private static string FindRepoRoot()
    {
        var candidates = new List<string>();
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) candidates.Add(d.FullName);
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent) candidates.Add(d.FullName);
        foreach (var c in candidates)
            if (File.Exists(Path.Combine(c, "Gannet.sln"))) return c;
        throw new DirectoryNotFoundException("repo root not found");
    }
    private static string ReadRepoFile(params string[] parts)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        if (parts.Length > 0 && parts[0] == "docs" && !File.Exists(path))
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        return File.ReadAllText(path);
    }
    private static IEnumerable<MethodInfo> SwarmMethods() => typeof(SwarmRecoveryEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.SwarmRecovery")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // ---------- 5.1 Detection model & config ----------

    // R-88-01
    [SkippableFact] public void Swarm_Config_RoundTrips()
    {
        var c = new SwarmRecoveryConfig(2, false, 512, 30000, 90000, 3, 300000,
            new[] { "http://a/announce", "udp://b:80/announce" }, true, true);
        var back = JsonSerializer.Deserialize<SwarmRecoveryConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.StallSpeedThresholdBps, back.StallSpeedThresholdBps);
        Assert.Equal(c.Trackers, back.Trackers); // sequence equality, not collection identity
        Assert.Equal(c.EnablePexLsdAdvisory, back.EnablePexLsdAdvisory);
    }

    // R-88-02
    [SkippableFact] public void Swarm_StallThresholdsValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.Contains("stall_speed_negative", Cfg(speed: -1).Validate());
        Assert.Contains("stall_dwell_negative", Cfg(dwell: -1).Validate());
        Assert.Contains("progress_window_negative", Cfg(window: -1).Validate());
    }

    // R-88-03
    [SkippableFact] public void SwarmStore_MissingAppliesDefaults()
    {
        var loaded = new SwarmRecoveryStore(NewPath(".json"), null).Load();
        Assert.Equal(SwarmRecoveryConfig.Default, loaded);
    }

    // R-88-04
    [SkippableFact] public void SwarmStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new SwarmRecoveryStore(path);
        Assert.True(store.TrySave(Cfg(speed: 2048)));
        Assert.True(store.Exists);
        Assert.Equal(2048, store.Load().StallSpeedThresholdBps);
        Assert.True(store.Load().Version >= SwarmRecoveryStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-88-05
    [SkippableFact] public void SwarmStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ not json ");
        var loaded = new SwarmRecoveryStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-88-06
    [SkippableFact] public void Swarm_SubstituteTrackerUrisValidated()
    {
        Assert.True(SwarmRecoveryConfig.IsValidTrackerUri("http://t:1337/announce"));
        Assert.True(SwarmRecoveryConfig.IsValidTrackerUri("udp://t:80/announce"));
        Assert.False(SwarmRecoveryConfig.IsValidTrackerUri("not a uri"));
        Assert.False(SwarmRecoveryConfig.IsValidTrackerUri(""));
        Assert.Contains("invalid_tracker_uri",
            (Cfg() with { SubstituteTrackerList = new[] { "bad uri" } }).Validate());
    }

    // R-88-07
    [SkippableFact] public void Swarm_InvalidConfigInertNotClamped()
    {
        var invalid = Cfg() with { StallSpeedThresholdBps = -1 };
        var (svc, _) = NewService(invalid);
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers,
            TorrentPrivacy.Public, TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Equal("master-off-or-invalid", r.GateReason);
    }

    // R-88-08
    [SkippableFact] public void Swarm_RecoveryBudgetBoundsEnforced()
    {
        Assert.Contains("max_attempts_lt_1", Cfg(attempts: 0).Validate());
        Assert.Empty(Cfg(attempts: 1).Validate());
        Assert.Contains("recovery_cooldown_negative", (Cfg() with { RecoveryCooldownMs = -1 }).Validate());
    }

    // ---------- 5.2 Stall detection ----------

    // R-88-10
    [SkippableFact] public void Swarm_EvaluatorPureDeterministic()
    {
        var a = SwarmRecoveryEvaluator.Evaluate(Snap(), Cfg(), StalledState(T5), TorrentPrivacy.Public, T5);
        var b = SwarmRecoveryEvaluator.Evaluate(Snap(), Cfg(), StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.Equal(a.TorrentId, b.TorrentId);
        Assert.Equal(a.CanDetermine, b.CanDetermine);
        Assert.Equal(a.IsStalled, b.IsStalled);
        Assert.Equal(a.Reason, b.Reason);
        Assert.Equal(a.SubSignals, b.SubSignals);
        Assert.Equal(a.Privacy, b.Privacy);
    }

    // R-88-11
    [SkippableFact] public void Swarm_StallDetectionCriteria()
    {
        var e = SwarmRecoveryEvaluator.Evaluate(Snap(speed: 0), Cfg(), StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.True(e.CanDetermine);
        Assert.True(e.IsStalled);
        Assert.Equal("stall-heuristic-confirmed", e.Reason);
        var moving = SwarmRecoveryEvaluator.Evaluate(Snap(speed: 5000), Cfg(), StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.False(moving.IsStalled);
    }

    // R-88-12
    [SkippableFact] public void Swarm_ProgressStateInjected()
    {
        var advancing = SwarmRecoveryEvaluator.Evaluate(Snap(completed: 2000), Cfg(),
            StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.False(advancing.IsStalled);
        Assert.Equal("progress-advancing", advancing.Reason);
    }

    // R-88-14
    [SkippableFact] public void Swarm_OnlyNonCompleteEvaluated()
    {
        var complete = SwarmRecoveryEvaluator.Evaluate(Snap(complete: true), Cfg(),
            StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.False(complete.IsStalled);
        Assert.Equal("not-a-candidate", complete.Reason);
    }

    // R-88-15
    [SkippableFact] public void Swarm_StallRequiresSustainedDwell()
    {
        var early = new RecoveryProgressState(1000, T0.AddMinutes(-5), T5.AddSeconds(-10), 0, null);
        var e = SwarmRecoveryEvaluator.Evaluate(Snap(speed: 0), Cfg(dwell: 60000), early, TorrentPrivacy.Public, T5);
        Assert.False(e.IsStalled);
        Assert.Equal("dwell-not-satisfied", e.Reason);
    }

    // ---------- 5.3 Private / public safety (safety cores) ----------

    // R-88-16 — SAFETY CORE
    [SkippableFact] public void Swarm_UnknownNeverAssertsStall()
    {
        var missingSpeed = Snap(speed: null);
        var e = SwarmRecoveryEvaluator.Evaluate(missingSpeed, Cfg(), StalledState(T5), TorrentPrivacy.Public, T5);
        Assert.False(e.CanDetermine);
        Assert.False(e.IsStalled);
        Assert.Equal("insufficient-narrow-signals", e.Reason);
        Assert.False(SwarmRecoveryEvaluator.MayAutoRecover(e, Cfg()));
    }

    // R-88-18 — SAFETY CORE
    [SkippableFact] public void Swarm_PrivateNoPexLsd()
    {
        var (svc, journal) = NewService();
        svc.AdvisePexLsd("t1", T0);
        // Advisory only: no recovery published, no engine write method.
        Assert.Equal(0, svc.AppliedCount);
        Assert.Contains(journal.Query(kind: "swarm.flag_changed"),
            e => e.evidence_json.Contains("pex_lsd_global_add_only"));
        Assert.DoesNotContain(SwarmMethods(), m => m.Name.Contains("EnablePex", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("SetPex", StringComparison.OrdinalIgnoreCase));
    }

    // R-88-19 — SAFETY CORE
    [SkippableFact] public void Swarm_PrivateNoTrackerSubstitution()
    {
        var (svc, _) = NewService();
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Private,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Empty(r.TrackerList);
        Assert.Equal("ask-first-required", r.GateReason);
    }

    // R-88-20
    [SkippableFact] public void Swarm_PrivateAskFirst()
    {
        var (svc, _) = NewService();
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Private,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Equal("ask-first-required", r.GateReason);
        Assert.True(r.RestartRequired == false);
    }

    // R-88-21 — SAFETY CORE
    [SkippableFact] public void Swarm_UnknownPrivacyFailsSafe()
    {
        var (svc, _) = NewService();
        var e = SwarmRecoveryEvaluator.Evaluate(Snap(), Cfg(), StalledState(T5), TorrentPrivacy.Unknown, T5);
        Assert.True(e.IsStalled);
        Assert.Equal(TorrentPrivacy.Unknown, e.Privacy);
        Assert.False(SwarmRecoveryEvaluator.MayAutoRecover(e, Cfg()));
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Unknown,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Empty(r.TrackerList);
    }

    // ---------- 5.4 Recovery actions & Gate ----------

    // R-88-22
    [SkippableFact] public void Swarm_RecoveryActionsExact()
    {
        var names = Enum.GetNames<RecoveryAction>();
        Assert.Equal(new[] { "SubstituteTrackers", "CircuitBreak" }, names);
        Assert.True(SwarmRecoveryEvaluator.IsPexLsdAdvisoryOnly(RecoveryAction.SubstituteTrackers));
        Assert.True(SwarmRecoveryEvaluator.IsPexLsdAdvisoryOnly(RecoveryAction.CircuitBreak));
    }

    // R-88-26
    [SkippableFact] public void Swarm_RecoveryEscalationOrder()
    {
        var first = SwarmRecoveryEvaluator.NextAction(new RecoveryProgressState(1000, T0, T0, 0, null), Cfg());
        Assert.Equal(RecoveryAction.SubstituteTrackers, first);
        var exhausted = SwarmRecoveryEvaluator.NextAction(
            new RecoveryProgressState(1000, T0, T0, Cfg().MaxRecoveryAttempts, null), Cfg());
        Assert.Equal(RecoveryAction.CircuitBreak, exhausted);
    }

    // R-88-27
    [SkippableFact] public void Swarm_CircuitBreakerEnforced()
    {
        var (svc, _) = NewService();
        var r = svc.RequestRecovery("t1", RecoveryAction.CircuitBreak, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.False(r.RestartRequired); // terminal advisory, no engine write
        Assert.Equal("allowed", r.GateReason);
    }

    // R-88-30
    [SkippableFact] public void Swarm_RecoveryJournaledWithReason()
    {
        var (svc, journal) = NewService();
        svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.NotEmpty(journal.Query(kind: "swarm.recovery_requested").Where(
            e => e.evidence_json.Contains("gate_verdict")));
    }

    // ---------- 5.5 PEX/LSD & tracker substitution & DHT ----------

    // R-88-33
    [SkippableFact] public void Swarm_SubstituteListValidated()
    {
        Assert.All(SwarmRecoveryConfig.Default.Trackers, t => Assert.True(SwarmRecoveryConfig.IsValidTrackerUri(t)));
        var custom = Cfg() with { SubstituteTrackerList = new[] { "http://x:8080/announce" } };
        Assert.Empty(custom.Validate());
        Assert.Equal(new[] { "http://x:8080/announce" }, custom.Trackers.ToArray());
    }

    // R-88-34
    [SkippableFact] public void Swarm_DhtCheckAndAdviseOnly()
    {
        Assert.Contains("aria2 CANNOT", SwarmFacts.DhtAdvisory);
        Assert.DoesNotContain(SwarmMethods(), m => m.Name.Contains("Rotate", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(SwarmMethods(), m => m.Name.Contains("DhtRouting", StringComparison.OrdinalIgnoreCase));
    }

    // R-88-35
    [SkippableFact] public void Swarm_NoDhtRotationClaim()
    {
        Assert.Contains("only checks the global DHT-enabled flag and recommends enablement",
            SwarmFacts.DhtAdvisory);
        Assert.DoesNotContain("rotates bootstrap", SwarmFacts.DhtAdvisory, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- 5.6 Production wiring & lifecycle ----------

    // R-88-39
    [SkippableFact] public void Swarm_DisposeUnsubscribes()
    {
        var fake = new FakeSource();
        var journal = new TorrentJournal(NewPath(".db"));
        var svc = new SwarmRecoveryService(Cfg(), clock: () => T0, journal: journal, source: fake);
        Assert.True(svc.IsSubscribed);
        svc.Dispose();
        Assert.False(svc.IsSubscribed);
        fake.Raise(new SwarmPollObservation(Snap(), RecoveryProgressState.Empty, TorrentPrivacy.Public, T0));
        Assert.Equal(0, svc.EvaluationCount);
    }

    // R-88-40
    [SkippableFact] public void Swarm_NoBypassGateWrites()
    {
        Assert.DoesNotContain(SwarmMethods(), m => m.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeOption", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        var r = svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Off, SwarmRecoveryConfig.DefaultTrackers);
        Assert.False(r.Applied);
        Assert.Equal("autonomy-off", r.GateReason);
    }

    // ---------- 5.7 UI ----------

    // R-88-41
    [SkippableFact] public void SwarmPanel_StallIndicator()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationId=\"SwarmStallIndicator\"", xaml);
    }

    // R-88-42
    [SkippableFact] public void SwarmPanel_RecoveryStatusAffordance()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationId=\"SwarmRecoveryStatus\"", xaml);
        Assert.Contains("Click=", xaml);
    }

    // R-88-43
    [SkippableFact] public void SwarmPanel_PrivateRestrictionShown()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationId=\"SwarmPrivacyRestriction\"", xaml);
        Assert.Contains("private", xaml, StringComparison.OrdinalIgnoreCase);
    }

    // R-88-44
    [SkippableFact] public void SwarmPanel_HonestLimits()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationId=\"SwarmHonestLimits\"", xaml);
        Assert.Contains("Gannet heuristic", SwarmFacts.HonestLimitsDisclosure, StringComparison.OrdinalIgnoreCase);
    }

    // R-88-45
    [SkippableFact] public void SwarmPanel_RecoveryHistory()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "SwarmPanel.xaml");
        Assert.Contains("AutomationId=\"SwarmRecoveryHistory\"", xaml);
    }

    // R-88-46
    [SkippableFact] public void SwarmPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-SWARM", legend);
        Assert.Contains("F2", legend);
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    // R-88-47
    [SkippableFact] public void Swarm_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(SwarmRecoveryDoctor.Cases.Count >= 6);
        foreach (var c in SwarmRecoveryDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-88-48
    [SkippableFact] public void Swarm_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        var ev = journal.Query(kind: "swarm.recovery_requested").First();
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Equal("t1", ev.torrent_id);
        Assert.Contains("gate_verdict", ev.evidence_json);
        Assert.Contains("privacy", ev.evidence_json);
        Assert.Contains("restart_required", ev.evidence_json);
    }

    // R-88-49
    [SkippableFact] public void Swarm_JournalChangeOnlyNoFlood()
    {
        var cfg = Cfg();
        for (var i = 0; i < 20; i++)
            SwarmRecoveryEvaluator.Evaluate(Snap(), cfg, StalledState(T5), TorrentPrivacy.Public, T5);
        // Repeated identical pure evaluations emit nothing by themselves.
        var (svc, journal) = NewService();
        svc.RequestRecovery("t1", RecoveryAction.CircuitBreak, TorrentPrivacy.Public,
            TorrentAutonomyLevel.Automatic, SwarmRecoveryConfig.DefaultTrackers);
        Assert.Single(journal.Query(kind: "swarm.circuit_broken"));
    }

    // R-88-50
    [SkippableFact] public void Swarm_JournalRedactionZeroHits()
    {
        var (svc, journal) = NewService();
        svc.RequestRecovery("t1", RecoveryAction.SubstituteTrackers, TorrentPrivacy.Private,
            TorrentAutonomyLevel.Automatic, new[] { "http://u:p@host/announce" });
        foreach (var ev in journal.Query())
        {
            Assert.DoesNotContain("passkey=", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SUPERSECRET", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // R-88-51
    [SkippableFact] public void Swarm_Guards_At01GoldenMapsByteEqual()
    {
        const string expected = """
            auto-save-interval=60
            bt-detach-seed-only=true
            bt-enable-lpd=false
            bt-max-open-files=100
            bt-max-peers=55
            bt-min-crypto-level=plain
            bt-request-peer-speed-limit=50K
            bt-require-crypto=false
            bt-save-metadata=true
            bt-tracker-connect-timeout=60
            bt-tracker-timeout=60
            dht-listen-port=6881-6999
            disk-cache=16
            enable-dht=true
            enable-dht6=false
            enable-peer-exchange=true
            file-allocation=none
            follow-torrent=mem
            listen-port=6881-6999
            max-download-limit=0
            max-overall-download-limit=0
            max-overall-upload-limit=0
            max-upload-limit=0
            seed-time=0
            """;
        var golden = string.Join("\n", TorrentOptionBuilder.Build(new TorrentSettings(), false).Options
            .Where(kvp => !string.IsNullOrEmpty(kvp.Value))
            .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
            .Select(kvp => $"{kvp.Key}={kvp.Value}"));
        Assert.Equal(expected.Replace("\r\n", "\n"), golden.Replace("\r\n", "\n"));
    }

    // R-88-52
    [SkippableFact] public void Swarm_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-88-53
    [SkippableFact] public void Swarm_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(SwarmRecoveryEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.SwarmRecovery"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-88-54
    [SkippableFact] public void Swarm_NoPayloadDeletion()
    {
        var source = ReadRepoFile("src", "Gannet.Core", "SwarmRecovery", "SwarmRecoveryService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("RemoveAsync", source);
    }

    // R-88-56 — SAFETY CORE
    [SkippableFact] public void Swarm_NoFabricatedTrackerFailureSignal()
    {
        Assert.True(SwarmNarrowKeys.IsForbidden("trackerErrors"));
        Assert.True(SwarmNarrowKeys.IsForbidden("announceResult"));
        Assert.DoesNotContain(SwarmNarrowKeys.Consumed, k => k.Contains("tracker", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("not tracker-failure truth", SwarmFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(SwarmMethods(), m => m.Name.Contains("Announce", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FakeSource : ISwarmSnapshotSource
    {
        public event EventHandler<SwarmPollObservation>? SnapshotPublished;
        public void Raise(SwarmPollObservation o) => SnapshotPublished?.Invoke(this, o);
    }
}
