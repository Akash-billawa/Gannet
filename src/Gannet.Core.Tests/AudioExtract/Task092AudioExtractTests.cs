using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.AudioExtract;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.AudioExtract;

// TASK 0.92 (F14, §5): 36 FROZEN unit pins. 36 distinct [Fact] methods — the
// shared frozen name Audio_NoNewMuxerProbe (R-92-24 / R-92-47) lives HERE,
// mirroring 0.91's R-91-30 / R-91-51 duplicate; it covers both pins, so the
// integration file carries the other 13 integration methods (R-92-24 is
// disclosed as covered by this method in that file's header).
// Safety cores first: user-initiated only, no automatic extraction, reuse the
// shipped audio-only path, no new muxer/probe, no DRM bypass.
public sealed class Task092AudioExtractTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task092AudioExtractTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "audio092-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static AudioExtractConfig Cfg(bool master = true, AudioFormat fmt = AudioFormat.M4A,
        bool preferM4a = true) => new(1, master, fmt, preferM4a);

    private (AudioExtractService svc, TorrentJournal journal) NewService(
        AudioExtractConfig? config = null, bool ffmpeg = true)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new AudioExtractService(config ?? Cfg(), () => T0, journal, () => ffmpeg), journal);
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
    private static string CoreEngineSource(string name)
        => ReadRepoFile("src", "Gannet.Core", "Engine", name);
    private static string ShellSource(string name)
        => ReadRepoFile("src", "Gannet.Shell", name);

    // The shell's audio panel/host files are authored in parallel; locate them
    // by name pattern so the pin is about the affordance, not a guessed path.
    private static string AudioShellSources()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell");
        if (!Directory.Exists(root)) return string.Empty;
        return string.Concat(Directory.GetFiles(root, "*Audio*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*Audio*.xaml", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(File.ReadAllText));
    }
    private static string AudioPanelXaml()
    {
        var views = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell", "Views");
        var direct = Path.Combine(views, "AudioExtractPanel.xaml");
        if (File.Exists(direct)) return File.ReadAllText(direct);
        var alt = Directory.Exists(views)
            ? Directory.GetFiles(views, "*Audio*.xaml").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault()
            : null;
        return alt is null ? string.Empty : File.ReadAllText(alt);
    }
    private static void AssertHasId(string xaml, params string[] candidates)
        => Assert.True(candidates.Any(c => xaml.Contains("AutomationId=\"" + c + "\"", StringComparison.OrdinalIgnoreCase)),
            "expected a new F14 AutomationId matching one of: " + string.Join(", ", candidates));

    private static IEnumerable<MethodInfo> AudioMethods() => typeof(AudioFacts).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.AudioExtract")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    private static IEnumerable<string> AudioCoreSources()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "Gannet.Core", "AudioExtract");
        return Directory.GetFiles(dir, "*.cs").Select(File.ReadAllText);
    }

    // ---------- 5.1 Config & store ----------

    // R-92-01
    [SkippableFact] public void Audio_Config_RoundTrips()
    {
        var c = Cfg(fmt: AudioFormat.MP3, preferM4a: false);
        var back = JsonSerializer.Deserialize<AudioExtractConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.MasterEnabled, back.MasterEnabled);
        Assert.Equal(c.DefaultFormat, back.DefaultFormat);
        Assert.Equal(c.PreferM4AWhenFfmpegAbsent, back.PreferM4AWhenFfmpegAbsent);
    }

    // R-92-02
    [SkippableFact] public void Audio_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.True(Cfg().IsValid);
        Assert.Contains("version<1", (Cfg() with { Version = 0 }).Validate());
        Assert.Contains("format_invalid", (Cfg() with { DefaultFormat = (AudioFormat)99 }).Validate());
        Assert.False((Cfg() with { Version = 0 }).IsValid);
    }

    // R-92-03
    [SkippableFact] public void AudioStore_MissingAppliesDefaults()
    {
        var store = new AudioStore(NewPath(".json"));
        Assert.False(store.Exists);
        Assert.Equal(AudioExtractConfig.Default, store.Load());
    }

    // R-92-04
    [SkippableFact] public void AudioStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new AudioStore(path);
        Assert.True(store.TrySave(Cfg() with { DefaultFormat = AudioFormat.MP3 }));
        Assert.True(store.Exists);
        Assert.Equal(AudioFormat.MP3, store.Load().DefaultFormat);
        Assert.True(store.Load().Version >= AudioStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-92-05
    [SkippableFact] public void AudioStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        var loaded = new AudioStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // R-92-07
    [SkippableFact] public void AudioStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        var loaded = new AudioStore(path).Load();
        Assert.False(loaded.MasterEnabled);
        Assert.Equal(0, loaded.Version);
    }

    // ---------- 5.2 Quick-action UI affordance ----------

    // R-92-08
    [SkippableFact] public void Audio_QuickActionButtonExists()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractQuickActionButton", "AudioQuickActionButton",
            "AudioExtractQuickAction", "AudioExtractButton", "AudioOnlyQuickActionButton");
    }

    // R-92-10
    [SkippableFact] public void Audio_ButtonInvokesAudioOnly()
    {
        var (svc, _) = NewService();
        var req = svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-quick-action", T0);
        Assert.NotNull(req);
        Assert.Equal("audio-quick-action", req!.Source);
        Assert.Equal(AudioFormat.M4A, req.Format);
        Assert.Equal(T0, req.AtUtc);
        var shipped = ShellSource("DownloadManager.cs") + ShellSource("MainWindow.xaml.cs") + AudioShellSources();
        Assert.Contains("AddDownloadAsync", shipped);
        Assert.Contains("DashVideoId", shipped);
        Assert.Contains("\"audio\"", shipped);
    }

    // R-92-11
    [SkippableFact] public void Audio_FormatSelectorExists()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractFormatSelector", "AudioFormatSelector",
            "AudioExtractFormatCombo", "AudioFormatCombo", "AudioExtractFormat");
    }

    // R-92-13 — SAFETY CORE
    [SkippableFact] public void Audio_NoAutomaticExtraction()
    {
        Assert.Contains("no automatic extraction", AudioFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(AudioMethods(), m => m.Name.Contains("AutoExtract", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("AutoInvoke", StringComparison.OrdinalIgnoreCase));
        var (svc, _) = NewService();
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.InvocationCount);
        var d = svc.RecordDefault("d1", "https://cdn.example.invalid/v.mp4", T0);
        Assert.Equal("default", d.Source);
        Assert.Equal(0, svc.InvocationCount); // no invocation happened
    }

    // R-92-14
    [SkippableFact] public void Audio_SelectionJournaled()
    {
        var (svc, journal) = NewService();
        var s = svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-format-selector", T0);
        Assert.Equal("selected", s.Status);
        var ev = journal.Query(kind: "audio.format_selected").First();
        Assert.Contains("format", ev.evidence_json);
        Assert.Contains("target_extension", ev.evidence_json);
        Assert.Contains("selection_source", ev.evidence_json);
        Assert.Equal("d1", ev.torrent_id);
    }

    // ---------- 5.3 Format selection and conversion (AD-92-02: UI-only) ----------

    // R-92-16
    [SkippableFact] public void Audio_DefaultFormatM4A()
    {
        Assert.Equal(AudioFormat.M4A, AudioExtractConfig.Default.DefaultFormat);
        Assert.Equal(AudioFacts.M4aExtension, AudioFacts.ExtensionFor(AudioFormat.M4A));
        var (svc, _) = NewService();
        var d = svc.RecordDefault("d1", "https://cdn.example.invalid/v.mp4", T0);
        Assert.Equal(AudioFormat.M4A, d.Format);
        Assert.Equal(".m4a", d.TargetExtension);
        Assert.Equal("default", d.Source);
    }

    // R-92-17 — REUSE assertion (no new converter)
    [SkippableFact] public void Audio_ConversionUsesFfmpeg()
    {
        var muxer = CoreEngineSource("DashMuxer.cs");
        Assert.Contains("CanExtractAudio", muxer);
        Assert.Contains("ExtractAudio", muxer);
        Assert.Contains("DashMuxer.ExtractAudio", CoreEngineSource("DashDownloader.cs"));
        Assert.Contains("DashMuxer.ExtractAudio", CoreEngineSource("HlsDownloader.cs"));
        Assert.All(AudioCoreSources(), src => Assert.DoesNotContain("Process.Start", src));
    }

    // R-92-19 — UI hint only: there is no engine AutoConvert flag to suppress.
    [SkippableFact] public void Audio_NoConversionIfDisabled()
    {
        Assert.DoesNotContain(typeof(AudioExtractConfig).GetProperties(),
            p => p.Name.Contains("AutoConvert", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(AudioMethods(), m => m.Name.Contains("AutoConvert", StringComparison.OrdinalIgnoreCase));
        // Production source mentions "no AutoConvert engine flag" in a comment;
        // assert no actual declaration, not the absence of the word.
        Assert.All(AudioCoreSources(), src =>
        {
            Assert.DoesNotContain("bool AutoConvert", src);
            Assert.DoesNotContain("AutoConvert {", src);
            Assert.DoesNotContain("AutoConvert=", src);
        });
        // A UI hint never suppresses the shipped conversion availability.
        var (svc, _) = NewService(Cfg(preferM4a: true), ffmpeg: true);
        Assert.Contains(AudioFormat.MP3, svc.AvailableFormats());
        Assert.NotNull(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-panel", T0));
    }

    // R-92-20 — REUSE assertion: quality preserved by the shipped path; no new logic.
    [SkippableFact] public void Audio_ConversionPreservesQuality()
    {
        var (svc, journal) = NewService();
        svc.RecordConversionCompleted("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, T0);
        var ev = journal.Query(kind: "audio.conversion_completed").First();
        Assert.Contains("DashMuxer.ExtractAudio", ev.evidence_json);
        Assert.Contains("new_converter\":false", ev.evidence_json);
        Assert.All(AudioCoreSources(), src =>
        {
            Assert.DoesNotContain("bitrate", src, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("quality", src, StringComparison.OrdinalIgnoreCase);
        });
    }

    // ---------- 5.4 Integration with existing path ----------

    // R-92-22 — REUSE assertion
    [SkippableFact] public void Audio_ReusesDashMuxer()
    {
        var muxer = CoreEngineSource("DashMuxer.cs");
        Assert.Contains("CanExtractAudio", muxer);
        Assert.Contains("ExtractAudio", muxer);
        var (svc, journal) = NewService();
        svc.RecordConversionCompleted("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, T0);
        Assert.Contains("DashMuxer.ExtractAudio", journal.Query(kind: "audio.conversion_completed").First().evidence_json);
    }

    // R-92-23 — REUSE assertion
    [SkippableFact] public void Audio_ReusesHlsDownloader()
    {
        var hls = CoreEngineSource("HlsDownloader.cs");
        Assert.Contains("ExtractAudio", hls);
        Assert.Contains("audioOnly", hls);
    }

    // R-92-24 / R-92-47 — SAFETY CORE (SHARED frozen method name).
    // R-92-24 is an integration pin and R-92-47 a unit pin; both freeze
    // Audio_NoNewMuxerProbe. ONE method covers both (0.91 R-91-30/R-91-51
    // precedent, disclosed not deleted).
    [SkippableFact] public void Audio_NoNewMuxerProbe()
    {
        Assert.Contains("no new muxer, probe", AudioFacts.HonestLimitsDisclosure);
        Assert.All(AudioCoreSources(), src =>
        {
            Assert.DoesNotContain("Process.Start", src);
            Assert.DoesNotContain("new Process", src);
            Assert.DoesNotContain("new DashMuxer", src);
        });
    }

    // R-92-25
    [SkippableFact] public void Audio_PerDownloadState()
    {
        var (svc, _) = NewService();
        svc.RecordSelection("d1", "https://cdn.example.invalid/a.mp4", AudioFormat.MP3, "audio-panel", T0);
        svc.RecordSelection("d2", "https://cdn.example.invalid/b.mp4", AudioFormat.M4A, "audio-panel", T0);
        Assert.Equal(".mp3", svc.SelectionFor("d1")!.TargetExtension);
        Assert.Equal(".m4a", svc.SelectionFor("d2")!.TargetExtension);
        Assert.Equal(2, svc.SelectionCount);
        Assert.Null(svc.SelectionFor("d3"));
    }

    // ---------- 5.5 DRM and unsupported formats ----------

    // R-92-26 — SAFETY CORE
    [SkippableFact] public void Audio_DRMCannotExtract()
    {
        var (svc, journal) = NewService();
        var s = svc.RecordDrmRefused("d1", "https://cdn.example.invalid/drm.mp4", T0);
        Assert.Equal("drm_refused", s.Status);
        var ev = journal.Query(kind: "audio.drm_refused").First();
        Assert.Contains("DRM-protected stream (not supported)", ev.evidence_json);
        Assert.Contains("bypass_attempted\":false", ev.evidence_json);
        Assert.Contains("DRM-protected stream (not supported)", ShellSource("DownloadManager.cs"));
    }

    // R-92-28 — SAFETY CORE
    [SkippableFact] public void Audio_NoDRMBypass()
    {
        Assert.Contains("no bypass is attempted", AudioFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(AudioMethods(), m => m.Name.Contains("Bypass", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- 5.6 Production wiring & lifecycle ----------

    // R-92-29
    [SkippableFact] public void Audio_ProductionCompositionRootWired()
    {
        Assert.Contains("AudioExtract", ShellSource("SettingsService.cs"));
        var app = ShellSource("App.xaml.cs");
        Assert.Contains("--smoke-audio-", app);
        Assert.Contains("--test-mode", app);
    }

    // R-92-31 — SAFETY CORE
    [SkippableFact] public void Audio_MasterOffInert()
    {
        var (svc, _) = NewService(Cfg(master: false));
        Assert.Null(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0));
        Assert.Equal(0, svc.InvocationCount);
        var s = svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0);
        Assert.Equal("rejected", s.Status);
        Assert.Equal("rejected", s.Source);
    }

    // R-92-32
    [SkippableFact] public void Audio_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        var hits = 0;
        svc.AudioExtractRequested += (_, _) => hits++;
        Assert.NotNull(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0));
        Assert.Equal(1, hits);
        svc.Dispose();
        Assert.Null(svc.Invoke("d2", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0));
        Assert.Equal(1, hits); // no publication after dispose
        var wired = AudioShellSources() + ShellSource("MainWindow.xaml.cs") + ShellSource("SettingsService.cs");
        Assert.Contains("-=", wired);
    }

    // ---------- 5.7 UI ----------

    // R-92-34
    [SkippableFact] public void AudioPanel_QuickActionButton()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractQuickActionButton", "AudioQuickActionButton",
            "AudioExtractQuickAction", "AudioExtractButton");
    }

    // R-92-35
    [SkippableFact] public void AudioPanel_FormatSelector()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractFormatSelector", "AudioFormatSelector",
            "AudioExtractFormatCombo", "AudioFormatCombo", "AudioExtractFormat");
    }

    // R-92-37
    [SkippableFact] public void AudioPanel_HonestLimits()
    {
        var xaml = AudioPanelXaml();
        AssertHasId(xaml, "AudioExtractHonestLimits", "AudioHonestLimits",
            "AudioExtractLimitsText", "AudioExtractLimits", "AudioHonestLimitsText");
        var d = AudioFacts.HonestLimitsDisclosure;
        Assert.Contains("no new muxer, probe", d);
        Assert.Contains("DRM-protected streams cannot be extracted", d);
        Assert.Contains("no automatic extraction", d);
    }

    // R-92-38
    [SkippableFact] public void AudioPanel_MasterToggle()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractMasterToggle", "AudioMasterToggle",
            "AudioExtractMasterEnabledCheck", "AudioMasterEnabledCheck", "AudioExtractMaster");
    }

    // ---------- 5.8 Doctor / journal / redaction / guards ----------

    // R-92-40
    [SkippableFact] public void Audio_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(AudioDoctor.Cases.Count >= 5);
        foreach (var c in AudioDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id));
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.False(string.IsNullOrWhiteSpace(c.Summary));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-92-41
    [SkippableFact] public void Audio_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-panel", T0);
        var ev = journal.Query(kind: "audio.extraction_invoked").First();
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Equal("user", ev.actor);
        Assert.Equal("d1", ev.torrent_id);
        Assert.Contains("format", ev.evidence_json);
        Assert.Contains("target_extension", ev.evidence_json);
        Assert.Contains("invocation_source", ev.evidence_json);
    }

    // R-92-43 — no secret literal appears in this test source; values are
    // generated at runtime and asserted absent from the redacted output.
    [SkippableFact] public void Audio_JournalRedactionZeroHits()
    {
        var secret = "pk_" + Guid.NewGuid().ToString("N");
        var hostile = "https://user:" + secret + "@cdn.example.invalid/announce/" + secret
            + "?passkey=" + secret + "&rpc-secret=" + secret + "&auth=" + secret;
        var red = JournalRedactor.Redact(hostile);
        Assert.DoesNotContain(secret, red, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", red);
        var ev = JournalEvent.Create("audio.extraction_invoked",
            evidence: new { format = "M4A", passkey = secret, token = secret });
        var evRed = JournalRedactor.RedactEvidenceJson(ev.evidence_json);
        Assert.DoesNotContain(secret, evRed, StringComparison.OrdinalIgnoreCase);
    }

    // R-92-44 — AT-01 golden maps byte-equal (carried standing invariant).
    [SkippableFact] public void Audio_Guards_At01GoldenMapsByteEqual()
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

    // R-92-46 — no new hold reasons, no lane mutation.
    [SkippableFact] public void Audio_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(AudioFacts).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.AudioExtract"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-92-48 — no new polling loop; no Timer in the new AudioExtract files.
    [SkippableFact] public void Audio_NoNewPollingLoop()
    {
        Assert.DoesNotContain(AudioMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        foreach (var src in AudioCoreSources().Concat(new[] { AudioShellSources() }))
        {
            Assert.DoesNotContain("new Timer", src);
            Assert.DoesNotContain("DispatcherTimer", src);
        }
    }

    // R-92-49 — default behavior unchanged when the quick-action is not invoked.
    [SkippableFact] public void Audio_DefaultBehaviorUnchanged()
    {
        var (svc, journal) = NewService();
        var d = svc.RecordDefault("d1", "https://cdn.example.invalid/v.mp4", T0);
        Assert.Equal("default", d.Source);
        Assert.Equal(".m4a", d.TargetExtension);
        Assert.Null(svc.LastRequest);
        Assert.Equal(0, svc.InvocationCount);
        Assert.Empty(journal.Query(kind: "audio.extraction_invoked"));
    }

    // R-92-50 — SAFETY CORE: never claim a DRM bypass.
    [SkippableFact] public void Audio_NoDRMBypassClaim()
    {
        var d = AudioFacts.HonestLimitsDisclosure;
        Assert.Contains("DRM-protected streams cannot be extracted", d);
        Assert.Contains("no bypass is attempted", d);
        Assert.DoesNotContain("can bypass", d, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bypass DRM", d, StringComparison.OrdinalIgnoreCase);
    }
}
