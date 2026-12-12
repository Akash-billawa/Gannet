using System.Globalization;
using System.Text;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

// A single file listed by a .torrent's info dictionary. The 1-based Index is
// the index aria2 uses for --select-file and --index-out. Paths are
// display-only, '/'-joined relative components; nothing is ever written here.
public sealed class TorrentFileInfo
{
    public required int Index { get; init; }
    public required string Path { get; init; }
    public long Length { get; init; }
}

// Metadata-only view of a .torrent file. There is deliberately no torrent
// engine behind this type: no tracker request, peer discovery, or payload
// download exists in Gannet.
public sealed class TorrentPreviewResult
{
    public bool Available { get; init; }
    public string? Error { get; init; }
    public string Name { get; init; } = "";
    public long TotalSize { get; init; }
    public bool MultiFile { get; init; }
    public IReadOnlyList<TorrentFileInfo> Files { get; init; } = Array.Empty<TorrentFileInfo>();
    public string? Announce { get; init; }
    // BEP 12 tier list of announce URLs, tiers preserved in order (and URLs
    // intra-tier preserved). Empty when the descriptor carries no
    // announce-list key. Never reordered, deduplicated or flattened by Gannet.
    public IReadOnlyList<IReadOnlyList<string>> AnnounceList { get; init; } = Array.Empty<IReadOnlyList<string>>();
    public string? Comment { get; init; }
    public string? CreatedBy { get; init; }
    public DateTimeOffset? CreationDate { get; init; }
    // Piece verification material, taken verbatim from the info dictionary.
    // Both are optional: a descriptor that omits or mangles them still parses
    // (the payload can be downloaded and verified by aria2 itself), but the
    // local "is this file already the verified payload?" check is skipped.
    public long PieceLength { get; init; }
    public byte[]? Pieces { get; init; }
    // True when the torrent info dictionary contains private=i1e.
    public bool Private { get; init; }
    // Canonical BitTorrent v1 infohash: lowercase 40-char hex SHA-1 of the
    // bencoded info dictionary bytes (not the whole file).
    public string InfoHashHex { get; init; } = "";
}

// Strict, bounds-checked bencode reader for .torrent metadata. The parser
// rejects ambiguous or hostile input rather than guessing: duplicate keys,
// non-canonical integers, trailing bytes, invalid paths, and unbounded
// nesting all fail with a readable error instead of throwing.
public static class TorrentPreview
{
    // TASK 0.59 (Feature F18 / C3, spec page 3 / AT-04): the .torrent
    // metainfo size cap is 10 MiB. Raised from 4 MiB so the watch-folder
    // preflight, the descriptor cache and the preview all enforce the same
    // spec'd limit; every consumer and test derives from this constant.
    public const int MaxTorrentBytes = 10 << 20;
    public const int MaxNestingDepth = 64;
    public const int MaxFileCount = 50_000;
    private const int MaxContainerItems = 100_000;

    // File Info Preview gating for .torrent names: an http(s) target with a
    // metadata size inside the cap. Range support is deliberately irrelevant
    // because the preview is one capped GET, not a range-based container read.
    public static bool IsPreviewable(bool httpTarget, long totalSize) =>
        httpTarget && totalSize is >= 1 and <= MaxTorrentBytes;

    public static async Task<TorrentPreviewResult> FetchAsync(HttpClient http, string url,
        long totalSize, CancellationToken ct = default)
    {
        if (totalSize <= 0) return Fail("torrent file is empty");
        if (totalSize > MaxTorrentBytes)
            return Fail($"torrent file too large to preview ({totalSize:N0} bytes; limit {MaxTorrentBytes:N0})");

        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return Fail($"HTTP {(int)response.StatusCode} while fetching the torrent file");
            if (response.Content.Headers.ContentLength is { } advertised &&
                advertised > MaxTorrentBytes)
            {
                return Fail($"torrent file too large to preview ({advertised:N0} bytes; limit {MaxTorrentBytes:N0})");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream((int)Math.Min(totalSize, MaxTorrentBytes));
            var chunk = new byte[16 * 1024];
            while (true)
            {
                var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(stream, chunk, ct);
                if (read == 0) break;
                if (buffer.Length + read > MaxTorrentBytes)
                    return Fail($"torrent file is larger than the {MaxTorrentBytes:N0}-byte preview limit");
                buffer.Write(chunk, 0, read);
            }
            if (buffer.Length == 0) return Fail("torrent file is empty");
            return Parse(buffer.ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"could not fetch the torrent file: {ex.Message}");
        }
    }

