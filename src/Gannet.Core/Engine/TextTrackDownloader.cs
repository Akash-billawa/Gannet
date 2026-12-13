using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.Engine;

// One fetched piece of a text track. DASH sidecars are usually a single BaseURL
// file; HLS subtitle playlists are a list of WebVTT media segments that may be
// AES-128 encrypted.
public sealed record TextTrackPart(
    Uri Uri,
    long? RangeStart = null,
    long? RangeLength = null,
    HlsKey? Key = null,
    long Sequence = 0);

public sealed record TextTrackPlan(
    Uri ManifestUri,
    string TrackId,
    string Extension,
    string Container,
    IReadOnlyList<TextTrackPart> Parts);

// Downloads subtitle tracks that are not muxed into the video. The output is a
// plain .vtt/.srt/.ttml file: segments are decoded and merged instead of being
// concatenated as media. MP4-wrapped text (stpp/wvtt) is extracted from the
// fragmented sample stream.
public sealed class TextTrackDownloader
{
    private const int MaxTextBytes = 32 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly RateLimiter? _limiter;
    private readonly IntegrityVerifier _verifier;

    public TextTrackDownloader(HttpClient http, RateLimiter? limiter = null, IntegrityVerifier? verifier = null)
    {
        _http = http;
        _limiter = limiter;
        _verifier = verifier ?? new IntegrityVerifier(new SafeFileGuard(), new MotwWriter());
    }

    public static async Task<TextTrackPlan> PrepareDashAsync(HttpClient http, Uri manifestUri,
        string textId, CancellationToken ct = default)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("DASH URL must be http(s)");
        if (string.IsNullOrWhiteSpace(textId))
            throw new InvalidOperationException("DASH subtitle id is missing");
        var text = await FetchTextAsync(http, manifestUri, ct);
        var manifest = DashManifestParser.Parse(text, manifestUri);
        var track = manifest.Texts.FirstOrDefault(t => string.Equals(t.Id, textId.Trim(), StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"DASH subtitle representation '{textId}' was not found");
        if (track.IsProtected) throw new DashDrmException("DRM-protected DASH subtitle (not supported)");
        if (track.Segments.Count == 0) throw new InvalidOperationException("DASH subtitle has no segments");

        var extension = ExtensionFor(track.MimeType, track.Codecs, track.Segments[0].Uri);
        var container = ContainerFor(track.MimeType, track.Codecs);
        var parts = new List<TextTrackPart>();
        if (container == "mp4" && track.InitializationUri is { } init)
        {
            parts.Add(new TextTrackPart(init));
        }
        foreach (var segment in track.Segments)
        {
            parts.Add(new TextTrackPart(segment.Uri, segment.RangeStart, segment.RangeLength));
        }
        return new TextTrackPlan(manifestUri, track.Id, extension, container, parts);
    }

