using System.Text;

namespace Gannet.Core.Engine;

// HLS playlist model: master variants, media segments, AES-128 keys and byte
// ranges. Parsing is deliberately strict about DRM: SAMPLE-AES and non-identity
// key formats are rejected up front instead of producing an unplayable file.
public sealed record HlsKey(string Method, Uri? Uri, byte[]? Iv, string? KeyFormat);

public sealed record HlsSegment(Uri Uri, long Sequence, long? RangeStart, long? RangeLength, HlsKey? Key);

public sealed record HlsMedia(
    IReadOnlyList<HlsSegment> Segments,
    Uri? MapUri,
    HlsKey? MapKey,
    long? MapRangeStart,
    long? MapRangeLength,
    long MediaSequence,
    double DurationSeconds)
{
    public bool IsFmp4 => MapUri is not null;
}

public sealed record HlsVariant(Uri Uri, long Bandwidth, string Resolution, string Codecs, Uri? AudioUri = null);

public sealed class HlsDrmException(string message) : Exception(message);

public static class HlsPlaylist
{
    public static bool IsMaster(string text)
        => text.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal);

    public static IReadOnlyList<Uri> ParseAudioPlaylists(string text, Uri baseUri)
    {
        var audioUris = new List<Uri>();
        var lines = Normalize(text);
        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-MEDIA:".Length..]);
                if (string.Equals(attrs.GetValueOrDefault("TYPE"), "AUDIO", StringComparison.OrdinalIgnoreCase))
                {
                    var uriText = attrs.GetValueOrDefault("URI", "");
                    if (!string.IsNullOrEmpty(uriText) && Uri.TryCreate(baseUri, uriText, out var audioUri))
                    {
                        audioUris.Add(audioUri);
                    }
                }
            }
        }
        return audioUris;
    }

    public static IReadOnlyList<HlsVariant> ParseMaster(string text, Uri baseUri)
    {
        var variants = new List<HlsVariant>();
        var audioTracks = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        Uri? defaultAudio = null;
        var lines = Normalize(text);

        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-MEDIA:".Length..]);
                if (string.Equals(attrs.GetValueOrDefault("TYPE"), "AUDIO", StringComparison.OrdinalIgnoreCase))
                {
                    var groupId = attrs.GetValueOrDefault("GROUP-ID", "");
                    var uriText = attrs.GetValueOrDefault("URI", "");
                    if (!string.IsNullOrEmpty(uriText) && Uri.TryCreate(baseUri, uriText, out var audioUri))
                    {
                        if (!string.IsNullOrEmpty(groupId)) audioTracks[groupId] = audioUri;
                        if (string.Equals(attrs.GetValueOrDefault("DEFAULT"), "YES", StringComparison.OrdinalIgnoreCase) || defaultAudio is null)
                        {
                            defaultAudio = audioUri;
                        }
                    }
                }
            }
        }

        var pending = (Bandwidth: 0L, Resolution: "", Codecs: "", AudioGroup: "");
        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-STREAM-INF:".Length..]);
                long.TryParse(attrs.GetValueOrDefault("BANDWIDTH"), out var bw);
                pending = (bw, attrs.GetValueOrDefault("RESOLUTION", ""), attrs.GetValueOrDefault("CODECS", ""), attrs.GetValueOrDefault("AUDIO", ""));
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (pending.Bandwidth == 0 && pending.Resolution.Length == 0) continue;
            if (Uri.TryCreate(baseUri, line, out var uri))
            {
                Uri? audioUri = null;
                if (!string.IsNullOrEmpty(pending.AudioGroup) && audioTracks.TryGetValue(pending.AudioGroup, out var aUri))
                {
                    audioUri = aUri;
                }
                audioUri ??= defaultAudio;
                variants.Add(new HlsVariant(uri, pending.Bandwidth, pending.Resolution, pending.Codecs, audioUri));
            }
            pending = (0, "", "", "");
        }
        return variants;
    }

    public static HlsMedia ParseMedia(string text, Uri baseUri)
    {
        var lines = Normalize(text);
        var segments = new List<HlsSegment>();
        HlsKey? key = null;
        HlsKey? mapKey = null;
        Uri? mapUri = null;
        long? mapStart = null;
        long? mapLength = null;
        long sequence = 0;
        long nextSequence = 0;
        long rangeEnd = 0;
        double duration = 0;
        var haveExtinf = false;
        long? pendingRangeStart = null;
        long? pendingRangeLength = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal))
            {
                if (long.TryParse(line["#EXT-X-MEDIA-SEQUENCE:".Length..].Trim(), out var ms))
                {
                    sequence = ms;
                    nextSequence = ms;
                }
                continue;
            }
            if (line.StartsWith("#EXT-X-SESSION-KEY:", StringComparison.Ordinal))
            {
                var session = ReadKey(line["#EXT-X-SESSION-KEY:".Length..], baseUri);
                if (session is null) throw new HlsDrmException("DRM-protected stream (unsupported key)");
                if (session.Method == "AES-128") key ??= session;
                continue;
            }
            if (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal))
            {
                key = ReadKey(line["#EXT-X-KEY:".Length..], baseUri);
                continue;
            }
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-MAP:".Length..]);
                if (attrs.TryGetValue("URI", out var uriText) && Uri.TryCreate(baseUri, uriText, out var uri))
                {
                    mapUri = uri;
                    mapKey = key;
                    if (attrs.TryGetValue("BYTERANGE", out var br)) ParseRange(br, 0, out mapStart, out mapLength);
                }
                continue;
            }
            if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
            {
                ParseRange(line["#EXT-X-BYTERANGE:".Length..], rangeEnd, out pendingRangeStart, out pendingRangeLength);
                continue;
            }
            if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                var value = line["#EXTINF:".Length..];
                var comma = value.IndexOf(',');
                var number = comma >= 0 ? value[..comma] : value;
                if (double.TryParse(number, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var d)) duration += d;
                haveExtinf = true;
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (!Uri.TryCreate(baseUri, line, out var segUri)) continue;
            var start = pendingRangeStart;
            var length = pendingRangeLength;
            if (!haveExtinf && segments.Count > 0 && start is null) continue;
            segments.Add(new HlsSegment(segUri, nextSequence++, start, length, key));
            if (start is { } s && length is { } l) rangeEnd = s + l;
            haveExtinf = false;
            pendingRangeStart = null;
            pendingRangeLength = null;
        }

        if (segments.Count == 0) throw new InvalidOperationException("HLS playlist has no segments");
        return new HlsMedia(segments, mapUri, mapKey, mapStart, mapLength, sequence, duration);
    }

    internal static HlsKey? ReadKey(string value, Uri baseUri)
    {
        var attrs = ParseAttributes(value);
        var method = attrs.GetValueOrDefault("METHOD", "").Trim().ToUpperInvariant();
        if (method is "" or "NONE") return null;
        var format = attrs.GetValueOrDefault("KEYFORMAT");
        if (method is "SAMPLE-AES" or "SAMPLE-AES-CTR" || (format is { Length: > 0 } && format != "identity"))
        {
            throw new HlsDrmException("DRM-protected stream (not supported)");
        }
        if (method != "AES-128") throw new HlsDrmException($"unsupported HLS encryption '{method}'");
        Uri? uri = null;
        if (attrs.TryGetValue("URI", out var uriText)) Uri.TryCreate(baseUri, uriText, out uri);
        var iv = ParseIv(attrs.GetValueOrDefault("IV"));
        return new HlsKey(method, uri, iv, format);
    }

    internal static Dictionary<string, string> ParseAttributes(string value)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < value.Length)
        {
            var equals = value.IndexOf('=', i);
            if (equals < 0) break;
            var name = value[i..equals].Trim().TrimStart(',');
            var j = equals + 1;
            string val;
            if (j < value.Length && value[j] == '"')
            {
                var end = value.IndexOf('"', j + 1);
                if (end < 0) { val = value[(j + 1)..]; j = value.Length; }
                else { val = value[(j + 1)..end]; j = end + 1; }
            }
            else
            {
                var end = value.IndexOf(',', j);
                if (end < 0) end = value.Length;
                val = value[j..end];
                j = end;
            }
            result[name] = val.Trim();
            i = j < value.Length && value[j] == ',' ? j + 1 : j;
        }
        return result;
    }

    internal static byte[]? ParseIv(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        if (text.Length == 0 || text.Length > 32) return null;
        try
        {
            var bytes = Convert.FromHexString(text.PadLeft(32, '0'));
            return bytes;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static void ParseRange(string text, long previousEnd, out long? start, out long? length)
    {
        start = null;
        length = null;
        var at = text.IndexOf('@');
        var lenText = at >= 0 ? text[..at] : text;
        if (!long.TryParse(lenText.Trim(), out var len) || len <= 0) return;
        length = len;
        if (at >= 0 && long.TryParse(text[(at + 1)..].Trim(), out var off)) start = off;
        else start = previousEnd;
    }

    private static List<string> Normalize(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) lines.Add(trimmed);
        }
        return lines;
    }
}
