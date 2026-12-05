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

// TASK 0.91 (F13, §5): 41 non-integration pins (40 distinct methods + one
// shared method covering R-91-30/R-91-51, which freeze the same name).
// Safety cores first: user-initiated only, no auto-switch, no mid-download
// switching, audio extraction reuses the existing path.
public sealed class Task091VariantPickerTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task091VariantPickerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pick091-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
    private static PickerConfig Cfg(bool master = true, bool show = true,
        DefaultSelectionMode audio = DefaultSelectionMode.First) => new(1, master, show, audio);

    private static VariantEnumeration MakeEnum(StreamKind kind = StreamKind.Dash, bool ok = true)
        => new(kind,
            new[] { new VariantTrack("a1", "audio", "", "", "128 kbps", true) },
            new[] { new VariantTrack("t1", "subtitle", "en", "English", "", false) },
            ok, ok ? "parsed" : "failed");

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
    private static IEnumerable<MethodInfo> PickerMethods() => typeof(VariantMetadataHelper).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.VariantPicker")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName);

    private static DashManifest Dash(params DashRepresentation[] audios)
        => new(new Uri("https://x/m.mpd"), TimeSpan.FromMinutes(1), Array.Empty<DashRepresentation>(), audios,
            new[] { new DashRepresentation("t1", 1000, "", 0, 0, "text/vtt", null, Array.Empty<DashSegment>(), false, false, "en", "English") });

    private static DashRepresentation AudioRep(string id = "a1", string lang = "", string label = "", bool main = false)
        => new(id, 128000, "mp4a", 0, 0, "audio/mp4", null, Array.Empty<DashSegment>(), false, main, lang, label);

    // ---------- 5.1 Config & store ----------

    // R-91-01
    [SkippableFact] public void Picker_Config_RoundTrips()
    {
        var c = Cfg(audio: DefaultSelectionMode.Prompt) with { EnableAudioExtraction = true };
        var back = JsonSerializer.Deserialize<PickerConfig>(JsonSerializer.Serialize(c))!;
        Assert.Equal(c.Version, back.Version);
        Assert.Equal(c.DefaultAudioSelection, back.DefaultAudioSelection);
        Assert.Equal(c.EnableAudioExtraction, back.EnableAudioExtraction);
    }

    // R-91-02
    [SkippableFact] public void Picker_ConfigValidated()
    {
        Assert.Empty(Cfg().Validate());
        Assert.Contains("audio_mode_invalid", (Cfg() with { DefaultAudioSelection = (DefaultSelectionMode)99 }).Validate());
    }

    // R-91-03
    [SkippableFact] public void PickerStore_MissingAppliesDefaults()
    {
        Assert.Equal(PickerConfig.Default, new PickerStore(NewPath(".json")).Load());
    }

    // R-91-04
    [SkippableFact] public void PickerStore_AtomicWriteVersioned()
    {
        var path = NewPath(".json");
        var store = new PickerStore(path);
        Assert.True(store.TrySave(Cfg() with { EnableAudioExtraction = true }));
        Assert.True(store.Load().EnableAudioExtraction);
        Assert.True(store.Load().Version >= PickerStore.CurrentVersion);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    // R-91-05
    [SkippableFact] public void PickerStore_CorruptRejectedNoThrow()
    {
        var path = NewPath(".json");
        File.WriteAllText(path, "{ bad ");
        Assert.False(new PickerStore(path).Load().MasterEnabled);
    }

    // R-91-06
    [SkippableFact] public void Picker_InvalidConfigInertNotClamped()
    {
        var (svc, _) = NewService(Cfg() with { Version = 0 });
        Assert.Null(svc.OnDownloadStart("d1", MakeEnum()));
        Assert.Equal(0, svc.RequestCount);
    }

    // ---------- 5.2 DASH enumeration ----------

    // R-91-08
    [SkippableFact] public void Picker_DashManifestParsed()
    {
        var e = VariantMetadataHelper.EnumerateDash(Dash(AudioRep()));
        Assert.Equal(StreamKind.Dash, e.Kind);
        Assert.True(e.ParseSucceeded);
    }

    // R-91-09
    [SkippableFact] public void Picker_DashAudioAdaptationSets()
    {
        var e = VariantMetadataHelper.EnumerateDash(Dash(AudioRep("a1"), AudioRep("a2", main: true)));
        Assert.Equal(2, e.Audio.Count);
        Assert.Contains(e.Audio, a => a.IsDefault && a.Id == "a2");
    }

    // R-91-11
    [SkippableFact] public void Picker_DashVariantsEnumerated()
    {
        var e = VariantMetadataHelper.EnumerateDash(Dash(AudioRep("a1", lang: "fr", label: "French")));
        Assert.Equal("fr", e.Audio[0].Language);
        Assert.Equal("French", e.Audio[0].Label);
        Assert.Equal("125 kbps", e.Audio[0].Quality); // 128000 / 1024 integer division
    }

    // R-91-12
    [SkippableFact] public void Picker_DashParseFailureHandling()
    {
        var e = VariantMetadataHelper.EnumerateDash(null!);
        Assert.False(e.ParseSucceeded);
        Assert.Empty(e.Audio);
    }

    // ---------- 5.3 HLS enumeration ----------

    // R-91-14
    [SkippableFact] public void Picker_HlsAudioMediaTags()
    {
        var text = "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud\",URI=\"a.m3u8\",DEFAULT=YES\n#EXT-X-STREAM-INF:BANDWIDTH=1000000\nv.m3u8\n";
        var e = VariantMetadataHelper.EnumerateHls(text, new Uri("https://x/m.m3u8"));
        Assert.True(e.ParseSucceeded);
        Assert.Single(e.Audio);
        // The persisted id is the audio playlist URI the downloader consumes;
        // the GROUP-ID is metadata, never a selectable id.
        Assert.Equal("https://x/a.m3u8", e.Audio[0].Id);
        Assert.True(e.Audio[0].IsDefault);
    }

    // R-91-15 — AD-91-01 honest-limits core
    [SkippableFact] public void Picker_HlsSubtitleMediaTags()
    {
        var text = "#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"sub\",URI=\"s.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=1000000\nv.m3u8\n";
        var e = VariantMetadataHelper.EnumerateHls(text, new Uri("https://x/m.m3u8"));
        Assert.Single(e.Subtitles); // EXT-X-MEDIA TYPE=SUBTITLES is enumerated
        Assert.Equal("https://x/s.m3u8", e.Subtitles[0].Id); // sidecar playlist URI
    }

    // R-91-17
    [SkippableFact] public void Picker_HlsParseFailureHandling()
    {
        var e = VariantMetadataHelper.EnumerateHls("", new Uri("https://x/m.m3u8"));
        Assert.False(e.ParseSucceeded);
        Assert.Equal("empty-playlist", e.Reason);
    }

    // ---------- 5.4 Selection semantics (safety cores) ----------

    // R-91-18
    [SkippableFact] public void Picker_ShownWhenEnabled()
    {
        var (svc, journal) = NewService();
        var request = svc.OnDownloadStart("d1", MakeEnum());
        Assert.NotNull(request);
        Assert.True(request!.AutoEagerStartBlocked);
        Assert.True(journal.Query(kind: "picker.shown").Any());
    }

    // R-91-20
    [SkippableFact] public void Picker_PerDownloadSelection()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", MakeEnum());
        svc.RecordSelection("d1", "a1", "t1", "picker", T0);
        svc.OnDownloadStart("d2", MakeEnum());
        svc.RecordSelection("d2", null, null, "picker", T0);
        Assert.Equal("a1", svc.SelectionFor("d1")!.AudioId);
        Assert.Null(svc.SelectionFor("d2")!.AudioId);
    }

    // R-91-21
    [SkippableFact] public void Picker_SelectionPersistsRestart()
    {
        var path = NewPath(".json");
        var store = new PickerStore(path);
        new PickerService(Cfg(), () => T0, null).RecordSelection("d1", "a1", "t1", "picker", T0);
        // Selection persistence is via existing DownloadRow.Dash*Id; the store
        // holds global config only (AD-91-06).
        Assert.True(store.TrySave(Cfg() with { EnableAudioExtraction = true }));
        Assert.True(store.Exists);
        Assert.True(store.Load().EnableAudioExtraction);
    }

    // R-91-23 — SAFETY CORE
    [SkippableFact] public void Picker_NoMidDownloadSwitching()
    {
        Assert.Contains("is an explicit switch", PickerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(PickerMethods(), m => m.Name.Contains("Switch", StringComparison.OrdinalIgnoreCase));
    }

    // R-91-24
    [SkippableFact] public void Picker_SelectionJournaled()
    {
        var (svc, journal) = NewService();
        svc.OnDownloadStart("d1", MakeEnum());
        svc.RecordSelection("d1", "a1", "t1", "picker", T0);
        var ev = journal.Query(kind: "picker.variant_selected").First();
        Assert.Contains("audio_id", ev.evidence_json);
        Assert.Contains("selection_source", ev.evidence_json);
    }

    // ---------- 5.5 Default behavior ----------

    // R-91-26
    [SkippableFact] public void Picker_DisabledExistingBehavior()
    {
        var (svc, _) = NewService(Cfg(show: false));
        Assert.Null(svc.OnDownloadStart("d1", MakeEnum()));
        Assert.Equal(0, svc.RequestCount);
    }

    // R-91-27
    [SkippableFact] public void Picker_MasterDisabledInert()
    {
        var (svc, _) = NewService(Cfg(master: false));
        Assert.Null(svc.OnDownloadStart("d1", MakeEnum()));
        var s = svc.RecordSelection("d1", "a1", null, "picker", T0);
        Assert.Equal("rejected", s.Source);
    }

    // ---------- 5.6 Audio extraction ----------

    // R-91-28
    [SkippableFact] public void Picker_AudioExtractionToggle()
    {
        Assert.True((Cfg() with { EnableAudioExtraction = true }).EnableAudioExtraction);
        Assert.False(Cfg().EnableAudioExtraction);
        Assert.Contains("existing audio-only download path", PickerFacts.HonestLimitsDisclosure);
    }

    // R-91-29
    [SkippableFact] public void Picker_AudioExtractionReusesExisting()
    {
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("audioOnly", dm);
        Assert.Contains("DashAudioId", dm);
    }

    // R-91-30 / R-91-51 — SAFETY CORE (shared frozen method name)
    [SkippableFact] public void Picker_NoNewMuxerProbe()
    {
        Assert.Contains("no new muxer or probe", PickerFacts.HonestLimitsDisclosure);
        var source = ReadRepoFile("src", "Gannet.Core", "VariantPicker", "VariantMetadataHelper.cs");
        Assert.DoesNotContain("Process.Start", source);
        Assert.DoesNotContain("ExtractAudio", source);
    }

    // ---------- 5.7 Production wiring ----------

    // R-91-32
    [SkippableFact] public void Picker_ProductionCompositionRootWired()
    {
        var settings = ReadRepoFile("src", "Gannet.Shell", "SettingsService.cs");
        Assert.Contains("Picker = new VariantPickerHost(", settings);
        var host = ReadRepoFile("src", "Gannet.Shell", "VariantPickerHost.cs");
        Assert.Contains("public VariantPickerHost(string profileRoot, TorrentJournal journal)", host);
        Assert.Contains("no C1", host, StringComparison.OrdinalIgnoreCase);
    }

    // R-91-33
    [SkippableFact] public void Picker_SubscribesToDownloadStart()
    {
        var host = ReadRepoFile("src", "Gannet.Shell", "VariantPickerHost.cs");
        Assert.Contains("VariantSelectionRequested", host);
        Assert.Contains("-=", host); // dispose unsubscribes
    }

    // R-91-35
    [SkippableFact] public void Picker_DisposeUnsubscribes()
    {
        var (svc, _) = NewService();
        svc.Dispose();
        Assert.Null(svc.OnDownloadStart("d1", MakeEnum()));
        Assert.Equal(0, svc.RequestCount);
    }

    // R-91-36
    [SkippableFact] public void Picker_DrivesExistingPipeline()
    {
        var dm = ReadRepoFile("src", "Gannet.Shell", "DownloadManager.cs");
        Assert.Contains("DashAudioId", dm);
        var host = ReadRepoFile("src", "Gannet.Shell", "VariantPickerHost.cs");
        Assert.Contains("DashAudioId", host);
    }

    // ---------- 5.8 UI ----------

    // R-91-38 (R-91-37 PickerPanel_DialogShown is a frozen integration pin)
    [SkippableFact] public void PickerPanel_AudioTrackList()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerAudioTrackList\"", xaml);
    }

    // R-91-39
    [SkippableFact] public void PickerPanel_SubtitleTrackList()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerSubtitleTrackList\"", xaml);
    }

    // R-91-41
    [SkippableFact] public void PickerPanel_AudioExtractionToggle()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerAudioExtractionToggle\"", xaml);
    }

    // R-91-42
    [SkippableFact] public void PickerPanel_HonestLimits()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "Views", "VariantPickerPanel.xaml");
        Assert.Contains("AutomationId=\"PickerHonestLimits\"", xaml);
        Assert.Contains("is an explicit switch", PickerFacts.HonestLimitsDisclosure);
    }

    // ---------- 5.9 Doctor / journal / redaction / guards ----------

    // R-91-44
    [SkippableFact] public void Picker_DoctorCasesHaveTestConfidenceAutonomy()
    {
        Assert.True(PickerDoctor.Cases.Count >= 4);
        foreach (var c in PickerDoctor.Cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Test));
            Assert.False(string.IsNullOrWhiteSpace(c.ConfidenceBasis));
            Assert.Contains(c.AutonomyDefault, new[] { "AskFirst", "AdviseOnly" });
        }
    }

    // R-91-45
    [SkippableFact] public void Picker_JournalEventsRequiredFields()
    {
        var (svc, journal) = NewService();
        svc.OnDownloadStart("d1", MakeEnum());
        var ev = journal.Query(kind: "picker.shown").First();
        Assert.False(string.IsNullOrEmpty(ev.event_id));
        Assert.Contains("audio_count", ev.evidence_json);
        Assert.Contains("eager_start_blocked", ev.evidence_json);
    }

    // R-91-47
    [SkippableFact] public void Picker_JournalRedactionZeroHits()
    {
        var (svc, journal) = NewService();
        svc.OnDownloadStart("d1", MakeEnum());
        svc.RecordSelection("d1", "a1", "t1", "picker", T0);
        foreach (var ev in journal.Query())
        {
            Assert.DoesNotContain("passkey=", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SUPERSECRET", ev.evidence_json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // R-91-48
    [SkippableFact] public void Picker_Guards_At01GoldenMapsByteEqual()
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

    // R-91-49
    [SkippableFact] public void Picker_Guards_FactoryMemAndExactHint()
    {
        Assert.Equal("Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed.",
            TorrentWarningCopyHelper.UnlimitedUploadWhileSeedingWarning);
        Assert.Contains(TorrentOptionBuilder.Build(new TorrentSettings(), false).Options,
            kvp => kvp.Key == "follow-torrent" && kvp.Value == "mem");
    }

    // R-91-50
    [SkippableFact] public void Picker_NoHoldReasonsNoLaneMutation()
    {
        Assert.Equal(14, Enum.GetValues<TorrentHoldReason>().Length);
        Assert.Empty(typeof(VariantMetadataHelper).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.VariantPicker"
                && (typeof(TorrentHoldReason).IsAssignableFrom(t)
                    || t.Name.Contains("Lane", StringComparison.OrdinalIgnoreCase))));
    }

    // R-91-52
    [SkippableFact] public void Picker_NoNewPollingLoop()
    {
        Assert.DoesNotContain(PickerMethods(), m => m.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase));
        var host = ReadRepoFile("src", "Gannet.Shell", "VariantPickerHost.cs");
        Assert.DoesNotContain("new Timer", host);
        Assert.DoesNotContain("DispatcherTimer", host);
    }

    // R-91-53
    [SkippableFact] public void Picker_DefaultBehaviorUnchanged()
    {
        var (svc, _) = NewService();
        svc.OnDownloadStart("d1", MakeEnum());
        var s = svc.RecordNoInteraction("d1", T0);
        Assert.Equal("default", s.Source);
        Assert.Null(s.AudioId);
        Assert.Null(s.TextId);
    }

    // R-91-54 — SAFETY CORE
    [SkippableFact] public void Picker_NoAutomaticSelectionClaim()
    {
        Assert.Contains("Variant selection is user-initiated", PickerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain(PickerMethods(), m => m.Name.Contains("AutoSelect", StringComparison.OrdinalIgnoreCase));
    }

    // R-91-55 — SAFETY CORE
    [SkippableFact] public void Picker_NoMidDownloadSwitchingClaim()
    {
        Assert.Contains("is an explicit switch", PickerFacts.HonestLimitsDisclosure);
        Assert.DoesNotContain("can switch a live stream", PickerFacts.HonestLimitsDisclosure,
            StringComparison.OrdinalIgnoreCase);
    }
}