    public static async Task<TextTrackPlan> PrepareHlsAsync(HttpClient http, Uri subtitlePlaylistUri,
        CancellationToken ct = default)
    {
        if (subtitlePlaylistUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("HLS URL must be http(s)");
        var text = await FetchTextAsync(http, subtitlePlaylistUri, ct);
        var media = HlsPlaylist.ParseMedia(text, subtitlePlaylistUri);
        var parts = media.Segments
            .Select(s => new TextTrackPart(s.Uri, s.RangeStart, s.RangeLength, s.Key, s.Sequence))
            .ToList();
        var extension = HlsTextExtension(subtitlePlaylistUri);
        return new TextTrackPlan(subtitlePlaylistUri, "", extension, "text", parts);
    }

    public static TextTrackPlan PrepareDirect(Uri textUri)
    {
        if (textUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Subtitle URL must be http(s)");
        var extension = NormalizeExtension(Path.GetExtension(textUri.AbsolutePath));
        return new TextTrackPlan(textUri, "", extension, "text", [new TextTrackPart(textUri)]);
    }

    public async Task<long> RunAsync(TextTrackPlan plan, string targetPath,
        Action<long, long>? progress = null, CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var payloads = new List<byte[]>();
        long downloaded = 0;
        var keys = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var payload = await DownloadAsync(part, keys, ct);
            downloaded += payload.Length;
            progress?.Invoke(downloaded, downloaded);
            payloads.Add(payload);
        }
        if (payloads.Count == 0) throw new InvalidOperationException("Subtitle track has no data");

        var output = plan.Container == "mp4"
            ? Mp4TextExtractor.Extract(Concat(payloads), plan.Extension)
            : MergeText(plan.Extension, payloads);
        if (string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("Subtitle track is empty");
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(output);
        var temp = targetPath + ".part";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct);
            var finalization = await _verifier.FinalizeCompletedFileAsync(
                Path.GetDirectoryName(Path.GetFullPath(targetPath))!, temp, targetPath, bytes.Length,
                sourceUrl: plan.ManifestUri, collisionPolicy: DestinationCollisionPolicy.Overwrite, ct: ct);
            if (!finalization.Succeeded)
                throw new IOException(finalization.Reason ?? finalization.ErrorCode ?? "Subtitle finalization failed.");
            progress?.Invoke(downloaded + bytes.Length, downloaded + bytes.Length);
            return bytes.Length;
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    private async Task<byte[]> DownloadAsync(TextTrackPart part, Dictionary<string, byte[]> keys,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, part.Uri);
        if (part.RangeStart is { } start && part.RangeLength is { } length && length > 0)
        {
            request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
        }
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Subtitle request failed with {(int)response.StatusCode} for {part.Uri.GetLeftPart(UriPartial.Path)}");
        }
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(source, chunk, ct);
            if (read <= 0) break;
            if (buffer.Length + read > MaxTextBytes)
                throw new InvalidOperationException("Subtitle track is too large");
            if (_limiter is not null) await _limiter.AcquireAsync(read, ct);
            buffer.Write(chunk, 0, read);
        }
        var payload = buffer.ToArray();
        if (part.Key is null) return payload;
        var key = await ResolveKeyAsync(part.Key, keys, ct);
        return Decrypt(payload, key, part.Key.Iv ?? SequenceIv(part.Sequence));
    }

    private async Task<byte[]> ResolveKeyAsync(HlsKey key, Dictionary<string, byte[]> keys,
        CancellationToken ct)
    {
        if (key.Uri is null) throw new HlsDrmException("AES-128 key has no URI");
        var id = key.Uri.AbsoluteUri;
        if (keys.TryGetValue(id, out var cached)) return cached;
        using var response = await _http.GetAsync(key.Uri, ct);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length != 16) throw new HlsDrmException("unsupported HLS key length");
        keys[id] = bytes;
        return bytes;
    }

    private static byte[] Concat(IEnumerable<byte[]> payloads)
    {
        using var output = new MemoryStream();
        foreach (var payload in payloads) output.Write(payload, 0, payload.Length);
        return output.ToArray();
    }

    private static string MergeText(string extension, IReadOnlyList<byte[]> payloads)
    {
        var chunks = payloads.Select(DecodeText).ToList();
        return extension switch
        {
            ".srt" => MergeSrt(chunks),
            ".ttml" => MergeTtmlDocuments(chunks),
            _ => MergeWebVtt(chunks)
        };
    }

    // HLS subtitle playlists repeat the WEBVTT header in every segment. Local
    // players reject a second header, so keep the first one and merge the rest.
    private static string MergeWebVtt(IReadOnlyList<string> chunks)
    {
        var header = "WEBVTT";
        var haveHeader = false;
        var blocks = new List<string>();
        foreach (var raw in chunks)
        {
            var text = NormalizeLines(raw).Trim();
            if (text.Length == 0) continue;
            if (text.StartsWith("WEBVTT", StringComparison.Ordinal))
            {
                var split = text.IndexOf("\n\n", StringComparison.Ordinal);
                if (!haveHeader)
                {
                    header = split >= 0 ? text[..split] : text;
                    haveHeader = true;
                }
                text = split >= 0 ? text[(split + 2)..].Trim() : "";
            }
            if (text.Length > 0) blocks.Add(text);
        }
        return header + "\n\n" + string.Join("\n\n", blocks) + "\n";
    }

    private static string MergeSrt(IReadOnlyList<string> chunks)
    {
        var cues = new List<string>();
        foreach (var raw in chunks)
        {
            var text = NormalizeLines(raw).Trim();
            if (text.Length == 0) continue;
            foreach (var block in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                var lines = block.Split('\n').ToList();
                while (lines.Count > 0 && int.TryParse(lines[0].Trim(), out _)) lines.RemoveAt(0);
                if (lines.Count > 0 && lines[0].Contains("-->", StringComparison.Ordinal))
                {
                    cues.Add(string.Join("\n", lines));
                }
            }
        }
        var builder = new StringBuilder();
        for (var i = 0; i < cues.Count; i++)
        {
            builder.Append(i + 1).Append('\n').Append(cues[i]).Append('\n');
            if (i + 1 < cues.Count) builder.Append('\n');
        }
        return builder.ToString();
    }

    // DASH TTML segments are complete documents. Concatenating them would be
    // invalid XML, so keep the first document and append the other bodies' cues.
    internal static string MergeTtmlDocuments(IReadOnlyList<string> chunks)
    {
        if (chunks.Count == 1) return chunks[0].Trim() + "\n";
        XDocument? baseDoc = null;
        XElement? baseBody = null;
        foreach (var raw in chunks)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(raw, LoadOptions.PreserveWhitespace);
            }
            catch (XmlException)
            {
                return string.Join("\n", chunks.Select(c => c.Trim()));
            }
            var body = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "body");
            if (baseDoc is null || baseBody is null)
            {
                if (body is null) return string.Join("\n", chunks.Select(c => c.Trim()));
                baseDoc = doc;
                baseBody = body;
                continue;
            }
            if (body is null) continue;
            foreach (var child in body.Elements().ToList())
            {
                baseBody.Add(new XElement(child));
            }
        }
        if (baseDoc is null) return string.Join("\n", chunks.Select(c => c.Trim()));
        var settings = new XmlWriterSettings { OmitXmlDeclaration = false, Indent = false };
        var builder = new StringBuilder();
        using (var writer = XmlWriter.Create(builder, settings))
        {
            baseDoc.Save(writer);
        }
        return builder.ToString();
    }

    private static string DecodeText(byte[] payload)
    {
        if (payload.Length >= 2 && payload[0] == 0xFF && payload[1] == 0xFE)
            return Encoding.Unicode.GetString(payload, 2, payload.Length - 2);
        if (payload.Length >= 2 && payload[0] == 0xFE && payload[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(payload, 2, payload.Length - 2);
        var offset = payload.Length >= 3 && payload[0] == 0xEF && payload[1] == 0xBB && payload[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(payload, offset, payload.Length - offset);
    }

    private static string NormalizeLines(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');

    private static string ContainerFor(string mime, string codecs)
    {
        var m = (mime ?? "").ToLowerInvariant();
        var c = (codecs ?? "").ToLowerInvariant();
        if (m.Contains("mp4") || c.Contains("stpp") || c.Contains("wvtt") || c.Contains("tx3g")) return "mp4";
        return "text";
    }

    private static string ExtensionFor(string mime, string codecs, Uri? sampleUri)
    {
        var m = (mime ?? "").ToLowerInvariant();
        var c = (codecs ?? "").ToLowerInvariant();
        if (m.Contains("ttml") || m.Contains("dfxp") || c.Contains("stpp")) return ".ttml";
        if (m.Contains("subrip") || m.Contains("srt")) return ".srt";
        if (m.Contains("vtt") || c.Contains("wvtt")) return ".vtt";
        return NormalizeExtension(Path.GetExtension(sampleUri?.AbsolutePath ?? ""));
    }

    private static string HlsTextExtension(Uri playlistUri)
    {
        var extension = NormalizeExtension(Path.GetExtension(playlistUri.AbsolutePath));
        return extension is ".srt" or ".ttml" ? extension : ".vtt";
    }

    private static string NormalizeExtension(string extension)
        => extension.ToLowerInvariant() switch
        {
            ".srt" => ".srt",
            ".ttml" or ".dfxp" or ".xml" => ".ttml",
            ".vtt" or ".webvtt" => ".vtt",
            _ => ".vtt"
        };

    private static async Task<string> FetchTextAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        if (text.Length > 4 * 1024 * 1024) throw new InvalidOperationException("Manifest is too large");
        return text;
    }

    private static byte[] Decrypt(byte[] payload, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(payload, 0, payload.Length);
    }

    private static byte[] SequenceIv(long sequence)
    {
        var iv = new byte[16];
        BitConverter.GetBytes(sequence).Reverse().ToArray().CopyTo(iv, 8);
        return iv;
    }
}

// Minimal fragmented-MP4 text sample extractor. DASH text representations with
// codecs stpp/wvtt carry their cues inside moof/trun samples; the segments
// cannot be played or concatenated as text, so pull the samples out and turn
// them into TTML/WebVTT.
internal static class Mp4TextExtractor
{
    public static string Extract(byte[] payload, string extension)
    {
        var timescale = ReadTimescale(payload);
        var cues = new List<(double Start, double End, string Text)>();
        var ttml = new List<string>();
        var offset = 0;
        while (offset + 8 <= payload.Length)
        {
            var size = ReadUInt32(payload, offset);
            var type = ReadType(payload, offset + 4);
            var header = 8;
            if (size == 1)
            {
                if (offset + 16 > payload.Length) break;
                size = (uint)Math.Min(ReadUInt64(payload, offset + 8), (ulong)(int.MaxValue - offset));
                header = 16;
            }
            else if (size == 0)
            {
                size = (uint)(payload.Length - offset);
            }
            if (size < header || offset + size > payload.Length) break;

            if (type == "moof")
            {
                ReadMoof(payload, offset, (int)size, timescale, cues, ttml);
            }
            offset += (int)size;
        }

        if (ttml.Count > 0)
        {
            var merged = string.Join("\n", ttml.Select(t => t.Trim()).Where(t => t.Length > 0));
            if (merged.Length > 0)
                return extension == ".ttml"
                    ? TextTrackDownloader.MergeTtmlDocuments(ttml)
                    : merged + "\n";
        }
        if (cues.Count == 0) throw new InvalidOperationException("MP4 subtitle track has no cues");
        var builder = new StringBuilder("WEBVTT\n\n");
        foreach (var cue in cues.OrderBy(c => c.Start))
        {
            builder.Append(FormatTimestamp(cue.Start)).Append(" --> ").Append(FormatTimestamp(cue.End))
                .Append('\n').Append(cue.Text.Trim()).Append("\n\n");
        }
        return builder.ToString();
    }

    private static void ReadMoof(byte[] payload, int moofOffset, int moofSize, uint timescale,
        List<(double Start, double End, string Text)> cues, List<string> ttml)
    {
        var end = moofOffset + moofSize;
        var offset = moofOffset + 8;
        while (offset + 8 <= end)
        {
            var size = ReadUInt32(payload, offset);
            var type = ReadType(payload, offset + 4);
            if (size < 8 || offset + size > end) break;
            if (type == "traf")
            {
                ReadTraf(payload, offset, (int)size, moofOffset, timescale, cues, ttml);
            }
            offset += (int)size;
        }
    }

    private static void ReadTraf(byte[] payload, int trafOffset, int trafSize, int moofOffset,
        uint timescale, List<(double Start, double End, string Text)> cues, List<string> ttml)
    {
        var end = trafOffset + trafSize;
        var offset = trafOffset + 8;
        long? defaultDuration = null;
        long? defaultSize = null;
        long baseDataOffset = moofOffset;
        long decodeTime = 0;
        while (offset + 8 <= end)
        {
            var size = ReadUInt32(payload, offset);
            var type = ReadType(payload, offset + 4);
            if (size < 8 || offset + size > end) break;
            var body = offset + 8;
            var bodyEnd = offset + (int)size;
            if (type == "tfhd" && body + 8 <= bodyEnd)
            {
                var flags = ReadUInt32(payload, body) & 0x00FFFFFF;
                var at = body + 4; // track_ID
                if (at + 4 <= bodyEnd)
                {
                    at += 4;
                    if ((flags & 0x1) != 0 && at + 8 <= bodyEnd)
                    {
                        baseDataOffset = (long)ReadUInt64(payload, at);
                        at += 8;
                    }
                    if ((flags & 0x2) != 0) at += 4;
                    if ((flags & 0x8) != 0 && at + 4 <= bodyEnd)
                    {
                        defaultDuration = ReadUInt32(payload, at);
                        at += 4;
                    }
                    if ((flags & 0x10) != 0 && at + 4 <= bodyEnd)
                    {
                        defaultSize = ReadUInt32(payload, at);
                        at += 4;
                    }
                    if ((flags & 0x20) != 0) at += 4;
                    // default-base-is-moof: trun offsets are relative to the
                    // moof start and no extra tfhd field carries the base.
                    if ((flags & 0x20000) != 0) baseDataOffset = moofOffset;
                }
            }
            else if (type == "tfdt" && body + 4 <= bodyEnd)
            {
                var version = payload[body];
                decodeTime = version == 1 && body + 12 <= bodyEnd
                    ? (long)ReadUInt64(payload, body + 4)
                    : ReadUInt32(payload, body + 4);
            }
            else if (type == "trun" && body + 8 <= bodyEnd)
            {
                var version = payload[body];
                var flags = ReadUInt32(payload, body) & 0x00FFFFFF;
                var sampleCount = ReadUInt32(payload, body + 4);
                var at = body + 8;
                long dataOffset = 0;
                if ((flags & 0x1) != 0 && at + 4 <= bodyEnd)
                {
                    dataOffset = (int)ReadUInt32(payload, at);
                    at += 4;
                }
                if ((flags & 0x4) != 0) at += 4;
                var hasDuration = (flags & 0x100) != 0;
                var hasSize = (flags & 0x200) != 0;
                var hasFlags = (flags & 0x400) != 0;
                var hasCto = (flags & 0x800) != 0;
                var samplePosition = baseDataOffset + dataOffset;
                var time = (double)decodeTime / Math.Max(timescale, 1u);
                long trackTime = decodeTime;
                for (var i = 0; i < sampleCount; i++)
                {
                    var duration = defaultDuration ?? 0;
                    var sampleSize = defaultSize ?? 0;
                    if (hasDuration && at + 4 <= bodyEnd)
                    {
                        duration = ReadUInt32(payload, at);
                        at += 4;
                    }
                    if (hasSize && at + 4 <= bodyEnd)
                    {
                        sampleSize = ReadUInt32(payload, at);
                        at += 4;
                    }
                    if (hasFlags) at += 4;
                    if (hasCto) at += 4;
                    if (sampleSize > 0 && samplePosition >= 0 && samplePosition + sampleSize <= payload.Length)
                    {
                        ReadSample(payload, (int)samplePosition, (int)sampleSize,
                            time, time + (double)duration / Math.Max(timescale, 1u), cues, ttml);
                    }
                    samplePosition += sampleSize;
                    trackTime += duration;
                    time = (double)trackTime / Math.Max(timescale, 1u);
                }
            }
            offset += (int)size;
        }
    }

    private static void ReadSample(byte[] payload, int offset, int size, double start, double end,
        List<(double Start, double End, string Text)> cues, List<string> ttml)
    {
        // stpp samples are complete TTML documents.
        var probe = payload.AsSpan(offset, Math.Min(size, 64));
        var looksTtml = probe.IndexOf("<tt"u8) >= 0 || probe.IndexOf("<?xml"u8) >= 0;
        if (looksTtml)
        {
            ttml.Add(Encoding.UTF8.GetString(payload, offset, size));
            return;
        }
        // wvtt samples are a sequence of boxes; vttc carries the cue text.
        var at = offset;
        var sampleEnd = offset + size;
        var text = new StringBuilder();
        while (at + 8 <= sampleEnd)
        {
            var boxSize = ReadUInt32(payload, at);
            var boxType = ReadType(payload, at + 4);
            if (boxSize < 8 || at + boxSize > sampleEnd) break;
            if (boxType == "vttc")
            {
                var child = at + 8;
                var childEnd = at + (int)boxSize;
                while (child + 8 <= childEnd)
                {
                    var childSize = ReadUInt32(payload, child);
                    var childType = ReadType(payload, child + 4);
                    if (childSize < 8 || child + childSize > childEnd) break;
                    if (childType == "payl")
                        text.Append(Encoding.UTF8.GetString(payload, child + 8, (int)childSize - 8));
                    child += (int)childSize;
                }
            }
            else if (boxType == "payl")
            {
                text.Append(Encoding.UTF8.GetString(payload, at + 8, (int)boxSize - 8));
            }
            at += (int)boxSize;
        }
        // tx3g samples are a 16-bit big-endian text length followed by UTF-8.
        if (text.Length == 0 && size >= 2)
        {
            var txLength = (payload[offset] << 8) | payload[offset + 1];
            if (txLength > 0 && txLength <= size - 2)
            {
                var txText = Encoding.UTF8.GetString(payload, offset + 2, txLength);
                if (!string.IsNullOrWhiteSpace(txText)) text.Append(txText);
            }
        }
        if (text.Length > 0) cues.Add((start, end, text.ToString()));
    }

    private static uint ReadTimescale(byte[] payload)
    {
        var offset = 0;
        while (offset + 8 <= payload.Length)
        {
            var size = ReadUInt32(payload, offset);
            var type = ReadType(payload, offset + 4);
            if (size < 8 || offset + size > payload.Length) break;
            if (type == "moov")
            {
                var ts = FindTimescale(payload, offset + 8, offset + (int)size);
                if (ts > 0) return ts;
            }
            offset += (int)size;
        }
        return 1000;
    }

    private static uint FindTimescale(byte[] payload, int start, int end)
    {
        var offset = start;
        while (offset + 8 <= end)
        {
            var size = ReadUInt32(payload, offset);
            var type = ReadType(payload, offset + 4);
            if (size < 8 || offset + size > end) break;
            if (type == "mdhd" && size >= 24)
            {
                var version = payload[offset + 8];
                return version == 1
                    ? ReadUInt32(payload, offset + 8 + 4 + 16)
                    : ReadUInt32(payload, offset + 8 + 4 + 8);
            }
            if (type is "trak" or "mdia")
            {
                var found = FindTimescale(payload, offset + 8, offset + (int)size);
                if (found > 0) return found;
            }
            offset += (int)size;
        }
        return 0;
    }

    private static string FormatTimestamp(double seconds)
    {
        if (seconds < 0) seconds = 0;
        var total = (long)Math.Round(seconds * 1000);
        var ms = total % 1000;
        var s = total / 1000 % 60;
        var m = total / 60000 % 60;
        var h = total / 3600000;
        return $"{h:00}:{m:00}:{s:00}.{ms:000}";
    }

    private static uint ReadUInt32(byte[] buffer, int offset)
        => (uint)((buffer[offset] << 24) | (buffer[offset + 1] << 16) | (buffer[offset + 2] << 8) | buffer[offset + 3]);

    private static ulong ReadUInt64(byte[] buffer, int offset)
        => ((ulong)ReadUInt32(buffer, offset) << 32) | ReadUInt32(buffer, offset + 4);

    private static string ReadType(byte[] buffer, int offset)
        => Encoding.ASCII.GetString(buffer, offset, 4);
}
