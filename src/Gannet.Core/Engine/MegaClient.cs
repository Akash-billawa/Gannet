using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

public enum MegaLinkKind
{
    File,
    Folder,
    FolderFile
}

public sealed record MegaLinkInfo(
    MegaLinkKind Kind,
    string RootId,
    byte[] KeyBytes,
    string RawKey,
    string? NodeId = null,
    string? SubFolderId = null,
    bool AsZip = false,
    IReadOnlyList<string>? SelectedNodeIds = null)
{
    public bool IsFolder => Kind is MegaLinkKind.Folder or MegaLinkKind.FolderFile;
    public bool HasSingleNode => Kind is MegaLinkKind.File or MegaLinkKind.FolderFile;

    public string CanonicalUrl => Kind switch
    {
        MegaLinkKind.File => $"https://mega.nz/file/{RootId}#{RawKey}",
        MegaLinkKind.FolderFile => $"https://mega.nz/folder/{RootId}#{RawKey}/file/{NodeId}",
        MegaLinkKind.Folder when AsZip || SelectedNodeIds is { Count: > 0 } || !string.IsNullOrWhiteSpace(SubFolderId) =>
            BuildFolderCanonicalUrl(),
        _ => $"https://mega.nz/folder/{RootId}#{RawKey}"
    };

    private string BuildFolderCanonicalUrl()
    {
        var qp = new List<string>();
        if (AsZip) qp.Add("mega_mode=zip");
        if (SelectedNodeIds is { Count: > 0 }) qp.Add("mega_sel=" + string.Join(',', SelectedNodeIds));
        var query = qp.Count > 0 ? "?" + string.Join('&', qp) : "";
        var sub = !string.IsNullOrWhiteSpace(SubFolderId) ? $"/folder/{SubFolderId}" : "";
        return $"https://mega.nz/folder/{RootId}{query}#{RawKey}{sub}";
    }
}

public sealed record MegaResolvedFile(
    string FileName,
    string RelativePath,
    long Size,
    byte[] AesKey16,
    byte[] Nonce8,
    string? DownloadUrl,
    string CanonicalUrl,
    string NodeId);

public sealed record MegaFolderContents(
    string FolderName,
    IReadOnlyList<MegaResolvedFile> Files);

/// <summary>
/// Parses MEGA share URLs, queries the public MEGA API, decrypts node keys/attributes
/// (AES-128-ECB/CBC), and performs seekable AES-128-CTR decryption on downloaded streams.
/// </summary>
public static class MegaClient
{
    private const string ApiEndpoint = "https://g.api.mega.co.nz/cs";
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

    private static readonly Regex FilePathRegex = new(
        @"^/(?:file|embed)/([A-Za-z0-9_-]{4,16})(?:/.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FolderPathRegex = new(
        @"^/folder/([A-Za-z0-9_-]{4,16})(?:/.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsMegaHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        return h is "mega.nz" or "www.mega.nz" or "mega.co.nz" or "www.mega.co.nz" or "mega.io" or "www.mega.io";
    }

    public static bool IsMegaFileUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
           && TryParseMegaUrl(uri, out var info)
           && info.HasSingleNode;

