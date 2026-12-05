using System;
using System.Collections.Generic;

namespace Gannet.Core.VariantPicker;

public enum StreamKind { Dash = 0, Hls = 1 }

public enum DefaultSelectionMode { First = 0, None = 1, Prompt = 2 }

// A track exposed by a manifest/playlist. Every field is read from the manifest
// (AD-91-01) — no fabricated language/label: an attribute the manifest omits
// stays empty and the UI shows "not declared" instead of inventing a value.
public sealed record VariantTrack(
    string Id,
    string Kind,
    string Language,
    string Label,
    string Quality,
    bool IsDefault)
{
    // Human display form used by the picker list. Id stays the exact manifest
    // value persisted to the row (never the display text).
    public string Display
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Quality)) parts.Add(Quality);
            if (!string.IsNullOrWhiteSpace(Language)) parts.Add(Language);
            if (!string.IsNullOrWhiteSpace(Label)) parts.Add(Label);
            var head = parts.Count > 0 ? string.Join(" · ", parts) : Id;
            return IsDefault ? head + "  (default)" : head;
        }
    }
}

public sealed record VariantEnumeration(
    StreamKind Kind,
    IReadOnlyList<VariantTrack> Audio,
    IReadOnlyList<VariantTrack> Subtitles,
    bool ParseSucceeded,
    string Reason)
{
    // Video renditions (resolutions) enumerated from the manifest. Empty for a
    // media playlist with no master (single rendition).
    public IReadOnlyList<VariantTrack> Videos { get; init; } = Array.Empty<VariantTrack>();

    // A failed parse is shown in the picker instead of a silently empty list.
    public string StatusText => ParseSucceeded
        ? (Videos.Count + Audio.Count + Subtitles.Count == 0
            ? "No selectable tracks reported by this manifest."
            : $"{Videos.Count} video, {Audio.Count} audio, {Subtitles.Count} subtitle track(s).")
        : "Manifest could not be read (" + Reason + ").";
}

// User state, persisted via DownloadRow.Dash*Id fields (AD-91-06). DashTextId
// is reused for both DASH and HLS text tracks.
public sealed record VariantSelection(
    string DownloadId,
    string? AudioId,
    string? TextId,
    string Source,
    DateTimeOffset AtUtc)
{
    // Video rendition id (DASH representation id or HLS variant URI). Null
    // means "keep the pipeline default".
    public string? VideoId { get; init; }
}

public sealed record PickerConfig(
    int Version = 1,
    bool MasterEnabled = true,
    bool ShowPickerOnDownload = true,
    DefaultSelectionMode DefaultAudioSelection = DefaultSelectionMode.First,
    DefaultSelectionMode DefaultSubtitleSelection = DefaultSelectionMode.None,
    bool EnableAudioExtraction = false)
{
    public static PickerConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!Enum.IsDefined(DefaultAudioSelection)) errors.Add("audio_mode_invalid");
        if (!Enum.IsDefined(DefaultSubtitleSelection)) errors.Add("subtitle_mode_invalid");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public static class PickerFacts
{
    public const string HonestLimitsDisclosure =
        "Variant selection is user-initiated. Before a download starts it decides the tracks that run. " +
        "Changing a variant on a download that is already running is an explicit switch: Gannet pauses the " +
        "stream and restarts it with the new tracks — aria2/yt-dlp cannot swap a stream in place, so bytes " +
        "already written are discarded rather than mixed. The picker reads only metadata the existing " +
        "DASH/HLS parsers expose: DASH video, audio and subtitle renditions with resolution, language and " +
        "label when the manifest declares them; HLS master variants with RESOLUTION/bandwidth and " +
        "EXT-X-MEDIA audio/subtitle entries with NAME/LANGUAGE/DEFAULT. An attribute the manifest omits is " +
        "shown as not declared and is never fabricated. HLS subtitle selection downloads the declared " +
        "subtitle playlist as a sidecar through the existing text-track path, not as an in-plan variant. " +
        "Audio extraction reuses the existing audio-only download path — no new muxer or probe. Selection " +
        "is persisted in the existing per-download Dash*Id fields (DashTextId is reused for both DASH and " +
        "HLS text tracks). With no user interaction the existing default pipeline behavior applies.";

    public static readonly string[] JournalKinds =
    {
        "picker.shown", "picker.variant_selected", "picker.audio_extracted",
        "picker.config_changed", "picker.flag_changed", "picker.recovered", "picker.invalid_store"
    };
}
