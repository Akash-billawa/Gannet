namespace Gannet.Core.Engine;

// TASK 0.93 (F15): outcome common to the rolling HLS and live DASH recorders.
// StopReason is the recorder's own signal ("user_stop", "playlist_ended",
// "manifest_static", "max_duration"); DvrHost maps it onto DvrFacts.
public sealed record LiveRecordingResult(
    long Bytes,
    int SegmentCount,
    string StopReason,
    TimeSpan Duration,
    string TargetPath,
    string Kind = "hls",
    string Note = "");
