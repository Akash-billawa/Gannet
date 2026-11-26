using System;
using System.Collections.Generic;

namespace ReaDM.Core.DvrRecorder;

// TASK 0.93 (F15) — v1 is a ONE-SHOT capture of the current HLS playlist
// segment snapshot, NOT a rolling DVR. Live DASH is a documented CANNOT
// (DashManifest.cs:61-64 rejects type="dynamic") — AD-93-02/03.
public enum DvrRecordState { Off = 0, On = 1 }

public sealed record DvrRecorderConfig(
    int Version = 1,
    bool MasterEnabled = true,
    DvrRecordState DefaultRecordState = DvrRecordState.Off)
{
    public static DvrRecorderConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!Enum.IsDefined(DefaultRecordState)) errors.Add("record_state_invalid");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// User-initiated one-shot capture intent. Published pre-capture to the shipped
// host; no new download path, no refresh/polling loop (AD-93-03).
public sealed record DvrCaptureRequest(
    string DownloadId,
    string Url,
    string VariantId,
    string Source,
    DateTimeOffset AtUtc);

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
    public const string StatusCaptured = "captured";
    public const string StatusRejected = "rejected";
    public const string StatusNotLive = "not_live";
    public const string StatusDashCannot = "dash_live_cannot";

    public const string HonestLimitsDisclosure =
        "This is a ONE-SHOT capture of the current HLS playlist snapshot — NOT a true or rolling DVR. " +
        "There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; " +
        "capture covers only the finite segment list available when you start. Capture stops when that " +
        "list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. " +
        "Live DASH (dynamic MPD) is NOT supported — the shipped parser rejects type=\"dynamic\" — and no " +
        "new parser path or bypass is added. No new muxer, probe, download path or background polling is " +
        "added: capture drives the existing HLS segment path and existing remuxing. No automatic capture — " +
        "you must explicitly invoke it. No mid-capture switching; no capture after ReaDM closes; non-live " +
        "HLS playlists (with EXT-X-ENDLIST) are refused.";

    public static readonly string[] JournalKinds =
    {
        "dvr.recording_started", "dvr.recording_stopped", "dvr.snapshot_exhausted",
        "dvr.config_changed", "dvr.flag_changed", "dvr.recovered", "dvr.invalid_store"
    };
}
