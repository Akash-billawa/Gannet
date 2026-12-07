namespace Gannet.Core.Models;

/// <summary>
/// Automatic capture policy for browser/clipboard intakes (IDM Options -> File types):
/// the file extensions Gannet may take over without an explicit user action, plus
/// site and address exclusions. Explicit actions (context menu, media panel,
/// manual Add URL, drag-and-drop, command line) bypass this policy.
/// </summary>
public sealed class CaptureRuleSet
{
    private static readonly string[] LegacyDefaultFileTypes =
    {
        "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
        "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
        "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3",
        "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso",
        "exe", "msi", "msix", "appx", "apk", "dmg", "pkg", "deb", "rpm", "torrent"
    };

    // Mirrors the connector's built-in list. Keeping it here lets the shell apply
    // the same policy to clipboard URLs, which have no browser MIME metadata.
    public static IReadOnlyList<string> DefaultFileTypes { get; } = new[]
    {
        "mp4", "webm", "mkv", "mov", "m4v", "avi", "flv", "wmv", "ts", "ogv",
        "mp3", "m4a", "aac", "opus", "ogg", "oga", "wav", "flac", "wma",
        "srt", "vtt", "sub", "ass", "ttml", "dfxp", "lrc",
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "epub", "mobi", "azw3", "csv",
        "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "iso", "cab", "z",
        "exe", "msi", "msix", "appx", "apk", "xapk", "apkm", "dmg", "pkg", "deb", "rpm", "torrent",
        "jar", "bin", "img",
        "jpg", "jpeg", "png", "gif", "webp", "svg", "bmp", "ico", "tif", "tiff", "avif", "heic", "heif",
        "woff", "woff2", "ttf", "otf", "eot"
    };

    public static IReadOnlyList<string> AddedDefaultFileTypes { get; } =
        DefaultFileTypes.Where(t => !LegacyDefaultFileTypes.Contains(t, StringComparer.OrdinalIgnoreCase)).ToArray();

    public static bool AddMissingDefaultFileTypes(List<string>? fileTypes)
    {
        if (fileTypes is null || fileTypes.Count == 0) return false;
        var added = false;
        foreach (var type in AddedDefaultFileTypes)
        {
            if (!fileTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                fileTypes.Add(type);
                added = true;
            }
        }
        return added;
    }