    public static bool TryParseMegaUrl(Uri? uri, out MegaLinkInfo info)
    {
        info = null!;
        if (uri is null || !uri.IsAbsoluteUri || !IsMegaHost(uri.Host)) return false;

        var frag = (uri.Fragment ?? "").TrimStart('#');
        if (string.IsNullOrWhiteSpace(frag)) return false;

        ParseQueryHints(uri.Query, out var asZip, out var selectedIds);

        // Legacy hash formats: #!id!key or #F!fid!fkey[!nid]
        if (frag.StartsWith('!'))
        {
            var parts = frag.Split('!', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && TryDecodeKey(parts[0], parts[1], expectedLen: 32, out var keyBytes))
            {
                info = new MegaLinkInfo(MegaLinkKind.File, parts[0], keyBytes, parts[1]);
                return true;
            }
            return false;
        }

        if (frag.StartsWith("F!", StringComparison.OrdinalIgnoreCase))
        {
            var parts = frag.Split('!', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && TryDecodeKey(parts[1], parts[2], expectedLen: 16, out var keyBytes))
            {
                var sub = parts.Length >= 4 ? parts[3] : null;
                info = new MegaLinkInfo(MegaLinkKind.Folder, parts[1], keyBytes, parts[2],
                    SubFolderId: sub, AsZip: asZip, SelectedNodeIds: selectedIds);
                return true;
            }
            return false;
        }

        // Modern /file/<id>#<key>
        var fileMatch = FilePathRegex.Match(uri.AbsolutePath);
        if (fileMatch.Success)
        {
            var id = fileMatch.Groups[1].Value;
            var rawKey = frag.Split(['/', '?', '&', '!'], 2)[0];
            if (TryDecodeKey(id, rawKey, expectedLen: 32, out var keyBytes))
            {
                info = new MegaLinkInfo(MegaLinkKind.File, id, keyBytes, rawKey);
                return true;
            }
            return false;
        }

        // Modern /folder/<fid>#<fkey>[/file/<nid>|/folder/<subId>]
        var folderMatch = FolderPathRegex.Match(uri.AbsolutePath);
        if (folderMatch.Success)
        {
            var folderId = folderMatch.Groups[1].Value;
            var fragParts = frag.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (fragParts.Length == 0) return false;
            var rawKey = fragParts[0];
            if (!TryDecodeKey(folderId, rawKey, expectedLen: 16, out var keyBytes)) return false;

            string? nodeId = null;
            string? subFolderId = null;
            if (fragParts.Length >= 3)
            {
                if (string.Equals(fragParts[1], "file", StringComparison.OrdinalIgnoreCase))
                    nodeId = fragParts[2];
                else if (string.Equals(fragParts[1], "folder", StringComparison.OrdinalIgnoreCase))
                    subFolderId = fragParts[2];
            }

            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                info = new MegaLinkInfo(MegaLinkKind.FolderFile, folderId, keyBytes, rawKey,
                    NodeId: nodeId, SubFolderId: subFolderId);
                return true;
            }

            info = new MegaLinkInfo(MegaLinkKind.Folder, folderId, keyBytes, rawKey,
                SubFolderId: subFolderId, AsZip: asZip, SelectedNodeIds: selectedIds);
            return true;
        }

