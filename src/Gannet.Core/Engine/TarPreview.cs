using System.Globalization;
using System.Text;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

// A single member listed by a TAR-based container (.tar, .ova). Sizes come from
// the 512-byte header, so no payload byte is ever read.
public sealed class TarEntryInfo
{
    public required string Name { get; init; }
    public long Size { get; init; }
    public DateTimeOffset? Modified { get; init; }
    public bool IsDirectory { get; init; }
}

public sealed class TarPreviewResult
{
    public bool Available { get; init; }
    public string? Error { get; init; }
    public int TotalEntries { get; init; }
    public long ScannedBytes { get; init; }
    // True when the preview window ended before the archive's end-of-archive
    // marker, i.e. further members exist but were not listed.
    public bool Truncated { get; init; }
    public IReadOnlyList<TarEntryInfo> Entries { get; init; } = Array.Empty<TarEntryInfo>();
}

// Metadata-only view of a TAR container: fetch a bounded head with one HTTP
// range and walk the headers from it. There is no central directory in TAR, so
// a bounded window is the only way to preview a 700 MB .ova without pulling
// the disk image down; a member whose data starts past the window is still
// listed because its header was read.
public static class TarPreview
{
    private const int BlockSize = 512;
    public const int MaxHeadBytes = 512 << 10;
    public const int MaxEntries = 2000;

    // File Info Preview gating for .tar/.ova names: an http(s) target that
    // honours ranges (one bounded head GET), with room for a full header.
    public static bool IsPreviewable(bool httpTarget, bool acceptsRanges, long totalSize) =>
        httpTarget && acceptsRanges && totalSize >= BlockSize;

    public static async Task<TarPreviewResult> FetchAsync(HttpClient http, string url,
        long totalSize, CancellationToken ct = default)
    {
        if (totalSize < BlockSize) return Fail("not a tar archive (file too small)");

        var limit = (int)Math.Min(totalSize, MaxHeadBytes);
        byte[] head;
        try
        {
            head = await ReadHeadAsync(http, url, limit, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"server refused the preview range: {ex.Message}");
        }
        return Parse(head);
    }

    public static TarPreviewResult Parse(byte[] head, int length = -1)
    {
        if (length < 0) length = head.Length;
        if (length > head.Length) length = head.Length;
        if (length < BlockSize) return Fail("not a tar archive (file too small)");

        var entries = new List<TarEntryInfo>();
        long offset = 0;
        while (offset + BlockSize <= length)
        {
            var at = (int)offset;
            if (IsZeroBlock(head, at))
                return Ok(entries, at + BlockSize, truncated: false);
            if (!TryReadHeader(head, at, out var entry, out var size))
                return entries.Count > 0
                    ? Ok(entries, at, truncated: true)
                    : Fail("not a tar archive (no ustar header)");
            // pax/global headers and GNU long names describe the next member
            // rather than being members themselves.
            if (entry is not null) entries.Add(entry);
            if (entries.Count >= MaxEntries) return Ok(entries, at + BlockSize, truncated: true);
            offset += BlockSize + Align(size);
        }
        return Ok(entries, length, truncated: true);
    }

    private static async Task<byte[]> ReadHeadAsync(HttpClient http, string url, int limit,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Range", $"bytes=0-{limit - 1}");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var status = (int)response.StatusCode;
        if (status is not (200 or 206))
            throw new HttpRequestException($"HTTP {status}");
        // A server that ignores Range would hand back the whole archive; never
        // buffer a 700 MB disk image just to list four headers.
        if (status == 200 && response.Content.Headers.ContentLength is { } advertised && advertised > limit)
            throw new HttpRequestException("server ignored the Range header");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream(limit);
        var chunk = new byte[16 << 10];
        while (buffer.Length < limit)
        {
            var want = (int)Math.Min(chunk.Length, limit - buffer.Length);
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                stream, chunk.AsMemory(0, want), ct);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static bool TryReadHeader(byte[] b, int at, out TarEntryInfo? entry, out long size)
    {
        entry = null;
        size = 0;
        // ustar magic ("ustar\0" or GNU "ustar ") at 257; anything else is not
        // a tar header we can interpret without guessing.
        if (Encoding.ASCII.GetString(b, at + 257, 5) != "ustar") return false;
        if (!TryReadNumber(b, at + 124, 12, out size) || size < 0) return false;

        var type = (char)b[at + 156];
        var advanceOnly = type is 'x' or 'g' or 'L' or 'K' or 'V';
        if (advanceOnly) return true;

        var name = ReadString(b, at, 100);
        var prefix = ReadString(b, at + 345, 155);
        if (prefix.Length > 0) name = prefix + "/" + name;
        if (name.Length == 0) return false;

        DateTimeOffset? modified = null;
        if (TryReadNumber(b, at + 136, 12, out var seconds)
            && seconds is > 0 and <= 253402300799)
        {
            modified = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        entry = new TarEntryInfo
        {
            Name = name.Replace('\\', '/'),
            Size = size,
            Modified = modified,
            IsDirectory = type == '5' || name.EndsWith('/')
        };
        return true;
    }

    private static string ReadString(byte[] b, int at, int length)
    {
        var end = at;
        var limit = at + length;
        while (end < limit && b[end] != 0) end++;
        return Encoding.UTF8.GetString(b, at, end - at).TrimEnd(' ');
    }

    // Octal ASCII with NUL/space padding, or GNU base-256 when the high bit of
    // the first byte is set (tar writes huge members that way).
    private static bool TryReadNumber(byte[] b, int at, int length, out long value)
    {
        value = 0;
        if ((b[at] & 0x80) != 0)
        {
            if ((b[at] & 0x40) != 0) return false; // negative value
            for (var i = at; i < at + length; i++)
            {
                if (value > (long.MaxValue >> 8)) return false;
                value = (value << 8) | (i == at ? (byte)(b[i] & 0x7F) : b[i]);
            }
            return true;
        }

        var seen = false;
        for (var i = at; i < at + length; i++)
        {
            var c = b[i];
            if (c == 0 || c == (byte)' ')
            {
                if (seen) break;
                continue;
            }
            if (c is < (byte)'0' or > (byte)'7') return false;
            if (value > (long.MaxValue >> 3)) return false;
            value = (value << 3) + (c - (byte)'0');
            seen = true;
        }
        return seen;
    }

    private static bool IsZeroBlock(byte[] b, int at)
    {
        for (var i = at; i < at + BlockSize; i++)
        {
            if (b[i] != 0) return false;
        }
        return true;
    }

    private static long Align(long size) => (size + BlockSize - 1) / BlockSize * BlockSize;

    private static TarPreviewResult Ok(List<TarEntryInfo> entries, long scanned, bool truncated) => new()
    {
        Available = true,
        TotalEntries = entries.Count,
        ScannedBytes = scanned,
        Truncated = truncated,
        Entries = entries
    };

    private static TarPreviewResult Fail(string error) => new() { Available = false, Error = error };
}
