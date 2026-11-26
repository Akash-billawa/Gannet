using System;
using System.Collections.Generic;
using System.Linq;
using ReaDM.Core.Engine;

namespace ReaDM.Core.VariantPicker;

// TASK 0.91 (F24/F13, AD-91-01): READ-ONLY enumeration helper OUTSIDE the
// streaming pipeline. It does not modify DashManifest/DashPlan/HlsPlaylist/
// HlsPlan and never starts a process or a polling loop.
public static class VariantMetadataHelper
{
    public static VariantEnumeration EnumerateDash(DashManifest manifest)
    {
        if (manifest is null)
            return new VariantEnumeration(StreamKind.Dash, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, "null-manifest");
        var audio = manifest.Audios.Select(a => new VariantTrack(
            a.Id, "audio", a.Language ?? "", a.Label ?? "", a.Quality, a.IsMain)).ToArray();
        var texts = manifest.Texts.Select(t => new VariantTrack(
            t.Id, "subtitle", t.Language ?? "", t.Label ?? "", t.Quality, t.IsMain)).ToArray();
        return new VariantEnumeration(StreamKind.Dash, audio, texts, true, "dash-manifest");
    }

    // AD-91-01: only GROUP-ID/URI/DEFAULT are exposed by the existing parser
    // path. NAME/LANGUAGE/AUTOSELECT are NOT claimed; HLS subtitles are an
    // on-demand sidecar via TextTrackDownloader, not an in-plan variant.
    public static VariantEnumeration EnumerateHls(string playlistText, Uri baseUri)
    {
        if (string.IsNullOrWhiteSpace(playlistText))
            return new VariantEnumeration(StreamKind.Hls, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, "empty-playlist");
        var audio = new List<VariantTrack>();
        try
        {
            var uris = HlsPlaylist.ParseAudioPlaylists(playlistText, baseUri);
            var groupIds = ParseMediaGroups(playlistText, "AUDIO");
            for (var i = 0; i < uris.Count; i++)
            {
                var id = i < groupIds.Count ? groupIds[i] : uris[i].ToString();
                audio.Add(new VariantTrack(id, "audio", "", "", "", i == 0));
            }
            return new VariantEnumeration(StreamKind.Hls, audio, Array.Empty<VariantTrack>(),
                true, "hls-master (subtitles: on-demand sidecar)");
        }
        catch (Exception ex)
        {
            return new VariantEnumeration(StreamKind.Hls, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, ex.GetType().Name);
        }
    }

    // Read-only scan of EXT-X-MEDIA TYPE=AUDIO lines for GROUP-ID only. No
    // pipeline mutation; no NAME/LANGUAGE/AUTOSELECT exposure.
    private static IReadOnlyList<string> ParseMediaGroups(string text, string type)
    {
        var result = new List<string>();
        foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal)) continue;
            var body = line["#EXT-X-MEDIA:".Length..];
            var isType = false;
            string? group = null;
            foreach (var part in body.Split(','))
            {
                var eq = part.IndexOf('=');
                if (eq < 0) continue;
                var key = part[..eq].Trim();
                var val = part[(eq + 1)..].Trim().Trim('"');
                if (key.Equals("TYPE", StringComparison.OrdinalIgnoreCase)
                    && val.Equals(type, StringComparison.OrdinalIgnoreCase)) isType = true;
                if (key.Equals("GROUP-ID", StringComparison.OrdinalIgnoreCase)) group = val;
            }
            if (isType && group is not null) result.Add(group);
        }
        return result;
    }
}