        return false;
    }

    private static void ParseQueryHints(string? query, out bool asZip, out IReadOnlyList<string>? selectedIds)
    {
        asZip = false;
        selectedIds = null;
        if (string.IsNullOrWhiteSpace(query)) return;

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var k = Uri.UnescapeDataString(pair.Substring(0, eq));
            var v = Uri.UnescapeDataString(pair.Substring(eq + 1));
            if (string.Equals(k, "mega_mode", StringComparison.OrdinalIgnoreCase)
                && string.Equals(v, "zip", StringComparison.OrdinalIgnoreCase))
            {
                asZip = true;
            }
            else if (string.Equals(k, "mega_sel", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(v))
            {
                var ids = v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(id => id.Length is >= 4 and <= 16)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (ids.Length > 0) selectedIds = ids;
            }
        }
    }

    private static bool TryDecodeKey(string id, string rawKey, int expectedLen, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(rawKey)) return false;
        try
        {
            var decoded = Base64UrlDecode(rawKey);
            if (decoded.Length < expectedLen) return false;
            bytes = decoded.Length == expectedLen ? decoded : decoded.AsSpan(0, expectedLen).ToArray();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<MegaResolvedFile> ResolveFileAsync(
        HttpClient client, MegaLinkInfo link, CancellationToken ct = default)
    {
        if (link.Kind == MegaLinkKind.File)
        {
            DeriveFileKeyAndNonce(link.KeyBytes, out var aesKey, out var nonce8);
            var payload = JsonSerializer.Serialize(new[]
            {
                new { a = "g", g = 1, ssl = 2, p = link.RootId }
            });
            using var doc = await SendApiAsync(client, ApiEndpoint + "?id=1", payload, ct).ConfigureAwait(false);
            var first = doc.RootElement[0];
            ThrowIfApiError(first);

            var size = first.TryGetProperty("s", out var sEl) ? sEl.GetInt64() : -1L;
            var at = first.TryGetProperty("at", out var atEl) ? atEl.GetString() : null;
            var gUrl = first.TryGetProperty("g", out var gEl) ? gEl.GetString() : null;
            var name = !string.IsNullOrWhiteSpace(at) ? DecryptAttributesName(at, aesKey) : null;
            name = SanitizeFileNameOrFallback(name, $"mega_{link.RootId}");
            return new MegaResolvedFile(name, name, size, aesKey, nonce8, gUrl, link.CanonicalUrl, link.RootId);
        }

        if (link.Kind == MegaLinkKind.FolderFile && !string.IsNullOrWhiteSpace(link.NodeId))
        {
            var folder = await ResolveFolderAsync(client, link with { Kind = MegaLinkKind.Folder, SelectedNodeIds = null, AsZip = false }, ct)
                .ConfigureAwait(false);
            var target = folder.Files.FirstOrDefault(f => string.Equals(f.NodeId, link.NodeId, StringComparison.Ordinal));
            if (target is null)
            {
                throw new InvalidOperationException($"MEGA file node '{link.NodeId}' was not found in folder '{link.RootId}'.");
            }
            var gUrl = await GetFolderNodeDownloadUrlAsync(client, link.RootId, link.NodeId, ct).ConfigureAwait(false);
            return target with { DownloadUrl = gUrl };
        }

        throw new InvalidOperationException("URL points to a MEGA folder, not a single file.");
    }

    public static async Task<MegaFolderContents> ResolveFolderAsync(
        HttpClient client, MegaLinkInfo link, CancellationToken ct = default)
    {
        if (!link.IsFolder)
            throw new InvalidOperationException("Link is not a MEGA folder URL.");

        var payload = JsonSerializer.Serialize(new[]
        {
            new { a = "f", c = 1, r = 1 }
        });
        var url = $"{ApiEndpoint}?id=1&n={Uri.EscapeDataString(link.RootId)}";
        using var doc = await SendApiAsync(client, url, payload, ct).ConfigureAwait(false);
        var first = doc.RootElement[0];
        ThrowIfApiError(first);

        if (!first.TryGetProperty("f", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("MEGA folder response did not contain a file list.");
        }

        var folders = new Dictionary<string, (string ParentId, string Name)>(StringComparer.Ordinal);
        var rawFiles = new List<(string Id, string ParentId, string Name, long Size, byte[] AesKey, byte[] Nonce)>();

        foreach (var node in nodesEl.EnumerateArray())
        {
            var id = node.TryGetProperty("h", out var hEl) ? hEl.GetString() ?? "" : "";
            var parentId = node.TryGetProperty("p", out var pEl) ? pEl.GetString() ?? "" : "";
            var type = node.TryGetProperty("t", out var tEl) ? tEl.GetInt32() : -1;
            var kRaw = node.TryGetProperty("k", out var kEl) ? kEl.GetString() ?? "" : "";
            var aRaw = node.TryGetProperty("a", out var aEl) ? aEl.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(kRaw)) continue;

            var colon = kRaw.IndexOf(':');
            var encKeyB64 = colon >= 0 ? kRaw[(colon + 1)..] : kRaw;
            byte[] fullKey;
            try
            {
                fullKey = DecryptAesEcbNoPad(Base64UrlDecode(encKeyB64), link.KeyBytes);
            }
            catch
            {
                continue;
            }

            if (type == 1)
            {
                var folderKey = fullKey.Length >= 16 ? fullKey[..16] : link.KeyBytes;
                var name = SanitizeFileNameOrFallback(DecryptAttributesName(aRaw, folderKey), id);
                folders[id] = (parentId, name);
            }
            else if (type == 0 && fullKey.Length >= 32)
            {
                DeriveFileKeyAndNonce(fullKey, out var aesKey, out var nonce8);
                var size = node.TryGetProperty("s", out var sEl) ? sEl.GetInt64() : 0L;
                var name = SanitizeFileNameOrFallback(DecryptAttributesName(aRaw, aesKey), id);
                rawFiles.Add((id, parentId, name, size, aesKey, nonce8));
            }
        }

        string? rootFolderHandle = null;
        foreach (var kv in folders)
        {
            if (!folders.ContainsKey(kv.Value.ParentId))
            {
                rootFolderHandle = kv.Key;
                break;
            }
        }

        var scopeRootId = !string.IsNullOrWhiteSpace(link.SubFolderId) && folders.ContainsKey(link.SubFolderId)
            ? link.SubFolderId
            : rootFolderHandle;

        var rootName = scopeRootId is not null && folders.TryGetValue(scopeRootId, out var rootMeta)
            ? rootMeta.Name
            : $"mega_{link.RootId}";

        var selectedSet = link.SelectedNodeIds is { Count: > 0 }
            ? new HashSet<string>(link.SelectedNodeIds, StringComparer.Ordinal)
            : null;

        var files = new List<MegaResolvedFile>(rawFiles.Count);
        foreach (var file in rawFiles)
        {
            if (!TryBuildRelativePath(file.ParentId, file.Name, scopeRootId, folders, out var relPath, out var insideSubtree))
                continue;
            if (!string.IsNullOrWhiteSpace(link.SubFolderId) && !insideSubtree) continue;
            if (selectedSet is not null && !selectedSet.Contains(file.Id) && !IsAncestorSelected(file.ParentId, folders, selectedSet))
                continue;

            var itemUrl = $"https://mega.nz/folder/{link.RootId}#{link.RawKey}/file/{file.Id}";
            files.Add(new MegaResolvedFile(file.Name, relPath, file.Size, file.AesKey, file.Nonce, null, itemUrl, file.Id));
        }

        return new MegaFolderContents(rootName, files);
    }

    public static async Task<string> GetFolderNodeDownloadUrlAsync(
        HttpClient client, string folderId, string nodeId, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new[]
        {
            new { a = "g", g = 1, ssl = 2, n = nodeId }
        });
        var url = $"{ApiEndpoint}?id=2&n={Uri.EscapeDataString(folderId)}";
        using var doc = await SendApiAsync(client, url, payload, ct).ConfigureAwait(false);
        var first = doc.RootElement[0];
        ThrowIfApiError(first);
        var gUrl = first.TryGetProperty("g", out var gEl) ? gEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(gUrl))
            throw new InvalidOperationException("MEGA API did not return a download CDN URL.");
        return gUrl;
    }

    /// <summary>
    /// Decrypts a MEGA ciphertext buffer starting at exact stream byte offset using AES-128-CTR.
    /// Safe for resumed downloads at arbitrary offsets (block index = offset / 16).
    /// </summary>
    public static void DecryptCtr(
        Aes aes, byte[] nonce8, long byteOffset, ReadOnlySpan<byte> cipher, Span<byte> destination)
    {
        if (cipher.Length == 0) return;

        Span<byte> counterBlock = stackalloc byte[16];
        Span<byte> keystream = stackalloc byte[16];
        nonce8.AsSpan(0, 8).CopyTo(counterBlock);

        var blockIndex = (ulong)(byteOffset >> 4);
        var intraBlock = (int)(byteOffset & 15);
        var pos = 0;

        while (pos < cipher.Length)
        {
            BinaryPrimitives.WriteUInt64BigEndian(counterBlock[8..], blockIndex);
            aes.EncryptEcb(counterBlock, keystream, PaddingMode.None);

            for (var i = intraBlock; i < 16 && pos < cipher.Length; i++, pos++)
            {
                destination[pos] = (byte)(cipher[pos] ^ keystream[i]);
            }

            intraBlock = 0;
            blockIndex++;
        }
    }

    /// <summary>
    /// Streams and decrypts a resolved MEGA file from a given resume offset to the output stream.
    /// </summary>
    public static async Task<long> DownloadAndDecryptStreamAsync(
        HttpClient client,
        MegaResolvedFile file,
        Stream destination,
        long resumeOffset,
        Action<long, long>? onProgress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(file.DownloadUrl))
            throw new InvalidOperationException("Missing MEGA download URL.");

        var totalSize = file.Size;
        var offset = Math.Max(0L, resumeOffset);
        if (totalSize > 0 && offset >= totalSize) return offset;

        var requestUrl = offset > 0 && totalSize > 0
            ? $"{file.DownloadUrl}/{offset}-{totalSize - 1}"
            : file.DownloadUrl;

        using var req = new HttpRequestMessage(HttpMethod.Get, requestUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        if (totalSize <= 0 && resp.Content.Headers.ContentLength is > 0 && resp.Content.Headers.ContentLength is long cl)
            totalSize = offset + cl;

        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var aes = Aes.Create();
        aes.Key = file.AesKey16;

        var buf = new byte[64 << 10];
        var totalWritten = offset;
        onProgress?.Invoke(totalWritten, Math.Max(totalSize, totalWritten));

        while (true)
        {
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                netStream, buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            if (read <= 0) break;

            DecryptCtr(aes, file.Nonce8, totalWritten, buf.AsSpan(0, read), buf.AsSpan(0, read));
            await destination.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
            totalWritten += read;
            onProgress?.Invoke(totalWritten, totalSize > 0 ? totalSize : totalWritten);
        }

        await destination.FlushAsync(ct).ConfigureAwait(false);
        return totalWritten;
    }

    private static bool TryBuildRelativePath(
        string parentId,
        string fileName,
        string? scopeRootId,
        Dictionary<string, (string ParentId, string Name)> folders,
        out string relativePath,
        out bool insideSubtree)
    {
        var segments = new List<string> { fileName };
        var cur = parentId;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        insideSubtree = false;

        while (!string.IsNullOrEmpty(cur) && visited.Add(cur))
        {
            if (scopeRootId is not null && string.Equals(cur, scopeRootId, StringComparison.Ordinal))
            {
                insideSubtree = true;
                break;
            }
            if (!folders.TryGetValue(cur, out var meta)) break;
            segments.Add(meta.Name);
            cur = meta.ParentId;
        }

        if (scopeRootId is null) insideSubtree = true;
        segments.Reverse();
        relativePath = string.Join('/', segments);
        return !string.IsNullOrWhiteSpace(relativePath);
    }

    private static bool IsAncestorSelected(
        string parentId,
        Dictionary<string, (string ParentId, string Name)> folders,
        HashSet<string> selectedSet)
    {
        var cur = parentId;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(cur) && visited.Add(cur))
        {
            if (selectedSet.Contains(cur)) return true;
            if (!folders.TryGetValue(cur, out var meta)) break;
            cur = meta.ParentId;
        }
        return false;
    }

    private static async Task<JsonDocument> SendApiAsync(
        HttpClient client, string url, string jsonBody, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            doc.Dispose();
            throw new InvalidOperationException("MEGA API returned an unexpected response.");
        }
        if (doc.RootElement[0].ValueKind == JsonValueKind.Number)
        {
            var code = doc.RootElement[0].GetInt32();
            doc.Dispose();
            throw new InvalidOperationException(DescribeMegaError(code));
        }
        return doc;
    }

    private static void ThrowIfApiError(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Number)
        {
            throw new InvalidOperationException(DescribeMegaError(el.GetInt32()));
        }
    }

    private static string DescribeMegaError(int code) => code switch
    {
        -2 => "MEGA link is invalid (malformed ID or arguments).",
        -6 => "MEGA file or folder could not be accessed (too many requests, try again shortly).",
        -9 => "MEGA link was not found or has been removed.",
        -11 => "MEGA link requires access permissions.",
        -16 => "MEGA link was blocked or taken down.",
        -17 => "MEGA transfer quota exceeded.",
        _ => $"MEGA API error ({code})."
    };

    private static string? DecryptAttributesName(string? atBase64Url, byte[] aesKey16)
    {
        if (string.IsNullOrWhiteSpace(atBase64Url)) return null;
        try
        {
            var enc = Base64UrlDecode(atBase64Url);
            if (enc.Length == 0 || enc.Length % 16 != 0) return null;
            using var aes = Aes.Create();
            aes.Key = aesKey16;
            var dec = aes.DecryptCbc(enc, new byte[16], PaddingMode.None);
            var trimmed = Encoding.UTF8.GetString(dec).TrimEnd('\0');
            if (!trimmed.StartsWith("MEGA", StringComparison.Ordinal)) return null;
            var json = trimmed[4..].Trim();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("n", out var nEl) ? nEl.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] DecryptAesEcbNoPad(byte[] cipher, byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptEcb(cipher, PaddingMode.None);
    }

    public static void DeriveFileKeyAndNonce(byte[] full32Key, out byte[] aesKey16, out byte[] nonce8)
    {
        aesKey16 = new byte[16];
        for (var i = 0; i < 16; i++)
        {
            aesKey16[i] = (byte)(full32Key[i] ^ full32Key[i + 16]);
        }
        nonce8 = full32Key.AsSpan(16, 8).ToArray();
    }

    private static byte[] Base64UrlDecode(string raw)
    {
        var s = raw.Trim().Replace('-', '+').Replace('_', '/');
        var mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        else if (mod == 1) throw new FormatException("Invalid base64url length.");
        return Convert.FromBase64String(s);
    }

    private static string SanitizeFileNameOrFallback(string? name, string fallback)
    {
        var cleaned = DownloadResolver.SanitizeFileName(name ?? "")?.Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    public static string? GuessMimeType(string? fileName)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return ext switch
        {
            ".pdf" => "application/pdf",
            ".zip" => "application/zip",
            ".rar" => "application/vnd.rar",
            ".7z" => "application/x-7z-compressed",
            ".mp4" => "video/mp4",
            ".mkv" => "video/x-matroska",
            ".mp3" => "audio/mpeg",
            ".apk" => "application/vnd.android.package-archive",
            ".exe" => "application/vnd.microsoft.portable-executable",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "application/octet-stream"
        };
    }
}
