using System;
using System.Collections.Generic;

namespace Gannet.Core.AudioExtract;

// TASK 0.92 (F14) — format is a UI selection only. The shipped engine already
// produces .m4a by default and converts to .mp3 via DashMuxer.ExtractAudio when
// the target extension is .mp3 and ffmpeg is present (AD-92-02).
public enum AudioFormat { M4A = 0, MP3 = 1 }

public sealed record AudioExtractConfig(
    int Version = 1,
    bool MasterEnabled = true,
    AudioFormat DefaultFormat = AudioFormat.M4A,
    // UI-only hint: when ffmpeg is unavailable, offer only .m4a. It NEVER
    // suppresses shipped conversion (there is no AutoConvert engine flag).
    bool PreferM4AWhenFfmpegAbsent = true)
{
    public static AudioExtractConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!Enum.IsDefined(DefaultFormat)) errors.Add("format_invalid");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// A user-initiated quick-action invocation, published pre-download to the
// shipped host. Source must be a real affordance (never "system"/"auto").
public sealed record AudioExtractRequest(
    string DownloadId,
    string Url,
    AudioFormat Format,
    string Source,
    DateTimeOffset AtUtc);

// Format attribution travels in the journal + UI, not a new cause value.
// Per-download state reuses the shipped Dash*Id/target extension (B6/AD-91-06).
public sealed record AudioExtractSelection(
    string DownloadId,
    string Url,
    AudioFormat Format,
    string TargetExtension,
    string Source,
    string Status,
    DateTimeOffset AtUtc);

public static class AudioFacts
{
    public const string M4aExtension = ".m4a";
    public const string Mp3Extension = ".mp3";

    public static string ExtensionFor(AudioFormat format)
        => format == AudioFormat.MP3 ? Mp3Extension : M4aExtension;

    public const string HonestLimitsDisclosure =
        "Audio extraction is user-initiated and pre-download only — there is no automatic extraction. " +
        "This quick-action is a UI shortcut that populates the existing audio-only state and drives the " +
        "shipped download path; it adds no new muxer, probe, or download path. Format conversion (.m4a/.mp3) " +
        "is already shipped via the bundled ffmpeg and DashMuxer.ExtractAudio — the selector only chooses the " +
        "target extension. Known shipped limitation: if ffmpeg is unavailable, the existing path writes m4a " +
        "bytes to a .mp3-named target, so .mp3 is not offered in that state. DRM-protected streams cannot be " +
        "extracted and are refused by the shipped path — no bypass is attempted. No mid-download switching; " +
        "default behavior applies when the quick-action is not invoked or the master toggle is off.";

    public static readonly string[] JournalKinds =
    {
        "audio.extraction_invoked", "audio.format_selected", "audio.conversion_completed",
        "audio.drm_refused", "audio.config_changed", "audio.flag_changed",
        "audio.recovered", "audio.invalid_store"
    };
}
