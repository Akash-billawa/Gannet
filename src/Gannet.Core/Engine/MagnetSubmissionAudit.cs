namespace Gannet.Core.Engine;

// TASK 0.64 (v2.0.1): deterministic audit for magnet/torrent UI submissions.
//
// The AT-01.4 production smoke exposed a magnet submitted through the main
// window Add URL flow that never produced a downloads.json row and never
// logged a line - the operator had no way to tell their submission had been
// swallowed (by the torrent-recovery gate, by a v2-only refusal, or by an
// engine failure). Every magnet submitted through an add seam must leave one
// audit line in store-audit.log with a deterministic format:
//
//   magnet-ui-submitted: infohash=<40-hex-btih> mode=<mode>
//   magnet-ui-submitted: infohash=none    mode=add-url-v2-only-refused
//   magnet-ui-submitted: infohash=unknown mode=<mode>
//
// `mode` is one of the constants below and captures the route/outcome; a
// submission is never silent.
public static class MagnetSubmissionAudit
{
    // Submitted via the Add URL / File Info dialog add seam.
    public const string AddUrlMode = "add-url";
    // Same seam, but the torrent-recovery gate refused to enqueue the row
    // because recovery of existing torrent rows did not complete.
    public const string AddUrlBlockedTorrentRecoveryMode = "add-url-blocked-torrent-recovery";
    // BitTorrent v2-only (btmh-only) magnet: refused with the exact spec
    // message, never probed, never enqueued.
    public const string V2OnlyRefusedMode = "add-url-v2-only-refused";

    // Returns the audit line for a magnet/torrent submission, or null when
    // the input is not a magnet URI (plain .torrent URLs are out of scope -
    // they carry no infohash to name in the line).
    public static string? Describe(string? url, string mode)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var text = url.Trim();
        if (!MagnetLink.IsMagnet(text)) return null;
        if (BitTorrentV2Detector.IsV2OnlyMagnet(text))
            return "magnet-ui-submitted: infohash=none mode=" + V2OnlyRefusedMode;
        if (MagnetLink.TryParse(text, out var info, out _))
            return $"magnet-ui-submitted: infohash={info.InfoHash} mode={mode}";
        return "magnet-ui-submitted: infohash=unknown mode=" + mode;
    }
}
