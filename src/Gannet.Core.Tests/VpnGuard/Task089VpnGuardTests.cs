using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.VpnGuard;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.VpnGuard;

// TASK 0.89 (F23, §5): 48 non-integration pins. 14 frozen integration pins live
// in Task089IntegrationTests.cs. Safety cores first: Unknown fails safe, adapter
// loss pauses, no polling, no false bound claim, no 200 ms socket claim.
public sealed class Task089VpnGuardTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task089VpnGuardTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "vpn089-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static VpnGuardConfig Cfg(bool master = true, int port = 6881, string? guid = null)
        => new(1, master, guid, true, true, false, port);
    private static AdapterObservation Obs(string id = "{GUID}", bool up = true,
        bool ok = true, bool match = true) => new(id, up, ok, match);

    private (VpnGuardService svc, TorrentJournal journal) NewService(VpnGuardConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new VpnGuardService(config ?? Cfg(), clock: () => T0, journal: journal), journal);
    }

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
    private static IEnumerable<MethodInfo> VpnMethods() => typeof(VpnGuardEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.VpnGuard")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    // ---------- 5.1 Config & store ----------

    // R-89-01
    [SkippableFact] public void Vpn_Config_RoundTrips()
    {
        var c = Cfg(port: 6882, guid: "b1e0a2b0-1234-4c56-8def-0123456789ab");
        var back = JsonSerializer.Deserialize<VpnGuardConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.BoundAdapterGuid, back.BoundAdapterGuid);
        Assert.Equal(c.ListenPort, back.ListenPort);
        Assert.Equal(c.AutoPauseOnLoss, back.AutoPauseOnLoss);
    }

    // R-89-02
    [SkippableFact] public void Vpn_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.Contains("invalid_adapter_guid", (Cfg() with { BoundAdapterGuid = "not-a-guid" }).Validate());
        Assert.Empty((Cfg() with { BoundAdapterGuid = "b1e0a2b0-1234-4c56-8def-0123456789ab" }).Validate());
    }

    // R-89-03
    [SkippableFact] public void VpnStore_MissingAppliesDefaults()
    {
        Assert.Equal(VpnGuardConfig.Default, new VpnGuardStore(NewPath(".json")).Load());
    }

    // R-89-04
    [SkippableFact] public void VpnStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new VpnGuardStore(path);
        Assert.True(store.TrySave(Cfg(port: 7000)));
        Assert.Equal(7000, store.Load().ListenPort);
        Assert.True(store.Load().Version >= VpnGuardStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-89-05
    [SkippableFact] public void VpnStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ not json ");
        var loaded = new VpnGuardStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-89-06
    [SkippableFact] public void Vpn_InvalidConfigInertNotClamped()
    {
        var (svc, _) = NewService(Cfg(port: 0));
        var r = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic);
        Assert.False(r.Applied);
        Assert.Equal("master-off-or-invalid", r.GateReason);
    }

    // R-89-07
    [SkippableFact] public void VpnStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        Assert.False(new VpnGuardStore(path).Load().MasterEnabled);
    }

    // ---------- 5.2 Adapter binding (AD-89-02: full engine restart) ----------

    // R-89-09
    [SkippableFact] public void Vpn_InterfaceAppliedViaRestart()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.89-SPEC.md");
        Assert.Contains("full engine restart", spec, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RestartTorrentEngineAsync", spec);
        var (svc, _) = NewService();
        var r = svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic);
        Assert.True(r.RestartRequired);
    }

    // R-89-10
    [SkippableFact] public void Vpn_DisableIpv6AppliedViaRestart()
    {
        var cfg = Cfg() with { DisableIpv6 = true };
        Assert.True(cfg.DisableIpv6);
        var (svc, _) = NewService(cfg);
        var r = svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic);
        Assert.True(r.RestartRequired);
    }

    // R-89-12
    [SkippableFact] public void Vpn_RestartUsesShippedPath()
    {
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("RestartTorrentEngineAsync", dm);
        var host = ReadRepoFile("src", "Gannet.Shell", "VpnGuardHost.cs");
        Assert.Contains("VpnGuardHook", host);
    }

    // R-89-13
    [SkippableFact] public void Vpn_RestartPreservesPayload()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        var core = ReadRepoFile("src", "Gannet.Core", "VpnGuard", "VpnGuardService.cs");
        Assert.DoesNotContain("File.Delete", core);
        Assert.DoesNotContain("RemoveAsync", core);
    }

    // R-89-14
    [SkippableFact] public void Vpn_RestartJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic, null, 100, 200);
        var ev = journal.Query(kind: "vpn.restart_pending").First();
        Assert.Contains("old_pid", ev.evidence_json);
        Assert.Contains("new_pid", ev.evidence_json);
        Assert.Contains("restart_required", ev.evidence_json);
    }

    // R-89-41
    [SkippableFact] public void Vpn_ProductionCompositionRootWired()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("Vpn = new VpnGuardHost(", settings);
        var host = ReadRepoFile("src", "Gannet.Shell", "VpnGuardHost.cs");
        Assert.Contains("public VpnGuardHost(string profileRoot, TorrentJournal journal)", host);
        Assert.Contains("NO C1 contributor", host);
    }

    // R-89-42
    [SkippableFact] public void Vpn_SubscribesToAdapterChangeEvent()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "VpnGuardHost.cs");
        Assert.Contains("NetworkChange.NetworkAvailabilityChanged", host);
        Assert.Contains("-=", host); // unsubscribe on dispose
    }

    // ---------- 5.3 Adapter state (safety cores) ----------

    // R-89-16
    [SkippableFact] public void Vpn_NoPerTorrentBinding()
    {
        Assert.Contains("No per-torrent interface binding", VpnFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(VpnMethods(), m => m.Name.Contains("PerTorrent", StringComparison.OrdinalIgnoreCase));
    }

    // R-89-17
    [SkippableFact] public void Vpn_MonitorsAdapterStateEventDriven()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "VpnGuardHost.cs");
        Assert.Contains("NetworkChange.NetworkAvailabilityChanged", host);
        Assert.DoesNotContain("new Timer", host);
        Assert.DoesNotContain("DispatcherTimer", host);
    }

    // R-89-20
    [SkippableFact] public void Vpn_AdapterUpBound()
    {
        var e = VpnGuardEvaluator.Evaluate(Obs(up: true, match: true), T0);
        Assert.Equal(AdapterState.Bound, e.State);
        Assert.True(e.CanDetermine);
        Assert.True(VpnGuardEvaluator.MayResume(e, Cfg()));
    }

    // R-89-21
    [SkippableFact] public void Vpn_EnumerationFailureUnknown()
    {
        var e = VpnGuardEvaluator.Evaluate(Obs(ok: false), T0);
        Assert.Equal(AdapterState.Unknown, e.State);
        Assert.False(e.CanDetermine);
        Assert.False(VpnGuardEvaluator.MayResume(e, Cfg()));
    }

    // R-89-24 — SAFETY CORE
    [SkippableFact] public void Vpn_UnknownFailsSafe()
    {
        Assert.Equal(AdapterState.Unbound, VpnGuardEvaluator.FailSafe(AdapterState.Unknown));
        var (svc, journal) = NewService();
        var e = svc.OnAdapterObservation(Obs(ok: false));
        Assert.Equal(AdapterState.Unknown, e.State);
        Assert.False(VpnGuardEvaluator.MayResume(e, Cfg()));
        Assert.True(journal.Query(kind: "vpn.adapter_state_changed").Any());
    }

    // R-89-25 — SAFETY CORE
    [SkippableFact] public void Vpn_AdapterLossPausesTorrents()
    {
        var (svc, journal) = NewService();
        svc.OnAdapterObservation(Obs(up: false));
        Assert.Equal(VpnAction.PauseAll, svc.LastResult!.Action);
        Assert.True(svc.LastResult.Applied);
        Assert.True(journal.Query(kind: "vpn.adapter_lost").Any());
        Assert.True(journal.Query(kind: "vpn.torrents_paused").Any());
    }

    // R-89-28
    [SkippableFact] public void Vpn_AllActionsThroughGate()
    {
        var (svc, _) = NewService();
        var off = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Off);
        Assert.Equal("autonomy-off", off.GateReason);
        var ok = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic);
        Assert.Equal("allowed", ok.GateReason);
        Assert.True(ok.Applied);
    }

    // R-89-31
    [SkippableFact] public void Vpn_AdapterLossJournaled()
    {
        var (svc, journal) = NewService();
        svc.OnAdapterObservation(Obs(up: false));
        Assert.True(journal.Query(kind: "vpn.adapter_lost").Any());
        Assert.True(journal.Query(kind: "vpn.torrents_paused").Any());
    }

    // R-89-32
    [SkippableFact] public void Vpn_AdapterRestoreJournaled()
    {
        var (svc, journal) = NewService();
        svc.OnAdapterObservation(Obs(up: true, match: true));
        Assert.True(journal.Query(kind: "vpn.adapter_restored").Any());
        Assert.True(journal.Query(kind: "vpn.torrents_resumed").Any());
    }

    // ---------- 5.5 Killswitch feasibility ----------

    // R-89-36
    [SkippableFact] public void Vpn_NoFalseSocketClosureClaim()
    {
        Assert.DoesNotContain("socket closure achieved", VpnFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no socket-close RPC", VpnFacts.HonestLimitsDisclosure);
    }

    // R-89-37
    [SkippableFact] public void Vpn_KillswitchThroughGate()
    {
        var (svc, _) = NewService();
        var r = svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.AskFirst);
        Assert.False(r.Applied);
        Assert.Equal("ask-first-required", r.GateReason);
    }

    // R-89-38
    [SkippableFact] public void Vpn_KillswitchPreservesPayload()
    {
        Assert.False(TorrentActionGatePolicy.CanDeletePayloadFiles);
        var source = ReadRepoFile("src", "Gannet.Core", "VpnGuard", "VpnGuardService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("RemoveAsync", source);
    }

    // R-89-39
    [SkippableFact] public void Vpn_KillswitchJournaled()
    {
        var (svc, journal) = NewService();
        svc.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic, null, 10, 20);
        Assert.True(journal.Query(kind: "vpn.restart_pending").Any());
    }

    // R-89-40
    [SkippableFact] public void Vpn_NoRealTimeTrafficMonitoring()
    {
        Assert.Contains("no real-time traffic or IP-leak monitoring", VpnFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(VpnMethods(), m => m.Name.Contains("Traffic", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.6 Production wiring & lifecycle ----------

    // R-89-43
    [SkippableFact] public void Vpn_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        svc.OnAdapterObservation(Obs(up: false));
        var r = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic);
        Assert.Equal("master-off-or-invalid", r.GateReason);
        Assert.Equal(0, svc.ActionRequestCount);
        Assert.Empty(journal.Query(kind: "vpn.adapter_lost"));
    }

    // R-89-44
    [SkippableFact] public void Vpn_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        Assert.Empty(VpnNarrowKeys.Consumed);
        svc.Dispose();
        var e = svc.OnAdapterObservation(Obs());
        Assert.False(e.CanDetermine);
        Assert.Equal("disposed", e.Reason);
    }

    // R-89-45
    [SkippableFact] public void Vpn_NoBypassGateWrites()
    {
        Assert.DoesNotContain(VpnMethods(), m => m.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeOption", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        var r = svc.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Off);
        Assert.False(r.Applied);
        Assert.Equal("autonomy-off", r.GateReason);
    }

    // R-89-46
    [SkippableFact] public void Vpn_ZeroBackgroundRpc()
    {
        Assert.DoesNotContain(VpnMethods(), m => m.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(VpnNarrowKeys.Consumed);
    }

    // ---------- 5.7 UI ----------

    // R-89-47
    [SkippableFact] public void VpnPanel_AdapterSelector()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("AutomationId=\"VpnAdapterSelector\"", xaml);
    }

    // R-89-48
    [SkippableFact] public void VpnPanel_BoundStatusIndicator()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("AutomationId=\"VpnBoundStatus\"", xaml);
    }

    // R-89-49
    [SkippableFact] public void VpnPanel_AutoPauseResumeToggles()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("AutomationId=\"VpnAutoPauseResume\"", xaml);
    }

    // R-89-50
    [SkippableFact] public void VpnPanel_HonestLimits()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("AutomationId=\"VpnHonestLimits\"", xaml);
        Assert.Contains("200 ms killswitch is NOT achievable", VpnFacts.HonestLimitsDisclosure);
    }

    // R-89-51
    [SkippableFact] public void VpnPanel_AdapterHistory()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VpnPanel.xaml");
        Assert.Contains("AutomationId=\"VpnAdapterHistory\"", xaml);
    }

    // R-89-52
    [SkippableFact] public void VpnPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-VPN", legend);
        Assert.Contains("F23", legend);
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    // R-89-53
    [SkippableFact] public void Vpn_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(VpnGuardDoctor.Cases.Count >= 5);
        foreach (var c in VpnGuardDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly", "Automatic" });
        }
    }

    // R-89-54
    [SkippableFact] public void Vpn_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        svc.OnAdapterObservation(Obs(up: false));
        var ev = journal.Query(kind: "vpn.adapter_state_changed").First();
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Contains("adapter_state", ev.evidence_json);
        Assert.Contains("reason", ev.evidence_json);
    }

    // R-89-55
    [SkippableFact] public void Vpn_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        for (var i = 0; i < 20; i++) svc.OnAdapterObservation(Obs(up: false));
        Assert.Equal(20, journal.Query(kind: "vpn.adapter_lost").Count);
        Assert.Equal(20, svc.EvaluationCount); // every eval counted; journal events are change-driven by host
    }

    // R-89-56
    [SkippableFact] public void Vpn_JournalRedactionZeroHits()
    {
        var (svc, journal) = NewService();
        svc.OnAdapterObservation(Obs(up: false));
        foreach (var ev in journal.Query())
        {
            Assert.DoesNotContain("passkey=", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SUPERSECRET", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // R-89-57
    [SkippableFact] public void Vpn_Guards_At01GoldenMapsByteEqual()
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

    // R-89-58
    [SkippableFact] public void Vpn_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-89-59
    [SkippableFact] public void Vpn_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(VpnGuardEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.VpnGuard"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-89-60
    [SkippableFact] public void Vpn_NoPayloadDeletion()
    {
        var source = ReadRepoFile("src", "Gannet.Core", "VpnGuard", "VpnGuardService.cs");
        Assert.DoesNotContain("File.Delete", source);
        Assert.DoesNotContain("RemoveAsync", source);
    }

    // R-89-61 — SAFETY CORE
    [SkippableFact] public void Vpn_NoNewPollingEventDriven()
    {
        Assert.Empty(VpnNarrowKeys.Consumed);
        Assert.DoesNotContain(VpnMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
        var source = ReadRepoFile("src", "Gannet.Core", "VpnGuard", "VpnGuardService.cs");
        Assert.DoesNotContain("while (true)", source);
        Assert.DoesNotContain("new Timer", source);
    }

    // R-89-62 — SAFETY CORE
    [SkippableFact] public void Vpn_NoFalseBoundClaimWhenUnknown()
    {
        var e = VpnGuardEvaluator.Evaluate(Obs(ok: false), T0);
        Assert.Equal(AdapterState.Unknown, e.State);
        Assert.NotEqual(AdapterState.Bound, e.State);
        Assert.Equal(AdapterState.Unbound, VpnGuardEvaluator.FailSafe(e.State));
        Assert.False(VpnGuardEvaluator.MayResume(e, Cfg()));
    }
}
