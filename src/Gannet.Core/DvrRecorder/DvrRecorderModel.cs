using System;
using System.Collections.Generic;

namespace Gannet.Core.DvrRecorder;

// TASK 0.93 (F15) — rolling recording of a live HLS playlist or live DASH
// stream: one bounded manifest refresh per interval, new segments appended in
// sequence order until the user presses Stop & Save. Live DASH reads dynamic
// MPDs through the shipped parser's allowDynamic mode (no bypass).
public enum DvrRecordState { Off = 0, On = 1 }

public sealed record DvrRecorderConfig(
    int Version = 1,
    bool MasterEnabled = true,
    DvrRecordState DefaultRecordState = DvrRecordState.Off,
    bool RollingEnabled = true,
    int RollingRefreshSeconds = 6,
    int MaxRecordingMinutes = 240)
{
    public const int MinRefreshSeconds = 2;
    public const int MaxRefreshSeconds = 60;
    public const int MaxRecordingMinutesLimit = 1440;

    public static DvrRecorderConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!Enum.IsDefined(DefaultRecordState)) errors.Add("record_state_invalid");
        if (RollingEnabled && (RollingRefreshSeconds < MinRefreshSeconds || RollingRefreshSeconds > MaxRefreshSeconds))
            errors.Add("refresh_out_of_range");
        if (RollingEnabled && (MaxRecordingMinutes < 1 || MaxRecordingMinutes > MaxRecordingMinutesLimit))
            errors.Add("max_duration_out_of_range");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// User-initiated capture intent. Published pre-capture to the shipped host;
// no new download path and no engine polling loop (AD-93-03).
public sealed record DvrCaptureRequest(
    string DownloadId,
    string Url,
    string VariantId,
    string Source,
    DateTimeOffset AtUtc,
    bool Rolling = false);

public sealed record DvrCaptureResult(
    string DownloadId,
    string Url,
    string VariantId,
    string Status,
    string StopReason,
    DateTimeOffset AtUtc);

public static class DvrFacts
{
    public const string HlsExtension = ".m3u8";
    public const string StopUser = "user_stop";
    public const string StopSnapshotExhausted = "snapshot_exhausted";
    public const string StopPlaylistEnded = "playlist_ended";
    public const string StopManifestStatic = "manifest_static";
    public const string StopMaxDuration = "max_duration";
    public const string StatusCaptured = "captured";
    public const string StatusRejected = "rejected";
    public const string StatusNotLive = "not_live";

    public const string HonestLimitsDisclosure =
        "Rolling live recording: Gannet re-reads the live media playlist (HLS) or dynamic MPD (DASH) " +
        "once per refresh interval and appends each NEW segment, in sequence order, to one output file " +
        "until you press Stop & Save. The recording starts at the segments the manifest lists when you " +
        "start — it does not retrieve media that already left the window. AES-128 keys and byte ranges " +
        "are handled by the existing segment paths; there is no new muxer or probe. HLS output is not " +
        "remuxed automatically. DASH video and default audio are appended as two fragmented-MP4 tracks " +
        "and muxed once at Stop & Save through the existing DashMuxer — if that muxer is unavailable the " +
        "video track is kept and the result says so. The selected video and audio renditions are frozen " +
        "at start. A segment that rotates out of the window before it can be fetched is skipped and " +
        "journaled, never fabricated. Recording ends at Stop & Save, when a live MPD turns static " +
        "(manifest_static), at EXT-X-ENDLIST, at the configured maximum duration, or when Gannet closes; " +
        "the partial file stays on disk and is playable up to the last written segment. Live DASH needs " +
        "a dynamic MPD with an explicit SegmentTimeline (r>=0) or SegmentList window and follows the " +
        "first Period only; open-ended r=-1 timelines, dynamic manifests without a segment window, and " +
        "DRM-protected tracks are refused. The shipped DashManifestParser gains an allowDynamic mode " +
        "used only by the DVR recorder, so no new parser path or bypass is added. No automatic " +
        "capture: you must explicitly invoke it. No mid-capture variant switching. Non-live HLS " +
        "playlists (with EXT-X-ENDLIST) and static DASH manifests are refused and stay ordinary " +
        "downloads.";

    public static readonly string[] JournalKinds =
    {
        "dvr.recording_started", "dvr.recording_stopped", "dvr.snapshot_exhausted",
        "dvr.config_changed", "dvr.flag_changed", "dvr.recovered", "dvr.invalid_store"
    };
}
