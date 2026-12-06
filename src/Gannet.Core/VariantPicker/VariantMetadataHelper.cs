using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;

namespace Gannet.Core.VariantPicker;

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
        var videos = manifest.Videos.Select(v => new VariantTrack(
            v.Id, "video", v.Language ?? "", v.Label ?? "", v.Quality, v.IsMain)).ToArray();
        var audio = manifest.Audios.Select(a => new VariantTrack(
            a.Id, "audio", a.Language ?? "", a.Label ?? "", a.Quality, a.IsMain)).ToArray();
        var texts = manifest.Texts.Select(t => new VariantTrack(
            t.Id, "subtitle", t.Language ?? "", t.Label ?? "", t.Quality, t.IsMain)).ToArray();
        return new VariantEnumeration(StreamKind.Dash, audio, texts, true, "dash-manifest")
        {
            Videos = videos
        };
    }

    // HLS master playlist: video renditions from EXT-X-STREAM-INF
    // (RESOLUTION/BANDWIDTH), audio and subtitle renditions from EXT-X-MEDIA
    // (GROUP-ID/NAME/LANGUAGE/DEFAULT/URI). Only attributes present in the
    // playlist are reported; the id persisted to the row is the exact URI the
    // existing downloader already consumes.
    public static VariantEnumeration EnumerateHls(string playlistText, Uri baseUri)
    {
        if (string.IsNullOrWhiteSpace(playlistText))
            return new VariantEnumeration(StreamKind.Hls, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, "empty-playlist");
        try
        {
            var videos = new List<VariantTrack>();
            var variants = HlsPlaylist.ParseMaster(playlistText, baseUri);
            // The existing downloader picks the highest bandwidth, so that is
            // the honest "default" marker for the video list.
            var defaultVariant = variants.OrderByDescending(v => v.Bandwidth).FirstOrDefault();
            for (var i = 0; i < variants.Count; i++)
            {
                var v = variants[i];
                var quality = string.IsNullOrWhiteSpace(v.Resolution)
                    ? $"{v.Bandwidth / 1000} kbps"
                    : v.Resolution;
                videos.Add(new VariantTrack(v.Uri.ToString(), "video", "", v.Codecs, quality,
                    ReferenceEquals(v, defaultVariant)));
            }

            var entries = ParseMediaEntries(playlistText, baseUri);
            var audioAll = entries.Where(e => e.Type == "AUDIO" && e.Uri is not null).ToList();
            var audio = audioAll
                .Select((e, i) => new VariantTrack(
                    e.Uri!.ToString(), "audio", e.Language, e.Name, "",
                    e.IsDefault || (i == 0 && !audioAll.Any(x => x.IsDefault))))
                .ToArray();
            var subtitles = entries
                .Where(e => e.Type == "SUBTITLES" && e.Uri is not null)
                .Select(e => new VariantTrack(
                    e.Uri!.ToString(), "subtitle", e.Language, e.Name, "", e.IsDefault))
                .ToArray();

            return new VariantEnumeration(StreamKind.Hls, audio, subtitles, true,
                variants.Count == 0 ? "hls-media-playlist" : "hls-master")
            {
                Videos = videos
            };
        }
        catch (Exception ex)
        {
            return new VariantEnumeration(StreamKind.Hls, Array.Empty<VariantTrack>(),
                Array.Empty<VariantTrack>(), false, ex.GetType().Name);
        }
    }

    private sealed record HlsMediaEntry(
        string Type, string GroupId, string Name, string Language, bool IsDefault, Uri? Uri);

    // Read-only scan of EXT-X-MEDIA lines. Attribute values may contain commas
    // inside quotes (NAME="English, US"), so the split honors quotes.
    private static IReadOnlyList<HlsMediaEntry> ParseMediaEntries(string text, Uri baseUri)
    {
        var result = new List<HlsMediaEntry>();
        foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal)) continue;
            var attrs = ParseAttributes(line["#EXT-X-MEDIA:".Length..]);
            var type = attrs.GetValueOrDefault("TYPE", "").Trim().ToUpperInvariant();
            Uri? uri = null;
            var uriText = attrs.GetValueOrDefault("URI", "");
            if (!string.IsNullOrWhiteSpace(uriText)) Uri.TryCreate(baseUri, uriText, out uri);
            result.Add(new HlsMediaEntry(
                type,
                attrs.GetValueOrDefault("GROUP-ID", ""),
                attrs.GetValueOrDefault("NAME", ""),
                attrs.GetValueOrDefault("LANGUAGE", ""),
                string.Equals(attrs.GetValueOrDefault("DEFAULT", ""), "YES", StringComparison.OrdinalIgnoreCase),
                uri));
        }
        return result;
    }

    private static Dictionary<string, string> ParseAttributes(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var key = new System.Text.StringBuilder();
        var value = new System.Text.StringBuilder();
        var inQuotes = false;
        var inValue = false;
        void Commit()
        {
            if (inValue && key.Length > 0)
                result[key.ToString().Trim()] = value.ToString().Trim().Trim('"');
            key.Clear();
            value.Clear();
            inValue = false;
        }
        foreach (var c in body)
        {
            if (c == '"') { inQuotes = !inQuotes; if (inValue) value.Append(c); continue; }
            if (!inQuotes && c == ',') { Commit(); continue; }
            if (!inQuotes && c == '=' && !inValue) { inValue = true; continue; }
            if (inValue) value.Append(c);
            else key.Append(c);
        }
        Commit();
        return result;
    }
}