    public static TorrentPreviewResult Parse(byte[] data)
    {
        if (data is null || data.Length == 0) return Fail("torrent file is empty");
        if (data.Length > MaxTorrentBytes)
            return Fail($"torrent file too large to preview ({data.Length:N0} bytes; limit {MaxTorrentBytes:N0})");

        try
        {
            var position = 0;
            var rootValue = ParseValue(data, ref position, 0);
            if (position != data.Length)
                return Fail("trailing bytes after the torrent metadata");
            if (rootValue is not Dictionary<string, object> root)
                return Fail("torrent root is not a dictionary");
            return BuildResult(root, ComputeInfoHash(data));
        }
        catch (TorrentFormatException ex)
        {
            return Fail(ex.Message);
        }
        catch (OverflowException)
        {
            return Fail("torrent metadata overflows a 64-bit size");
        }
    }

    private static TorrentPreviewResult BuildResult(Dictionary<string, object> root, string infoHash)
    {
        if (!root.TryGetValue("info", out var infoValue) ||
            infoValue is not Dictionary<string, object> info)
        {
            throw new TorrentFormatException("torrent is missing its info dictionary");
        }

        // TASK 0.45 (Feature F4 / A4, spec page 17): BitTorrent v2-only metainfo
        // carries meta version = 2 and NO non-empty v1 pieces byte string (or a
        // pieces value piece-length-inconsistent with the v1 layout). aria2 has
        // no v2 piece layer, so attempting it spins forever with no diagnostic.
        // Pure v2 -> deterministic refusal with the exact spec message. Hybrid
        // v1+v2 (valid non-empty pieces) parses normally.
        long? metaVersion = null;
        if (info.TryGetValue("meta version", out var metaVersionValue) && metaVersionValue is long mvi)
        {
            metaVersion = mvi;
        }
        if (metaVersion == 2)
        {
            var piecesBytes = info.TryGetValue("pieces", out var piecesValue) ? piecesValue as byte[] : null;
            if (piecesBytes is null || piecesBytes.Length == 0)
            {
                return Fail(BitTorrentV2Detector.NotSupportedMessage);
            }
        }

        var name = RequireString(info, "name");
        if (string.IsNullOrWhiteSpace(name))
            throw new TorrentFormatException("torrent info name is empty");

        var multiFile = info.ContainsKey("files");
        var files = new List<TorrentFileInfo>();
        long totalSize;

        if (multiFile)
        {
            if (info["files"] is not List<object> rawFiles)
                throw new TorrentFormatException("torrent info files is not a list");
            if (rawFiles.Count == 0)
                throw new TorrentFormatException("torrent file list is empty");
            if (rawFiles.Count > MaxFileCount)
                throw new TorrentFormatException(
                    $"torrent lists {rawFiles.Count:N0} files; the preview limit is {MaxFileCount:N0}");

            totalSize = 0;
            for (var i = 0; i < rawFiles.Count; i++)
            {
                if (rawFiles[i] is not Dictionary<string, object> file)
                    throw new TorrentFormatException("torrent file entry is not a dictionary");
                var length = RequireLength(file, "length");
                var path = RequirePath(file);
                files.Add(new TorrentFileInfo { Index = i + 1, Path = path, Length = length });
                totalSize = checked(totalSize + length);
            }
        }
        else
        {
            var length = RequireLength(info, "length");
            files.Add(new TorrentFileInfo { Index = 1, Path = name, Length = length });
            totalSize = length;
        }

        return new TorrentPreviewResult
        {
            Available = true,
            Name = name,
            TotalSize = totalSize,
            MultiFile = multiFile,
            Files = files,
            Announce = OptionalString(root, "announce"),
            AnnounceList = OptionalAnnounceList(root),
            Comment = OptionalString(root, "comment"),
            CreatedBy = OptionalString(root, "created by"),
            CreationDate = OptionalCreationDate(root),
            PieceLength = OptionalPieceLength(info),
            Pieces = OptionalPieces(info),
            Private = OptionalBool(info, "private"),
            InfoHashHex = infoHash
        };
    }

    private static object ParseValue(byte[] data, ref int position, int depth)
    {
        if (depth > MaxNestingDepth)
            throw new TorrentFormatException(
                $"torrent metadata is nested too deeply (limit {MaxNestingDepth})");
        if (position >= data.Length)
            throw new TorrentFormatException("truncated torrent metadata");

