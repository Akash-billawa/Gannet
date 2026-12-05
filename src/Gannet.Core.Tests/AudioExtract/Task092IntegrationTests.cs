using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.AudioExtract;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.AudioExtract;

// TASK 0.92 (F14, §5): the 14 FROZEN integration pins —
// {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. R-92-24 shares the frozen
// method name Audio_NoNewMuxerProbe with unit pin R-92-47; per the frozen spec
// (and the 0.91 R-91-30/R-91-51 precedent) ONE method covers both, and it lives
// in Task092AudioExtractTests.cs. Hence 13 [Fact] methods here; all 14 pins
// are covered. Source-level pins read shipped repo files from disk.
public sealed class Task092IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task092IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "audio092-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static AudioExtractConfig Cfg(bool master = true, AudioFormat fmt = AudioFormat.M4A)
        => new(1, master, fmt, true);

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
    private static string CoreEngineSource(string name) => ReadRepoFile("src", "Gannet.Core", "Engine", name);
    private static string ShellSource(string name) => ReadRepoFile("src", "Gannet.Shell", name);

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

    // R-92-06
    [SkippableFact] public void Audio_InvalidConfigInertNotClamped()
    {
        var (svc, _) = NewService(Cfg() with { Version = 0 });
        Assert.False(svc.Config.IsValid); // never silently clamped
        Assert.Null(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0));
        Assert.Equal(0, svc.InvocationCount);
    }

    // R-92-09
    [SkippableFact] public void Audio_ContextMenuEntryExists()
    {
        var mw = ShellSource("MainWindow.xaml");
        Assert.Contains("PANEL-AUDIO-EXTRACT-MENU", mw);
        var shell = mw + ShellSource("MainWindow.xaml.cs") + AudioShellSources();
        Assert.Contains("Extract Audio", shell, StringComparison.OrdinalIgnoreCase);
    }

    // R-92-12 — SAFETY CORE
    [SkippableFact] public void Audio_FormatUserInitiated()
    {
        var (svc, _) = NewService();
        Assert.True(svc.IsUserInitiated("audio-panel"));
        Assert.False(svc.IsUserInitiated("system"));
        Assert.False(svc.IsUserInitiated("auto"));
        Assert.False(svc.IsUserInitiated("  "));
        Assert.Null(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "system", T0));
        Assert.Null(svc.Invoke("d2", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "auto", T0));
        Assert.Null(svc.Invoke("d3", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "", T0));
        var req = svc.Invoke("d4", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-format-selector", T0);
        Assert.NotNull(req);
        Assert.Equal(1, svc.InvocationCount);
    }

    // R-92-15
    [SkippableFact] public void Audio_SupportedFormats()
    {
        Assert.Equal(".m4a", AudioFacts.M4aExtension);
        Assert.Equal(".mp3", AudioFacts.Mp3Extension);
        Assert.Equal(".m4a", AudioFacts.ExtensionFor(AudioFormat.M4A));
        Assert.Equal(".mp3", AudioFacts.ExtensionFor(AudioFormat.MP3));
        var (svc, _) = NewService(ffmpeg: true);
        Assert.Equal(new[] { AudioFormat.M4A, AudioFormat.MP3 }, svc.AvailableFormats());
        Assert.True(svc.IsFormatAvailable(AudioFormat.MP3));
    }

    // R-92-18 — UI gating only; the shipped conversion is never disabled.
    [SkippableFact] public void Audio_NoConversionIfFfmpegUnavailable()
    {
        var (svc, _) = NewService(ffmpeg: false);
        Assert.Equal(new[] { AudioFormat.M4A }, svc.AvailableFormats());
        Assert.False(svc.IsFormatAvailable(AudioFormat.MP3));
        Assert.Null(svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-panel", T0));
        var s = svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-panel", T0);
        Assert.Equal("unavailable-format", s.Status);
        var d = AudioFacts.HonestLimitsDisclosure;
        Assert.Contains("if ffmpeg is unavailable", d);
        Assert.Contains("m4a bytes to a .mp3-named target", d);
        Assert.Contains(".mp3 is not offered", d);
    }

    // R-92-21 — REUSE assertion
    [SkippableFact] public void Audio_ReusesDashDownloader()
    {
        var dash = CoreEngineSource("DashDownloader.cs");
        Assert.Contains("AudioExtension", dash);
        Assert.Contains("ExtractAudio", dash);
        var dm = ShellSource("DownloadManager.cs");
        // PrepareAsync(..., audioOnly: ...) — assert the reuse call and the
        // audioOnly argument (whitespace-tolerant across the multi-line call).
        Assert.Contains("PrepareAsync", dm);
        Assert.Contains("audioOnly", dm);
    }

    // R-92-27 — honest limits for unsupported formats.
    [SkippableFact] public void Audio_UnsupportedFormatsDisclosed()
    {
        var d = AudioFacts.HonestLimitsDisclosure;
        Assert.Contains("no new muxer, probe", d);
        Assert.Contains("DRM-protected streams cannot be extracted", d);
        Assert.Contains("m4a bytes to a .mp3-named target", d);
        Assert.Contains(".mp3 is not offered", d);
        Assert.Contains("no automatic extraction", d);
        Assert.Contains("No mid-download switching", d);
    }

    // R-92-30
    [SkippableFact] public void Audio_SubscribesToUserInvocation()
    {
        var (svc, journal) = NewService();
        AudioExtractRequest? seen = null;
        svc.AudioExtractRequested += (_, r) => seen = r;
        var req = svc.Invoke("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0);
        Assert.Same(req, seen);
        Assert.NotNull(journal.Query(kind: "audio.extraction_invoked").FirstOrDefault());
        var wired = AudioShellSources() + ShellSource("SettingsService.cs") + ShellSource("MainWindow.xaml.cs");
        Assert.Contains("AudioExtractRequested", wired);
        Assert.Contains("+=", wired);
    }

    // R-92-33 — drives the shipped pipeline, no new download path.
    [SkippableFact] public void Audio_DrivesExistingPipeline()
    {
        var (svc, _) = NewService();
        var s = svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.MP3, "audio-panel", T0);
        Assert.Equal(".mp3", s.TargetExtension);
        var dm = ShellSource("DownloadManager.cs");
        Assert.Contains("DashVideoId", dm);
        Assert.Contains("DashAudioId", dm);
        Assert.Contains(".mp3", dm);
        var wired = AudioShellSources() + ShellSource("MainWindow.xaml.cs");
        Assert.Contains("AddDownloadAsync", wired);
    }

    // R-92-36
    [SkippableFact] public void AudioPanel_StatusDisplay()
    {
        AssertHasId(AudioPanelXaml(), "AudioExtractStatusDisplay", "AudioStatusDisplay",
            "AudioExtractStatusText", "AudioStatusText", "AudioExtractStatus");
    }

    // R-92-39 — AT-13: new ids only; no rebinding.
    [SkippableFact] public void AudioPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-AUDIO-EXTRACT", legend);
        Assert.Contains("F14", legend);
        AssertHasId(AudioPanelXaml(), "AudioExtractDialog", "AudioExtractPanel");
    }

    // R-92-42
    [SkippableFact] public void Audio_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0);
        svc.RecordSelection("d1", "https://cdn.example.invalid/v.mp4", AudioFormat.M4A, "audio-panel", T0);
        Assert.Single(journal.Query(kind: "audio.format_selected"));
        Assert.Equal(1, svc.SelectionCount);
        // Debounced config: no publish before the window, one trailing settle.
        svc.SetConfig(Cfg() with { DefaultFormat = AudioFormat.MP3 }, T0);
        Assert.False(svc.Settle(T0.AddMilliseconds(AudioExtractService.ConfigDebounceMs - 1)));
        Assert.True(svc.Settle(T0.AddMilliseconds(AudioExtractService.ConfigDebounceMs)));
        Assert.False(svc.Settle(T0.AddMilliseconds(AudioExtractService.ConfigDebounceMs * 2)));
    }

    // R-92-45 — preserve AT-01 factory mem + exact hint.
    [SkippableFact] public void Audio_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }
}
