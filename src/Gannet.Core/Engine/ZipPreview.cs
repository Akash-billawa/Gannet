using System.Text;

namespace Gannet.Core.Engine;

// ZIP preview without downloading the archive: fetch the tail, locate the
// end-of-central-directory record (ZIP64 fallback included), fetch only the
// central directory via HTTP ranges, and list its entries.
public sealed class ZipEntryInfo
{
    public required string Name { get; init; }
    public long UncompressedSize { get; init; }
    public long CompressedSize { get; init; }
    public ushort Method { get; init; }
    public DateTimeOffset? Modified { get; init; }
    public bool IsDirectory { get; init; }
}

public sealed class ZipPreviewResult
{
    public bool Available { get; init; }
    public string? Error { get; init; }
    public int TotalEntries { get; init; }
    public long DirectoryBytes { get; init; }
    public IReadOnlyList<ZipEntryInfo> Entries { get; init; } = Array.Empty<ZipEntryInfo>();
}

public static class ZipPreview
{
    private const int EocdMinSize = 22;
    private const uint EocdSignature = 0x06054b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EocdSignature = 0x06064b50;
    private const uint CentralEntrySignature = 0x02014b50;
    // A preview never needs more than the entry list; refuse huge directories
    // rather than pulling the whole archive's metadata over the wire.
    private const int MaxDirectoryBytes = 8 << 20;
    private const int MaxEntries = 5000;

    public static async Task<ZipPreviewResult> FetchAsync(HttpClient http, string url,
        long totalSize, CancellationToken ct = default)
    {
        if (totalSize < EocdMinSize)
            return Fail("not a zip archive (file too small)");

        var tailLen = (int)Math.Min(totalSize, 65557);
        var tailStart = totalSize - tailLen;
        byte[] tail;
        try
        {
            tail = await ReadRangeAsync(http, url, tailStart, totalSize - 1, ct);
        }
        catch (Exception ex)
        {
            return Fail($"server refused the preview range: {ex.Message}");
        }

        var eocd = FindEocd(tail);
        if (eocd < 0) return Fail("no end-of-central-directory record found");

        var count = (long)ReadU16(tail, eocd + 10);
        var cdSize = (long)ReadU32(tail, eocd + 12);
        var cdOffset = (long)ReadU32(tail, eocd + 16);

        if (count == ushort.MaxValue || cdSize == uint.MaxValue || cdOffset == uint.MaxValue)
        {
            var zip64 = await TryReadZip64Async(http, url, tail, eocd, ct);
            if (zip64 is null) return Fail("broken ZIP64 end record");
            (count, cdSize, cdOffset) = zip64.Value;
        }

        if (cdSize <= 0 || cdOffset < 0) return Fail("empty central directory");
        if (cdSize > MaxDirectoryBytes)
            return Fail($"central directory too large to preview ({cdSize:N0} bytes)");
        if (cdOffset + cdSize > totalSize) return Fail("central directory outside the file");

        byte[] cd;
        try
        {
            cd = await ReadRangeAsync(http, url, cdOffset, cdOffset + cdSize - 1, ct);
        }
        catch (Exception ex)
        {
            return Fail($"server refused the directory range: {ex.Message}");
        }

        var entries = ParseCentralDirectory(cd, out var broken);
        if (broken) return Fail("malformed central directory");
        return new ZipPreviewResult
        {
            Available = true,
            TotalEntries = (int)Math.Min(count, int.MaxValue),
            DirectoryBytes = cdSize,
            Entries = entries
        };
    }

    private static async Task<(long count, long size, long offset)?> TryReadZip64Async(
        HttpClient http, string url, byte[] tail, int eocd, CancellationToken ct)
    {
        // Zip64 EOCD locator sits 20 bytes before the classic EOCD.
        var locator = eocd - 20;
        if (locator < 0 || ReadU32(tail, locator) != Zip64LocatorSignature) return null;
        var eocd64Offset = (long)ReadU64(tail, locator + 8);
        byte[] record;
        try
        {
            record = await ReadRangeAsync(http, url, eocd64Offset, eocd64Offset + 55, ct);
        }
        catch
        {
            return null;
        }
        if (record.Length < 56 || ReadU32(record, 0) != Zip64EocdSignature) return null;
        return ((long)ReadU64(record, 32), (long)ReadU64(record, 40), (long)ReadU64(record, 48));
    }

    private static List<ZipEntryInfo> ParseCentralDirectory(byte[] dir, out bool broken)
    {
        broken = false;
        var entries = new List<ZipEntryInfo>();
        var p = 0;
        while (p + 46 <= dir.Length)
        {
            if (ReadU32(dir, p) != CentralEntrySignature) { broken = entries.Count > 0; break; }
            var flags = ReadU16(dir, p + 8);
            var method = ReadU16(dir, p + 10);
            var modTime = ReadU16(dir, p + 12);
            var modDate = ReadU16(dir, p + 14);
            var compressed = ReadU32(dir, p + 20);
            var uncompressed = ReadU32(dir, p + 24);
            var nameLen = ReadU16(dir, p + 28);
            var extraLen = ReadU16(dir, p + 30);
            var commentLen = ReadU16(dir, p + 32);
            if (p + 46 + nameLen > dir.Length) { broken = true; break; }
            // UTF-8 names are the norm (flag bit 11); legacy CP437 names decode
            // best-effort through UTF-8 replacement, never throwing.
            var name = Encoding.UTF8.GetString(dir, p + 46, nameLen).Replace('\\', '/');
            entries.Add(new ZipEntryInfo
            {
                Name = name,
                UncompressedSize = uncompressed,
                CompressedSize = compressed,
                Method = method,
                Modified = DosTimeToDate(modDate, modTime),
                IsDirectory = name.EndsWith('/')
            });
            if (entries.Count >= MaxEntries) break;
            p += 46 + nameLen + extraLen + commentLen;
        }
        return entries;
    }

    private static async Task<byte[]> ReadRangeAsync(HttpClient http, string url,
        long from, long to, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Range", $"bytes={from}-{to}");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var status = (int)response.StatusCode;
        if (status == 200 && from > 0)
            throw new HttpRequestException("server ignored the Range header");
        if (status is not (200 or 206))
            throw new HttpRequestException($"HTTP {status}");
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static int FindEocd(byte[] tail)
    {
        for (var i = tail.Length - EocdMinSize; i >= 0; i--)
        {
            if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x05 && tail[i + 3] == 0x06)
                return i;
        }
        return -1;
    }

    private static DateTimeOffset? DosTimeToDate(ushort date, ushort time)
    {
        var year = ((date >> 9) & 0x7F) + 1980;
        var month = (date >> 5) & 0x0F;
        var day = date & 0x1F;
        var hour = (time >> 11) & 0x1F;
        var minute = (time >> 5) & 0x3F;
        var second = (time & 0x1F) * 2;
        if (month is < 1 or > 12 || day is < 1 or > 31 || hour > 23 || minute > 59 || second > 59)
            return null;
        try
        {
            return new DateTimeOffset(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Local));
        }
        catch
        {
            return null;
        }
    }

    private static ushort ReadU16(byte[] b, int offset) =>
        (ushort)(b[offset] | (b[offset + 1] << 8));

    private static uint ReadU32(byte[] b, int offset) =>
        (uint)(b[offset] | (b[offset + 1] << 8) | (b[offset + 2] << 16) | (b[offset + 3] << 24));

    private static ulong ReadU64(byte[] b, int offset) =>
        ReadU32(b, offset) | ((ulong)ReadU32(b, offset + 4) << 32);

    private static ZipPreviewResult Fail(string error) => new() { Available = false, Error = error };
}
