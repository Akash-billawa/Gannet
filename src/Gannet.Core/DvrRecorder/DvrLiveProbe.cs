using System;

namespace Gannet.Core.DvrRecorder;

// TASK 0.93 (AD-93-01/03): READ-ONLY live detection outside the pipeline.
// The shipped HlsPlaylist parser ignores EXT-X-ENDLIST and has no refresh
// loop, so a live playlist is simply one WITHOUT ENDLIST at snapshot time.
// This helper reads metadata only — no fetch loop, no muxer, no pipeline
// mutation (AD-91-01 read-only-helper precedent).
public static class DvrLiveProbe
{
    public static bool IsLiveSnapshot(string playlistText)
        => !string.IsNullOrWhiteSpace(playlistText)
            && !playlistText.Contains("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase);

    // A dynamic MPD (type="dynamic") is a continuing live stream. Static MPDs
    // are finite downloads and are refused, exactly like ENDLIST playlists.
    // Metadata-only: no fetch loop and no pipeline mutation here.
    public static bool IsLiveDash(string? manifestText)
    {
        if (string.IsNullOrWhiteSpace(manifestText)) return false;
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(manifestText);
            var root = doc.Root;
            return root is not null
                && string.Equals(root.Name.LocalName, "MPD", StringComparison.Ordinal)
                && string.Equals((string?)root.Attribute("type"), "dynamic", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsHlsUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

    public static bool IsDashUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && url.Contains(".mpd", StringComparison.OrdinalIgnoreCase);
}