        var token = data[position];
        if (token == (byte)'i') return ParseInteger(data, ref position);
        if (token == (byte)'l') return ParseList(data, ref position, depth);
        if (token == (byte)'d') return ParseDictionary(data, ref position, depth);
        if (token is >= (byte)'0' and <= (byte)'9') return ParseByteString(data, ref position);
        throw new TorrentFormatException(
            $"unexpected bencode token 0x{token:x2} at byte {position}");
    }

    private static long ParseInteger(byte[] data, ref int position)
    {
        position++; // 'i'
        var start = position;
        while (position < data.Length && data[position] != (byte)'e')
        {
            position++;
            if (position - start > 20)
                throw new TorrentFormatException("bencoded integer is too long");
        }
        if (position >= data.Length)
            throw new TorrentFormatException("unterminated bencoded integer");

        var text = Encoding.ASCII.GetString(data, start, position - start);
        position++; // 'e'
        if (text.Length == 0) throw new TorrentFormatException("empty bencoded integer");
        var digits = text[0] == '-' ? text[1..] : text;
        if (digits.Length == 0) throw new TorrentFormatException("bencoded integer has no digits");
        if (digits.Length > 1 && digits[0] == '0')
            throw new TorrentFormatException("bencoded integer has a leading zero");
        if (digits.Length == 1 && digits[0] == '0' && text[0] == '-')
            throw new TorrentFormatException("bencoded integer is negative zero");
        foreach (var c in digits)
        {
            if (c is < '0' or > '9')
                throw new TorrentFormatException("bencoded integer contains a non-digit");
        }
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            throw new TorrentFormatException("bencoded integer overflows a 64-bit value");
        return value;
    }

    private static byte[] ParseByteString(byte[] data, ref int position)
    {
        var start = position;
        while (position < data.Length && data[position] != (byte)':')
        {
            if (data[position] is < (byte)'0' or > (byte)'9')
                throw new TorrentFormatException("bencoded string length is not a number");
            position++;
            if (position - start > 10)
                throw new TorrentFormatException("bencoded string length is too long");
        }
        if (position >= data.Length)
            throw new TorrentFormatException("unterminated bencoded string length");
        if (position == start)
            throw new TorrentFormatException("empty bencoded string length");

        var lengthText = Encoding.ASCII.GetString(data, start, position - start);
        position++; // ':'
        if (lengthText.Length > 1 && lengthText[0] == '0')
            throw new TorrentFormatException("bencoded string length has a leading zero");
        if (!int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length) ||
            length < 0)
        {
            throw new TorrentFormatException("bencoded string length is invalid");
        }
        if (length > data.Length - position)
            throw new TorrentFormatException("bencoded string runs past the end of the torrent");

