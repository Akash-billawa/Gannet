using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.VariantPicker;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.VariantPicker;

// TASK 0.91 (F13, §5): the 14 FROZEN integration pins —
// {07,10,13,16,19,22,25,28,31,34,37,40,43,46}. Wiring pins (33/36/37) assert
// shipped sources; DP-07 proves shipped-root UI integration at runtime.
public sealed class Task091IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task091IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pick091-int-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static PickerConfig Cfg(bool master = true, bool show = true)
        => new(1, master, show, DefaultSelectionMode.First, DefaultSelectionMode.None, false);

    private static VariantEnumeration Enum(StreamKind kind = StreamKind.Dash)
        => new(kind,
            new[] { new VariantTrack("a1", "audio", "", "", "128 kbps", true),
                    new VariantTrack("a2", "audio", "", "", "64 kbps", false) },
            new[] { new VariantTrack("t1", "subtitle", "en", "English", "", false) },
            true, "parsed");

    private (PickerService svc, TorrentJournal journal) NewService(PickerConfig? config = null)
    {
        var journal = new TorrentJournal(NewPath(".db"));
        return (new PickerService(config ?? Cfg(), () => T0, journal), journal);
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

    private static DashManifest Dash()
        => new(new Uri("https://x/m.mpd"), TimeSpan.FromMinutes(1),
            Array.Empty<DashRepresentation>(),
            new[] { new DashRepresentation("a1", 128000, "mp4a", 0, 0, "audio/mp4", null,
                Array.Empty<DashSegment>(), false, true, "", "") },
            new[] { new DashRepresentation("t1", 1000, "", 0, 0, "text/vtt", null,
                Array.Empty<DashSegment>(), false, false, "en", "English") });

    // R-91-07
    [SkippableFact] public void PickerStore_NewerVersionInert()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, JsonSerializer.Serialize(Cfg() with { Version = 99 }));
        Assert.False(new PickerStore(path).Load().MasterEnabled);
    }

    // R-91-10
    [SkippableFact] public void Picker_DashSubtitleAdaptationSets()
    {
        var e = VariantMetadataHelper.EnumerateDash(Dash());
        Assert.Single(e.Subtitles);
        Assert.Equal("en", e.Subtitles[0].Language);
        Assert.Equal("English", e.Subtitles[0].Label);
    }

    // R-91-13
    [SkippableFact] public void Picker_HlsPlaylistParsed()
    {
        var text = "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud\",URI=\"a.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=1000000\nv.m3u8\n";
        var e = VariantMetadataHelper.EnumerateHls(text, new Uri("https://x/m.m3u8"));
        Assert.Equal(StreamKind.Hls, e.Kind);
        Assert.True(e.ParseSucceeded);
    }

    // R-91-16
    [SkippableFact] public void Picker_HlsVariantsEnumerated()
    {
        var text = "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud1\",URI=\"a1.m3u8\",DEFAULT=YES\n" +
                   "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud2\",URI=\"a2.m3u8\"\n" +
                   "#EXT-X-STREAM-INF:BANDWIDTH=1000000\nv.m3u8\n";
        var e = VariantMetadataHelper.EnumerateHls(text, new Uri("https://x/m.m3u8"));
        Assert.Equal(2, e.Audio.Count);
        Assert.True(e.Audio[0].IsDefault);
        Assert.All(e.Audio, a => Assert.Equal("", a.Language)); // AD-91-01: not claimed
    }

    // R-91-19 — SAFETY CORE
    [SkippableFact] public void Picker_UserInitiatedOnly()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", Enum());
        Assert.Equal("rejected", svc.RecordSelection("d1", "a1", null, "system", T0).Source);
        Assert.Equal("rejected", svc.RecordSelection("d1", "a1", null, "auto", T0).Source);
        var ok = svc.RecordSelection("d1", "a1", null, "picker", T0);
        Assert.Equal("picker", ok.Source);
        Assert.Equal(1, svc.SelectionCount);
        Assert.False(svc.IsUserInitiated("auto"));
    }

    // R-91-22 — SAFETY CORE
    [SkippableFact] public void Picker_NoAutomaticSelection()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", Enum());
        Assert.Null(svc.LastSelection); // showing the picker selects nothing
        Assert.Equal(0, svc.SelectionCount);
        Assert.Contains("Variant selection is user-initiated", PickerFacts.HonestLimitsDisclosure);
    }

    // R-91-25
    [SkippableFact] public void Picker_NoSelectionExistingBehavior()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", Enum());
        var s = svc.RecordNoInteraction("d1", T0);
        Assert.Equal("default", s.Source);
        Assert.Null(s.AudioId);
        Assert.Null(s.TextId);
    }

    // R-91-28
    [SkippableFact] public void Picker_AudioExtractionToggle()
    {
        var c = Cfg() with { EnableAudioExtraction = true };
        Assert.True(c.EnableAudioExtraction);
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("audioOnly", dm);
    }

    // R-91-31
    [SkippableFact] public void Picker_AudioSelectionDrivesDownload()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", Enum());
        var s = svc.RecordSelection("d1", "a1", null, "picker", T0);
        Assert.Equal("a1", s.AudioId);
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("DashAudioId", dm);
    }

    // R-91-34
    [SkippableFact] public void Picker_MasterOffInert()
    {
        var (svc, journal) = NewService(Cfg(master: false));
        Assert.Null(svc.OnDownloadStart("d1", Enum()));
        Assert.Equal("rejected", svc.RecordSelection("d1", "a1", null, "picker", T0).Source);
        Assert.Empty(journal.Query(kind: "picker.shown"));
    }

    // R-91-37
    [SkippableFact] public void PickerPanel_DialogShown()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerDialog\"", xaml);
    }

    // R-91-40
    [SkippableFact] public void PickerPanel_SelectionDisplay()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerSelectionDisplay\"", xaml);
    }

    // R-91-43
    [SkippableFact] public void PickerPanel_At13NewIdsOnly()
    {
        var legend = ReadRepoFile("docs", "engineering", "FEATURE-ID-LEGEND.md");
        Assert.Contains("no rebind", legend, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PANEL-VARIANT-PICKER", legend);
        Assert.Contains("F13", legend);
    }

    // R-91-46
    [SkippableFact] public void Picker_JournalChangeOnlyNoFlood()
    {
        var (svc, journal) = NewService();
        svc.OnDownloadStart("d1", Enum());
        svc.RecordSelection("d1", "a1", null, "picker", T0);
        svc.RecordSelection("d1", "a1", null, "picker", T0);
        Assert.Single(journal.Query(kind: "picker.variant_selected"));
        Assert.Equal(1, svc.SelectionCount); // duplicate selection is a no-op
    }
}
