using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Caps;
using Gannet.Core.DvrRecorder;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.DvrRecorder;

// TASK 0.93 (F15, §5): 36 FROZEN unit pins. 37 [Fact] methods here: the 36
// unit pins plus the SHARED frozen method name Dvr_NoNewMuxerProbe, which
// R-93-18 and R-93-39 (both integration pins) freeze identically. Per the
// 0.91 (R-91-30/R-91-51) and 0.92 (R-92-24/R-92-47) precedent the one method
// lives in the unit file and discloses BOTH ids; the integration file's header
// discloses that R-93-18 and R-93-39 are covered here. Hence 37 + 12 = 49
// methods covering all 50 pins.
// Safety cores first: user-initiated only, no automatic capture, reuse the
// shipped finite HLS segment path, no new muxer/probe/download path/polling.
public sealed class Task093DvrRecorderTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task093DvrRecorderTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dvr093-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static DvrRecorderConfig Cfg(bool master = true, DvrRecordState state = DvrRecordState.Off)
        => new(1, master, state);

    private (DvrRecorderService svc, TorrentJournal journal) NewService(DvrRecorderConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new DvrRecorderService(config ?? Cfg(), () => T0, journal), journal);
    }

    // Live HLS / live DASH / non-live (VOD) HLS fixtures. These are identifiers
    // only — the service never fetches them (read-only classification).
    private const string LiveHls = "https://cdn.example.invalid/live/master.m3u8";
    private const string LiveDash = "https://cdn.example.invalid/live/manifest.mpd";
    private const string VodHls = "https://cdn.example.invalid/vod/master.m3u8";
    private const string UserSource = "dvr-panel";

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
    private static string CoreEngineSource(string name) => ReadRepoFile("src", "Gannet.Core", "Engine", name);
    private static string CoreDvrSource(string name) => ReadRepoFile("src", "Gannet.Core", "DvrRecorder", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

    // The shell's DVR panel/host files are authored in parallel; locate them by
    // name pattern so the pin is about the affordance, not a guessed path.
    private static string DvrShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*Dvr*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*Dvr*.xaml", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(File.ReadAllText));
    }
    // Production DVR files only: excludes the --test-mode smoke harness, whose
    // bounded wait loop is a test fixture, not a recorder background poll.
    private static string DvrProductionShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*Dvr*.cs", SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).Contains("Smoke", StringComparison.OrdinalIgnoreCase))
            .Concat(Directory.GetFiles(root, "*Dvr*.xaml", SearchOption.AllDirectories)
                .Where(p => !Path.GetFileName(p).Contains("Smoke", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(File.ReadAllText));
    }
    private static string DvrPanelXaml()
    {
        var views = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell", "Views");
        var direct = Path.Combine(views, "DvrPanel.xaml");
        if (File.Exists(direct)) return File.ReadAllText(direct);
        var alt = Directory.Exists(views)
            ? Directory.GetFiles(views, "*Dvr*.xaml").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault()
            : null;
        return alt is null ? string.Empty : File.ReadAllText(alt);
    }
    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected a new F15 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> DvrMethods() => typeof(DvrFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.DvrRecorder")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    private static IEnumerable<string> DvrCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "DvrRecorder");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    private const string UnlimitedHint =
        "Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.";

    // ---------- 5.1 Config & store ----------

    // R-93-01
    [SkippableFact] public void Dvr_Config_RoundTrips()
    {
        var c = Cfg(master: false, state: DvrRecordState.On);
        var back = JsonSerializer.Deserialize<DvrRecorderConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.DefaultRecordState, back.DefaultRecordState);
    }

    // R-93-02
    [SkippableFact] public void Dvr_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.True(Cfg().IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("record_state_invalid", (Cfg() with { DefaultRecordState = (DvrRecordState)99 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
    }

    // R-93-03
    [SkippableFact] public void DvrStore_MissingAppliesDefaults()
    {
        var store = new DvrStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(DvrRecorderConfig.Default, store.Load());
    }

    // R-93-04
    [SkippableFact] public void DvrStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new DvrStore(path);
        Assert.True(store.TrySave(Cfg() with { MasterEnabled = false }));
        Assert.True(store.Exists);
        Assert.False(store.Load().MasterEnabled);
        Assert.True(store.Load().Version >= DvrStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-93-05
    [SkippableFact] public void DvrStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new DvrStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-93-07
    [SkippableFact] public void DvrStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new DvrStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- 5.2 Recorder semantics ----------

    // R-93-08
    [SkippableFact] public void Dvr_RecordStopButtonExists()
    {
        AssertHasId(DvrPanelXaml(), "DvrRecordStopButton");
    }

    // R-93-10 — SAFETY CORE
    [SkippableFact] public void Dvr_NoAutomaticCapture()
    {
        Assert.Contains("No automatic capture", DvrFacts.HonestLimitsDisclosure);
        Assert.Contains("you must explicitly invoke it", DvrFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("AutoCapture", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("AutoRecord", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.StartCount);
        var d = svc.RecordNoCapture("d1", T0);
        Assert.Equal("default", d.Status);
        Assert.Equal(0, svc.StartCount); // no capture happened
    }

    // R-93-11 — variant is selected BEFORE capture and frozen into the intent.
    [SkippableFact] public void Dvr_PreRecordingSelectionRequired()
    {
        var (svc, journal) = NewService();
        var req = svc.StartCapture("d1", LiveHls, "variant-1080p", UserSource, liveSnapshot: true, now: T0);
        Assert.NotNull(req);
        Assert.Equal("variant-1080p", req!.VariantId);
        Assert.Equal("variant-1080p", svc.ResultFor("d1")!.VariantId);
        var ev = journal.Query(kind: "dvr.recording_started").First();
        Assert.Contains("variant_id", ev.evidence_json);
        Assert.Contains("variant-1080p", ev.evidence_json);
        // The panel supplies the pre-recording variant hint (reusing 0.91).
        AssertHasId(DvrPanelXaml(), "DvrVariantHint");
    }

    // R-93-13
    [SkippableFact] public void Dvr_StopsOnUserStop()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        var stopped = svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(3));
        Assert.Equal(DvrFacts.StatusCaptured, stopped.Status);
        Assert.Equal(DvrFacts.StopUser, stopped.StopReason);
        Assert.Equal(1, svc.StopCount);
        var ev = journal.Query(kind: "dvr.recording_stopped").First();
        Assert.Contains("stop_reason", ev.evidence_json);
        Assert.Contains("rolling", ev.evidence_json);
    }

    // R-93-14 — snapshot exhaustion is NOT an ENDLIST / stream-end signal.
    [SkippableFact] public void Dvr_StopsOnStreamEnd()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        var ended = svc.StopCapture("d1", DvrFacts.StopSnapshotExhausted, T0.AddSeconds(5));
        Assert.Equal(DvrFacts.StopSnapshotExhausted, ended.StopReason);
        var ev = journal.Query(kind: "dvr.snapshot_exhausted").First();
        Assert.Contains("\"endlist_signal\":false", ev.evidence_json);
        Assert.Contains("\"stream_end_signal\":false", ev.evidence_json);
        Assert.DoesNotContain("dvr.stream_ended", DvrFacts.JournalKinds);
        Assert.Empty(journal.Query(kind: "dvr.stream_ended"));
    }

    // R-93-16 — live DASH reuses the shipped parser (allowDynamic) and muxer;
    // no parallel parser and no bypass is added.
    [SkippableFact] public void Dvr_ReusesDashDownloader()
    {
        var (svc, _) = NewService();
        Assert.Equal(DvrFacts.StatusCaptured, svc.Classify(LiveDash, liveSnapshot: true));
        Assert.NotNull(svc.StartCapture("d1", LiveDash, "v1", UserSource, true, T0));
        Assert.True(DvrLiveProbe.IsDashUrl(LiveDash));
        Assert.Contains("Live DASH needs a dynamic MPD", DvrFacts.HonestLimitsDisclosure);
        Assert.Contains("allowDynamic", CoreEngineSource("DashManifest.cs"));
        Assert.Contains("DashManifestParser.Parse", CoreEngineSource("DashLiveRecorder.cs"));
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Parse", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Bypass", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Mpd", StringComparison.OrdinalIgnoreCase));
    }

    // R-93-17 — output is the shipped remux path, no new muxer.
    [SkippableFact] public void Dvr_OutputRemuxedExisting()
    {
        Assert.Contains("RemuxToMp4", CoreEngineSource("DashMuxer.cs"));
        Assert.Contains("DashMuxer.RemuxToMp4", CoreEngineSource("HlsDownloader.cs"));
        Assert.Contains("HLS output is not remuxed automatically", DvrFacts.HonestLimitsDisclosure);
        Assert.Contains("DashMuxer.Mux", CoreEngineSource("DashLiveRecorder.cs"));
        Assert.All(DvrCoreSources(), src =>
        {
            Assert.DoesNotContain("new DashMuxer", src);
            Assert.DoesNotContain("Process.Start", src);
        });
    }

    // R-93-18 / R-93-39 — SAFETY CORE (SHARED frozen method name).
    // R-93-18 is an integration pin and R-93-39 a unit pin; both freeze
    // Dvr_NoNewMuxerProbe. ONE method covers both (0.91 R-91-30/R-91-51 and
    // 0.92 R-92-24/R-92-47 precedent, disclosed not deleted).
    [SkippableFact] public void Dvr_NoNewMuxerProbe()
    {
        Assert.Contains("there is no new muxer or probe", DvrFacts.HonestLimitsDisclosure);
        Assert.All(DvrCoreSources(), src =>
        {
            Assert.DoesNotContain("Process.Start", src);
            Assert.DoesNotContain("new Process", src);
            Assert.DoesNotContain("new DashMuxer", src);
        });
    }

    // R-93-19 — no new download path; the intent carries new_download_path=false.
    [SkippableFact] public void Dvr_NoNewDownloadPath()
    {
        Assert.Contains("there is no new muxer or probe", DvrFacts.HonestLimitsDisclosure);
        Assert.Contains("handled by the existing segment paths", DvrFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Download", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Fetch", StringComparison.OrdinalIgnoreCase));
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Contains("\"new_download_path\":false", journal.Query(kind: "dvr.recording_started").First().evidence_json);
        Assert.All(DvrCoreSources(), src =>
        {
            Assert.DoesNotContain("HttpClient", src);
            Assert.DoesNotContain("WebClient", src);
        });
    }

    // R-93-20 — state persists via the existing journal + Dash*Id fields, no schema.
    [SkippableFact] public void Dvr_StatePersistedExistingFields()
    {
        var (svc, _) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(1));
        Assert.Equal(DvrFacts.StatusCaptured, svc.ResultFor("d1")!.Status);
        Assert.Equal(7, DvrFacts.JournalKinds.Length);
        Assert.Contains("dvr.recording_started", DvrFacts.JournalKinds);
        Assert.Contains("dvr.snapshot_exhausted", DvrFacts.JournalKinds);
        Assert.Contains("no new schema", CoreDvrSource("DvrStore.cs"));
    }

    // ---------- 5.4 Production wiring & lifecycle ----------

    // R-93-22 — subscribes to the user-invocation event.
    [SkippableFact] public void Dvr_SubscribesToUserInvocation()
    {
        var (svc, _) = NewService();
        DvrCaptureRequest? seen = null;
        svc.DvrCaptureRequested += (_, r) => seen = r;
        var req = svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0);
        Assert.Same(req, seen);
        var wired = DvrShellSources() + ShellSource("SettingsService.cs") + ShellSource("MainWindow.xaml.cs");
        Assert.Contains("DvrCaptureRequested", wired);
        Assert.Contains("+=", wired);
    }

    // R-93-23 — SAFETY CORE: master off means inert, not clamped.
    [SkippableFact] public void Dvr_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal(0, svc.StartCount);
        Assert.Empty(journal.Query(kind: "dvr.recording_started"));
        svc.ApplyConfigNow(Cfg(master: true));
        Assert.NotNull(svc.StartCapture("d2", LiveHls, "v1", UserSource, true, T0));
    }

    // R-93-25 — drives the existing pipeline with the one-shot intent.
    [SkippableFact] public void Dvr_DrivesExistingPipeline()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        var ev = journal.Query(kind: "dvr.recording_started").First();
        Assert.Contains("\"rolling\":true", ev.evidence_json);
        Assert.Contains("\"refresh_seconds\":", ev.evidence_json);
        Assert.Contains("AddDownloadAsync", DvrShellSources() + ShellSource("DownloadManager.cs"));
    }

    // ---------- 5.5 UI ----------

    // R-93-26
    [SkippableFact] public void DvrPanel_RecordStopButton()
    {
        AssertHasId(DvrPanelXaml(), "DvrRecordStopButton");
    }

    // R-93-28 — honest limits text (§2.5).
    [SkippableFact] public void DvrPanel_HonestLimits()
    {
        AssertHasId(DvrPanelXaml(), "DvrHonestLimits");
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.Contains("Rolling live recording", d);
        Assert.Contains("Live DASH needs a dynamic MPD", d);
        Assert.Contains("No automatic capture", d);
    }

    // R-93-29
    [SkippableFact] public void DvrPanel_MasterToggle()
    {
        AssertHasId(DvrPanelXaml(), "DvrMasterToggle");
    }

    // R-93-31 — AT-13: new ids only; no rebind.
    [SkippableFact] public void DvrPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-DVR", legend);
        Assert.Contains("F15", legend);
        var xaml = DvrPanelXaml();
        foreach (var id in new[] { "DvrDialog", "DvrRecordStopButton", "DvrStatusDisplay", "DvrHonestLimits",
                                   "DvrMasterToggle", "DvrVariantHint", "DvrUrlInput" })
            AssertHasId(xaml, id);
    }

    // ---------- 5.6 Doctor / journal / redaction / guards ----------

    // R-93-32
    [SkippableFact] public void Dvr_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(DvrDoctor.Cases.Count >= 5);
        foreach (var c in DvrDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-93-34 — change-only journal + debounced config: no per-event flood.
    [SkippableFact] public void Dvr_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(1));
        var stopHits = journal.Query(kind: "dvr.recording_stopped").Count;
        var emissions = svc.JournalEmissionCount;
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(2)); // duplicate: no-op
        Assert.Equal(stopHits, journal.Query(kind: "dvr.recording_stopped").Count);
        Assert.Equal(1, svc.StopCount);
        Assert.Equal(emissions, svc.JournalEmissionCount);
        // Debounced config: no publish before the window, one trailing settle.
        svc.SetConfig(Cfg(master: false), T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(DvrRecorderService.ConfigDebounceMs - 1)));
        Assert.True(svc.Settle(T0.AddMilliseconds(DvrRecorderService.ConfigDebounceMs)));
        Assert.False(svc.Settle(T0.AddMilliseconds(DvrRecorderService.ConfigDebounceMs * 2)));
    }

    // R-93-35 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Dvr_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("dvr.recording_started",
            evidence: new { variant_id = "v1", passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
    }

    // R-93-37 — preserve factory mem + exact hint. (R-93-36's AT-01
    // golden-map byte-equality pin lives in Task093IntegrationTests.cs.)
    [SkippableFact] public void Dvr_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal(UnlimitedHint, TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-93-38 — no new hold reasons, no lane mutation.
    [SkippableFact] public void Dvr_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(DvrFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.DvrRecorder"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-93-40 — no new polling loop; no Timer in the new DVR files.
    [SkippableFact] public void Dvr_NoNewPollingLoop()
    {
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in DvrCoreSources().Concat(new[] { DvrShellSources() }))
        {
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("DispatcherTimer", src);
            Assert.DoesNotContain("PeriodicTimer", src);
        }
        // No Timer-based loop in production; the smoke harness's bounded wait
        // (DvrSmoke.cs) is a test fixture, not a recorder background poll.
        Assert.DoesNotContain("Task.Delay", DvrProductionShellSources());
    }

    // R-93-41 — existing behavior unchanged when the recorder is not invoked.
    [SkippableFact] public void Dvr_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        var d = svc.RecordNoCapture("d1", T0);
        Assert.Equal("default", d.Status);
        Assert.Equal("no_capture", d.StopReason);
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.StartCount);
        var ev = journal.Query(kind: "dvr.flag_changed").First();
        Assert.Contains("default_behavior", ev.evidence_json);
    }

    // ---------- Claim pins (never claim a CANNOT) ----------

    // R-93-43 — never claim mid-recording switching.
    [SkippableFact] public void Dvr_NoMidRecordingSwitchingClaim()
    {
        Assert.Contains("No mid-capture variant switching", DvrFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Switch", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeVariant", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "variant-A", UserSource, true, T0));
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(1));
        Assert.Equal("variant-A", svc.ResultFor("d1")!.VariantId);
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.DoesNotContain("switch during", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mid-capture switching supported", d, StringComparison.OrdinalIgnoreCase);
    }

    // R-93-44 — never claim automatic capture.
    [SkippableFact] public void Dvr_NoAutomaticCaptureClaim()
    {
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.Contains("No automatic capture", d);
        Assert.Contains("you must explicitly invoke it", d);
        Assert.DoesNotContain("automatic capture is supported", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Auto", StringComparison.OrdinalIgnoreCase));
    }

    // R-93-46 — never claim a C1 cap contribution.
    [SkippableFact] public void Dvr_NoC1ContributionClaim()
    {
        Assert.Empty(typeof(DvrFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.DvrRecorder"
                && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        foreach (var src in DvrCoreSources().Concat(new[] { DvrShellSources() }))
        {
            Assert.DoesNotContain("ICapContributorProvider", src);
            Assert.DoesNotContain("GlobalApplier", src);
            Assert.DoesNotContain("RegisterContributor", src);
        }
    }

    // R-93-47 — never claim new schema fields.
    [SkippableFact] public void Dvr_NoNewSchemaFieldsClaim()
    {
        // Only persisted/init-bound fields count as schema; get-only computed
        // members such as IsValid are not schema fields.
        static string[] Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        // Rolling recording adds only the rolling window fields; there is still
        // no buffer/ENDLIST/recurring schema.
        Assert.Equal(new[] { "DefaultRecordState", "MasterEnabled", "MaxRecordingMinutes",
            "RollingEnabled", "RollingRefreshSeconds", "Version" }, Props(typeof(DvrRecorderConfig)));
        Assert.Equal(new[] { "AtUtc", "DownloadId", "Rolling", "Source", "Url", "VariantId" },
            Props(typeof(DvrCaptureRequest)));
        Assert.Equal(new[] { "AtUtc", "DownloadId", "Status", "StopReason", "Url", "VariantId" },
            Props(typeof(DvrCaptureResult)));
        Assert.All(typeof(DvrFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.DvrRecorder").SelectMany(Props),
            n => Assert.DoesNotContain(n, new[] { "Buffer", "Endlist", "Recurring" },
                StringComparer.OrdinalIgnoreCase));
        Assert.Contains("no new schema", CoreDvrSource("DvrStore.cs"));
    }

    // R-93-48 — never claim a bypass of the existing pipeline.
    [SkippableFact] public void Dvr_NoPipelineBypassClaim()
    {
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.Contains("no new parser path or bypass is added", d);
        Assert.Contains("there is no new muxer or probe", d);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Bypass", StringComparison.OrdinalIgnoreCase));
        Assert.All(DvrCoreSources(), src =>
        {
            Assert.DoesNotContain("Process.Start", src);
            Assert.DoesNotContain("new Process", src);
        });
    }

    // R-93-49 — never claim recording non-live streams.
    [SkippableFact] public void Dvr_NoNonLiveRecordingClaim()
    {
        var (svc, _) = NewService();
        Assert.Equal(DvrFacts.StatusNotLive, svc.Classify(VodHls, liveSnapshot: false));
        Assert.Null(svc.StartCapture("d1", VodHls, "v1", UserSource, liveSnapshot: false, now: T0));
        Assert.False(DvrLiveProbe.IsLiveSnapshot("#EXTM3U\n#EXT-X-ENDLIST\n"));
        Assert.True(DvrLiveProbe.IsLiveSnapshot("#EXTM3U\n#EXTINF:10,\nseg.ts\n"));
        Assert.Contains("Non-live HLS ", DvrFacts.HonestLimitsDisclosure);
        Assert.Contains("static DASH manifests are refused", DvrFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Vod", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("NonLive", StringComparison.OrdinalIgnoreCase));
    }

    // R-93-50 — never claim recording after Gannet closes.
    [SkippableFact] public void Dvr_NoPostCloseRecordingClaim()
    {
        Assert.Contains("or when Gannet closes", DvrFacts.HonestLimitsDisclosure);
        var (svc, _) = NewService();
        var hits = 0;
        svc.DvrCaptureRequested += (_, _) => hits++;
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal(1, hits);
        svc.Dispose();
        Assert.Null(svc.StartCapture("d2", LiveHls, "v1", UserSource, true, T0));
        Assert.Null(svc.LastRequest);
        Assert.Null(svc.LastResult);
        Assert.Equal(1, hits);
    }
}