        var bytes = new byte[length];
        Buffer.BlockCopy(data, position, bytes, 0, length);
        position += length;
        return bytes;
    }

    private static List<object> ParseList(byte[] data, ref int position, int depth)
    {
        position++; // 'l'
        var list = new List<object>();
        while (true)
        {
            if (position >= data.Length)
                throw new TorrentFormatException("unterminated bencoded list");
            if (data[position] == (byte)'e')
            {
                position++;
                return list;
            }
            if (list.Count >= MaxContainerItems)
                throw new TorrentFormatException(
                    $"bencoded list has more than {MaxContainerItems:N0} items");
            list.Add(ParseValue(data, ref position, depth + 1));
        }
    }

    private static Dictionary<string, object> ParseDictionary(byte[] data, ref int position, int depth)
    {
        position++; // 'd'
        var dict = new Dictionary<string, object>(StringComparer.Ordinal);
        while (true)
        {
            if (position >= data.Length)
                throw new TorrentFormatException("unterminated bencoded dictionary");
            if (data[position] == (byte)'e')
            {
                position++;
                return dict;
            }
            if (data[position] is < (byte)'0' or > (byte)'9')
                throw new TorrentFormatException("bencoded dictionary key is not a string");

            var keyBytes = ParseByteString(data, ref position);
            var key = Encoding.UTF8.GetString(keyBytes);
            if (dict.ContainsKey(key))
                throw new TorrentFormatException($"duplicate bencode dictionary key \"{key}\"");
            if (dict.Count >= MaxContainerItems)
                throw new TorrentFormatException(
                    $"bencoded dictionary has more than {MaxContainerItems:N0} keys");
            dict[key] = ParseValue(data, ref position, depth + 1);
        }
    }

    private static string RequireString(Dictionary<string, object> parent, string key)
    {
        if (!parent.TryGetValue(key, out var value) || value is not byte[] bytes)
            throw new TorrentFormatException($"torrent field \"{key}\" is missing or not a string");
        return Encoding.UTF8.GetString(bytes);
    }

    private static long RequireLength(Dictionary<string, object> parent, string key)
    {
        if (!parent.TryGetValue(key, out var value) || value is not long length)
            throw new TorrentFormatException($"torrent field \"{key}\" is missing or not an integer");
        if (length < 0)
            throw new TorrentFormatException($"torrent field \"{key}\" is negative");
        return length;
    }

    private static string RequirePath(Dictionary<string, object> file)
    {
        if (!file.TryGetValue("path", out var value) || value is not List<object> parts)
            throw new TorrentFormatException("torrent file path is missing or not a list");
        if (parts.Count == 0)
            throw new TorrentFormatException("torrent file path is empty");

        var clean = new List<string>(parts.Count);
        foreach (var raw in parts)
        {
            if (raw is not byte[] bytes)
                throw new TorrentFormatException("torrent file path component is not a string");
            var part = Encoding.UTF8.GetString(bytes);
            if (part.Length == 0)
                throw new TorrentFormatException("torrent file path contains an empty component");
            if (part is "." or "..")
                throw new TorrentFormatException("torrent file path contains a traversal component");
            if (part.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
                throw new TorrentFormatException("torrent file path component contains a separator or NUL");
            clean.Add(part);
        }
        return string.Join('/', clean);
    }

    private static string ComputeInfoHash(byte[] data)
    {
        try
        {
            if (data.Length < 3 || data[0] != 'd') return "";
            var position = 1;
            while (position < data.Length && data[position] != 'e')
            {
                var keyBytes = ParseByteString(data, ref position);
                var key = Encoding.UTF8.GetString(keyBytes);
                var start = position;
                ParseValue(data, ref position, 0);
                var end = position;
                if (string.Equals(key, "info", StringComparison.Ordinal))
                {
                    using var sha1 = System.Security.Cryptography.SHA1.Create();
                    return Convert.ToHexString(sha1.ComputeHash(data, start, end - start)).ToLowerInvariant();
                }
            }
        }
        catch (Exception)
        {
            // Parse() already validated the data; a missing info slice is not fatal.
        }
        return "";
    }

    private static long OptionalPieceLength(Dictionary<string, object> info)
    {
        if (!info.TryGetValue("piece length", out var value)) return 0;
        return value is long length && length > 0 ? length : 0;
    }

    private static byte[]? OptionalPieces(Dictionary<string, object> info)
    {
        if (!info.TryGetValue("pieces", out var value)) return null;
        return value is byte[] bytes && bytes.Length > 0 && bytes.Length % 20 == 0 ? bytes : null;
    }

    private static string? OptionalString(Dictionary<string, object> parent, string key)
    {
        if (!parent.TryGetValue(key, out var value)) return null;
        if (value is not byte[] bytes)
            throw new TorrentFormatException($"torrent field \"{key}\" is not a string");
        return Encoding.UTF8.GetString(bytes);
    }

    // BEP 12 multi-tier announce-list. Tiers are returned in the exact
    // order the descriptor carries them; URLs intra-tier are likewise
    // untouched. Malformed tier payloads are dropped (a tier with no
    // readable URLs carries no information); structure errors still throw.
    private static IReadOnlyList<IReadOnlyList<string>> OptionalAnnounceList(Dictionary<string, object> root)
    {
        if (!root.TryGetValue("announce-list", out var value)) return Array.Empty<IReadOnlyList<string>>();
        if (value is not List<object> rawTiers)
            throw new TorrentFormatException("torrent field \"announce-list\" is not a list");

        var tiers = new List<IReadOnlyList<string>>();
        foreach (var tierValue in rawTiers)
        {
            if (tierValue is not List<object> rawTier) continue;
            var urls = new List<string>();
            foreach (var entry in rawTier)
            {
                if (entry is byte[] bytes && bytes.Length > 0)
                    urls.Add(Encoding.UTF8.GetString(bytes));
            }
            tiers.Add(urls);
        }

        return tiers;
    }

    private static DateTimeOffset? OptionalCreationDate(Dictionary<string, object> parent)
    {
        if (!parent.TryGetValue("creation date", out var value)) return null;
        if (value is not long seconds)
            throw new TorrentFormatException("torrent field \"creation date\" is not an integer");
        if (seconds < 0 || seconds > 253402300799) return null;
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static bool OptionalBool(Dictionary<string, object> parent, string key)
    {
        if (!parent.TryGetValue(key, out var value)) return false;
        return value is long boolean && boolean == 1;
    }

    private static TorrentPreviewResult Fail(string error) => new() { Available = false, Error = error };

    private sealed class TorrentFormatException(string message) : Exception(message);
}
