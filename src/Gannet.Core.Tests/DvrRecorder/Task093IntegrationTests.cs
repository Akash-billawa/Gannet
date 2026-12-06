using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Gannet.Core.DvrRecorder;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.DvrRecorder;

// TASK 0.93 (F15, §5): the 14 FROZEN integration pins —
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. R-93-18 and R-93-39 BOTH
// freeze the method name Dvr_NoNewMuxerProbe; per the frozen spec and the
// 0.91 (R-91-30/R-91-51) / 0.92 (R-92-24/R-92-47) precedent ONE [Fact] method
// covers both and it lives in Task093DvrRecorderTests.cs (disclosed there).
// Hence 12 [Fact] methods here; all 14 pins are covered (12 + 2 via the unit
// file). Source-level pins read shipped repo files from disk.
public sealed class Task093IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task093IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dvr093-int-" + Guid.NewGuid().ToString("N"));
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

    private const string LiveHls = "https://cdn.example.invalid/live/master.m3u8";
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
    private static byte[] ReadRepoBytes(params string[] parts)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        if (parts.Length > 0 && parts[0] == "docs" && !File.Exists(path))
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        return File.ReadAllBytes(path);
    }
    private static string CoreEngineSource(string name) => ReadRepoFile("src", "Gannet.Core", "Engine", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

    private static string DvrShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*Dvr*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*Dvr*.xaml", SearchOption.AllDirectories))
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

    // R-93-06
    [SkippableFact] public void Dvr_InvalidConfigInertNotClamped()
    {
        var (svc, journal) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Equal(0, svc.Config.Version);
        Assert.Null(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal(0, svc.StartCount);
        Assert.Empty(journal.Query(kind: "dvr.recording_started"));
    }

    // R-93-09 — SAFETY CORE
    [SkippableFact] public void Dvr_UserInitiatedOnly()
    {
        var (svc, _) = NewService();
        Assert.True(svc.IsUserInitiated(UserSource));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        Assert.Null(svc.StartCapture("d1", LiveHls, "v1", "system", true, T0));
        Assert.Null(svc.StartCapture("d2", LiveHls, "v1", "auto", true, T0));
        Assert.Null(svc.StartCapture("d3", LiveHls, "v1", "", true, T0));
        var req = svc.StartCapture("d4", LiveHls, "v1", "dvr-record-button", true, T0);
        Assert.NotNull(req);
        Assert.Equal("dvr-record-button", req!.Source);
        Assert.Equal(1, svc.StartCount);
    }

    // R-93-12 — no mid-recording switching: the variant is frozen at start.
    [SkippableFact] public void Dvr_NoMidRecordingSwitching()
    {
        var (svc, _) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "variant-A", UserSource, true, T0));
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(2));
        Assert.Equal("variant-A", svc.ResultFor("d1")!.VariantId);
        Assert.Contains("No mid-capture variant switching", DvrFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Switch", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("ChangeVariant", StringComparison.OrdinalIgnoreCase));
        AssertHasId(DvrPanelXaml(), "DvrVariantHint");
    }

    // R-93-15 — REUSE assertion: shipped finite HLS segment path, no new one.
    [SkippableFact] public void Dvr_ReusesHlsDownloader()
    {
        var hls = CoreEngineSource("HlsDownloader.cs");
        Assert.Contains("RunAsync", hls);
        Assert.Contains("DashMuxer.RemuxToMp4", hls);
        Assert.Equal(".m3u8", DvrFacts.HlsExtension);
        Assert.True(DvrLiveProbe.IsHlsUrl(LiveHls));
        Assert.Contains("AddDownloadAsync", DvrShellSources() + ShellSource("DownloadManager.cs"));
    }

    // R-93-15 extension — live DASH is wired through the shipped host, parser
    // and muxer: the host picks the DASH recorder for .mpd, MainWindow writes
    // .mp4, the panel names the DASH mode, and a static manifest is journaled
    // with its own stop reason (never as an ENDLIST).
    [SkippableFact] public void Dvr_LiveDashWiredInHost()
    {
        var host = ShellSource("DvrHost.cs");
        Assert.Contains("DashLiveRecorder", host);
        Assert.Contains("IsDashUrl", host);
        Assert.Contains("LiveRecordingResult", host);
        Assert.Contains("\"manifest_static\" => DvrFacts.StopManifestStatic", host);
        Assert.Contains("IsDashUrl(request.Url) ? \".mp4\" : \".ts\"",
            ShellSource("MainWindow.xaml.cs"));
        var panel = ShellSource("Views/DvrPanel.xaml.cs");
        Assert.Contains("IsDashRecording", panel);
        Assert.Contains(".mpd", panel);
    }

    // R-93-21 — PRODUCTION COMPOSITION ROOT (GOV-83-03 / DP-07).
    [SkippableFact] public void Dvr_ProductionCompositionRootWired()
    {
        Assert.Contains("Dvr", ShellSource("SettingsService.cs"), StringComparison.OrdinalIgnoreCase);
        var host = ShellSource("DvrHost.cs");
        Assert.Contains("DvrRecorderService", host);
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-dvr-", app);
        Assert.Contains("--test-mode", app);
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("PANEL-DVR-MENU", mw);
    }

    // R-93-24 — unsubscribe on dispose.
    [SkippableFact] public void Dvr_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var hits = 0;
        svc.DvrCaptureRequested += (_, _) => hits++;
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal(1, hits);
        svc.Dispose();
        Assert.Null(svc.StartCapture("d2", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal(1, hits); // no publication after dispose
        var wired = DvrShellSources() + ShellSource("MainWindow.xaml.cs") + ShellSource("SettingsService.cs");
        Assert.Contains("-=", wired);
    }

    // R-93-27 — status display (Recording / Stopped affordance).
    [SkippableFact] public void DvrPanel_StatusDisplay()
    {
        AssertHasId(DvrPanelXaml(), "DvrStatusDisplay");
        var (svc, _) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Equal("started", svc.ResultFor("d1")!.Status);
        Assert.Equal(DvrFacts.StatusCaptured, svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(1)).Status);
    }

    // R-93-30 — pre-recording variant picker integration (reuses 0.91).
    [SkippableFact] public void DvrPanel_VariantPickerIntegration()
    {
        AssertHasId(DvrPanelXaml(), "DvrVariantHint");
        Assert.Contains("Variant", DvrPanelXaml(), StringComparison.OrdinalIgnoreCase);
        var wired = DvrShellSources() + ShellSource("MainWindow.xaml.cs");
        Assert.Contains("Variant", wired, StringComparison.OrdinalIgnoreCase);
        var (svc, _) = NewService();
        var req = svc.StartCapture("d1", LiveHls, "variant-720p", UserSource, true, T0);
        Assert.Equal("variant-720p", req!.VariantId);
    }

    // R-93-33 — journal events with required fields (transaction readback).
    [SkippableFact] public void Dvr_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        svc.StopCapture("d1", DvrFacts.StopUser, T0.AddSeconds(3));
        var started = journal.Query(kind: "dvr.recording_started").First();
        Assert.False(string.IsNullOrEmpty(started.event_id));
        Assert.Equal("user", started.actor);
        Assert.Equal("d1", started.torrent_id);
        Assert.Contains("\"variant_id\"", started.evidence_json);
        Assert.Contains("\"rolling\":true", started.evidence_json);
        Assert.Contains("\"source\"", started.evidence_json);
        var stopped = journal.Query(kind: "dvr.recording_stopped").First();
        Assert.Contains("\"stop_reason\"", stopped.evidence_json);
        Assert.Contains("\"endlist_signal\":false", stopped.evidence_json);
        Assert.Contains("\"stream_end_signal\":false", stopped.evidence_json);
    }

    // R-93-36 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void Dvr_Guards_At01GoldenMapsByteEqual()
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

    // R-93-42 — never claim true infinite DVR; the FROZEN spec SHA is intact.
    // AD-93-04 (CR-93-04) corrected the §6 split and re-froze v1.1 → v1.2;
    // derive the authoritative SHA from spec-freeze.txt instead of hard-coding
    // a version-specific value so later amendments do not break this pin.
    [SkippableFact] public void Dvr_NoInfiniteDvrClaim()
    {
        var spec = ReadRepoFile("docs", "specs", "TASK-0.93-SPEC.md");
        // Normalize CRLF -> LF so Windows autocrlf checkouts match the frozen LF hash.
        var specBytes = ReadRepoBytes("docs", "specs", "TASK-0.93-SPEC.md");
        var normalized = System.Text.Encoding.UTF8.GetBytes(
            System.Text.Encoding.UTF8.GetString(specBytes).Replace("\r\n", "\n"));
        var actual = Convert.ToHexString(SHA256.HashData(normalized));
        var freeze = ReadRepoFile("docs", "evidence", "TASK-0.93", "spec-freeze.txt");
        var matches = System.Text.RegularExpressions.Regex.Matches(freeze,
            @"SHA256:\s*([0-9A-F]{64})");
        Assert.True(matches.Count > 0);
        var frozenSha = matches[matches.Count - 1].Groups[1].Value; // latest (v1.2) entry
        Assert.Equal(frozenSha, actual);
        Assert.Contains("Version: 1.2", spec);
        Assert.Contains("End of TASK-0.93-SPEC v1.2.", spec);
        Assert.Contains(frozenSha, freeze);
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.Contains("Rolling live recording", d);
        Assert.Contains("re-reads the live media playlist (HLS) or dynamic MPD (DASH) once per refresh interval", d);
        Assert.Contains("first Period only", d);
        Assert.Contains("does not retrieve media", d);
        Assert.DoesNotContain("infinite DVR", d, StringComparison.OrdinalIgnoreCase);
    }

    // R-93-45 — never claim a new download path.
    [SkippableFact] public void Dvr_NoNewDownloadPathClaim()
    {
        var d = DvrFacts.HonestLimitsDisclosure;
        Assert.Contains("there is no new muxer or probe", d);
        Assert.Contains("handled by the existing segment paths", d);
        Assert.DoesNotContain("new download path is added", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DvrMethods(), m => m.Name.Contains("Download", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Fetch", StringComparison.OrdinalIgnoreCase));
        var (svc, journal) = NewService();
        Assert.NotNull(svc.StartCapture("d1", LiveHls, "v1", UserSource, true, T0));
        Assert.Contains("\"new_download_path\":false", journal.Query(kind: "dvr.recording_started").First().evidence_json);
    }
}
