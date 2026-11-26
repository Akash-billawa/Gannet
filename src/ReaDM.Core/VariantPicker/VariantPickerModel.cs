using System;
using System.Collections.Generic;

namespace ReaDM.Core.VariantPicker;

public enum StreamKind { Dash = 0, Hls = 1 }

public enum DefaultSelectionMode { First = 0, None = 1, Prompt = 2 }

// A track exposed by a manifest/playlist. Metadata is limited to what the
// existing parser actually exposes (AD-91-01) — no fabricated language/label.
public sealed record VariantTrack(
    string Id,
    string Kind,
    string Language,
    string Label,
    string Quality,
    bool IsDefault);

public sealed record VariantEnumeration(
    StreamKind Kind,
    IReadOnlyList<VariantTrack> Audio,
    IReadOnlyList<VariantTrack> Subtitles,
    bool ParseSucceeded,
    string Reason);

// User state, persisted via DownloadRow.Dash*Id fields (AD-91-06). DashTextId
// is reused for both DASH and HLS text tracks.
public sealed record VariantSelection(
    string DownloadId,
    string? AudioId,
    string? TextId,
    string Source,
    DateTimeOffset AtUtc);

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
        "Variant selection is user-initiated and pre-download only — there is no automatic selection " +
        "and no mid-download switching (aria2/yt-dlp cannot switch a running stream). The picker reads " +
        "only metadata the existing DASH/HLS parser exposes: DASH audio has no language/label in the " +
        "current model, and HLS exposes no TYPE=SUBTITLES/NAME/LANGUAGE/AUTOSELECT; unavailable fields " +
        "are never shown as selected. HLS subtitles are an on-demand sidecar via the existing text-track " +
        "path, not an in-plan variant. Audio extraction reuses the existing audio-only download path — " +
        "no new muxer or probe. Selection is persisted in the existing per-download Dash*Id fields " +
        "(DashTextId is reused for both DASH and HLS text tracks). With no user interaction the existing " +
        "default pipeline behavior applies.";

    public static readonly string[] JournalKinds =
    {
        "picker.shown", "picker.variant_selected", "picker.audio_extracted",
        "picker.config_changed", "picker.flag_changed", "picker.recovered", "picker.invalid_store"
    };
}