    private static readonly Dictionary<string, string> MimeTypeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/zip"] = "zip",
        ["application/x-zip"] = "zip",
        ["application/x-zip-compressed"] = "zip",
        ["application/x-rar"] = "rar",
        ["application/x-rar-compressed"] = "rar",
        ["application/vnd.rar"] = "rar",
        ["application/x-7z-compressed"] = "7z",
        ["application/x-tar"] = "tar",
        ["application/gzip"] = "gz",
        ["application/x-gzip"] = "gz",
        ["application/x-bzip2"] = "bz2",
        ["application/x-xz"] = "xz",
        ["application/x-iso9660-image"] = "iso",
        ["application/pdf"] = "pdf",
        ["application/msword"] = "doc",
        ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = "docx",
        ["application/vnd.ms-excel"] = "xls",
        ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = "xlsx",
        ["application/vnd.ms-powerpoint"] = "ppt",
        ["application/vnd.openxmlformats-officedocument.presentationml.presentation"] = "pptx",
        ["application/epub+zip"] = "epub",
        ["application/x-mobipocket-ebook"] = "mobi",
        ["application/vnd.amazon.ebook"] = "azw3",
        ["application/x-msdownload"] = "exe",
        ["application/x-msdos-program"] = "exe",
        ["application/x-msi"] = "msi",
        ["application/vnd.android.package-archive"] = "apk",
        ["application/x-apple-diskimage"] = "dmg",
        ["application/x-bittorrent"] = "torrent",
        ["text/plain"] = "txt",
        ["text/vtt"] = "vtt",
        ["application/x-subrip"] = "srt",
        ["video/mp4"] = "mp4",
        ["video/webm"] = "webm",
        ["video/x-matroska"] = "mkv",
        ["video/quicktime"] = "mov",
        ["video/x-m4v"] = "m4v",
        ["video/x-msvideo"] = "avi",
        ["video/x-flv"] = "flv",
        ["video/x-ms-wmv"] = "wmv",
        ["video/mp2t"] = "ts",
        ["video/ogg"] = "ogv",
        ["audio/mpeg"] = "mp3",
        ["audio/mp4"] = "m4a",
        ["audio/aac"] = "aac",
        ["audio/opus"] = "opus",
        ["audio/ogg"] = "ogg",
        ["audio/wav"] = "wav",
        ["audio/x-wav"] = "wav",
        ["audio/flac"] = "flac",
        ["audio/x-ms-wma"] = "wma",
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
        ["image/gif"] = "gif",
        ["image/svg+xml"] = "svg",
        ["image/bmp"] = "bmp",
        ["image/x-icon"] = "ico",
        ["image/vnd.microsoft.icon"] = "ico",
        ["image/tiff"] = "tif",
        ["image/avif"] = "avif",
        ["image/heic"] = "heic",
        ["image/heif"] = "heif",
        ["font/woff"] = "woff",
        ["font/woff2"] = "woff2",
        ["font/ttf"] = "ttf",
        ["font/otf"] = "otf",
        ["application/font-woff"] = "woff",
        ["application/x-font-woff"] = "woff",
        ["application/x-font-ttf"] = "ttf",
        ["application/x-font-truetype"] = "ttf",
        ["application/x-font-opentype"] = "otf",
        ["application/vnd.ms-fontobject"] = "eot",
        ["application/font-sfnt"] = "ttf",
        ["text/csv"] = "csv",
        ["application/csv"] = "csv",
        ["application/java-archive"] = "jar",
        ["application/vnd.ms-cab-compressed"] = "cab"
    };

    public List<string> FileTypes { get; set; } = DefaultFileTypes.ToList();
    public List<string> ExcludedSites { get; set; } = new();
    public List<string> ExcludedAddresses { get; set; } = new();

    /// <summary>Normalizes one extension token: ".ZIP" -> "zip", "*.tar" -> "tar".</summary>
    public static string NormalizeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var value = raw.Trim().TrimStart('*', '.').ToLowerInvariant();
        if (value.Length is 0 or > 16) return "";
        if (!char.IsLetterOrDigit(value[0])) return "";
        foreach (var ch in value)
        {
            if (!char.IsLetterOrDigit(ch) && ch is not ('+' or '_' or '-')) return "";
        }
        return value;
    }

    public static List<string> ParseTypes(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var token in text.Split(new[] { ' ', '\t', '\r', '\n', ',', ';' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var type = NormalizeType(token);
            if (type.Length > 0 && !result.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(type);
            }
        }
        return result;
    }

    public static List<string> ParsePatterns(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var token in text.Split(new[] { ' ', '\t', '\r', '\n', ',', ';' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var pattern = NormalizePattern(token);
            if (pattern.Length > 0 && !result.Contains(pattern, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(pattern);
            }
        }
        return result;
    }

    public static string NormalizeSite(string? raw)
    {
        var value = NormalizePattern(raw);
        if (value.Length == 0) return "";
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) value = value[(scheme + 3)..];
        var slash = value.IndexOfAny(new[] { '/', '\\' });
        if (slash >= 0) value = value[..slash];
        var at = value.LastIndexOf('@');
        if (at >= 0) value = value[(at + 1)..];
        var colon = value.IndexOf(':');
        if (colon >= 0) value = value[..colon];
        return value.Trim('.', ' ');
    }

    public static string NormalizeAddress(string? raw)
    {
        var value = NormalizePattern(raw);
        return value.TrimEnd('/');
    }

    private static string NormalizePattern(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var value = raw.Trim().ToLowerInvariant();
        return value.Length > 512 ? "" : value;
    }

    public static string ExtensionFromMime(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime)) return "";
        var value = mime.Split(';')[0].Trim();
        return MimeTypeMap.TryGetValue(value, out var ext) ? ext : "";
    }

    public static string ExtensionFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var value = name.Trim();
        var slash = value.LastIndexOfAny(new[] { '/', '\\' });
        if (slash >= 0) value = value[(slash + 1)..];
        var query = value.IndexOfAny(new[] { '?', '#' });
        if (query >= 0) value = value[..query];
        var dot = value.LastIndexOf('.');
        if (dot < 0 || dot == value.Length - 1) return "";
        return NormalizeType(value[(dot + 1)..]);
    }

    public static string ExtensionFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return "";
        return ExtensionFromName(uri.AbsolutePath);
    }

    public bool IsFileTypeAllowed(string? url, string? suggestedName = null, string? mime = null)
    {
        var type = ExtensionFromName(suggestedName);
        if (type.Length == 0) type = ExtensionFromUrl(url);
        if (type.Length == 0) type = ExtensionFromMime(mime);
        if (type.Length == 0) return false;
        return FileTypes.Any(t => string.Equals(NormalizeType(t), type, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsSiteExcluded(Uri uri)
    {
        if (ExcludedSites is not { Count: > 0 }) return false;
        var host = uri.Host.TrimEnd('.');
        if (host.Length == 0) return false;
        foreach (var raw in ExcludedSites)
        {
            var pattern = NormalizeSite(raw);
            if (pattern.Length > 0 && HostMatches(pattern, host)) return true;
        }
        return false;
    }

    public bool IsAddressExcluded(Uri uri)
    {
        if (ExcludedAddresses is not { Count: > 0 }) return false;
        var url = uri.AbsoluteUri;
        foreach (var raw in ExcludedAddresses)
        {
            var pattern = NormalizeAddress(raw);
            if (pattern.Length == 0) continue;
            if (pattern.Contains('*') || pattern.Contains('?'))
            {
                // The UI describes address patterns as URL fragments, so a
                // wildcard pattern may match anywhere in the URL. Anchored
                // full-URL patterns such as "https://host/private/*" still
                // match because the leading/trailing stars are optional.
                if (WildcardMatch(pattern, url) || WildcardMatch("*" + pattern + "*", url)) return true;
            }
            else if (url.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True when an automatic intake (browser takeover, clipboard) should accept
    /// the URL. Explicit user actions must not call this gate.
    /// </summary>
    public bool IsAutomaticCaptureAllowed(string? url, string? suggestedName = null, string? mime = null)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")) return false;
        if (IsSiteExcluded(uri) || IsAddressExcluded(uri)) return false;
        return IsFileTypeAllowed(uri.AbsoluteUri, suggestedName, mime);
    }

    public static bool HostMatches(string pattern, string host)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(host)) return false;
        var normalized = NormalizeSite(pattern);
        var target = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalized.Length == 0) return false;
        if (normalized == "*") return true;
        if (!normalized.Contains('*') && !normalized.Contains('?'))
        {
            return target == normalized || target.EndsWith("." + normalized, StringComparison.Ordinal);
        }
        if (normalized.StartsWith("*.", StringComparison.Ordinal))
        {
            var root = normalized[2..];
            if (target == root || target.EndsWith("." + root, StringComparison.Ordinal)) return true;
        }
        return WildcardMatch(normalized, target);
    }

    public static bool WildcardMatch(string pattern, string value)
    {
        if (pattern.Length == 0) return value.Length == 0;
        var p = 0;
        var v = 0;
        var star = -1;
        var mark = 0;
        while (v < value.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == value[v]))
            {
                p++;
                v++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = v;
            }
            else if (star >= 0)
            {
                p = star + 1;
                v = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
