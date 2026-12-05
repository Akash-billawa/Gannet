using System.Security.Cryptography;
using System.Text;

namespace Gannet.Core.Grabber;

/// <summary>
/// Maps crawl URLs onto safe local paths. The Grabber's Step 2 option
/// "use original relative subfolders" means the folder layout mirrors the
/// site layout (for example /support/img/logo.png becomes support\img\logo.png).
/// Query variants of the same path get a short deterministic suffix so they
/// cannot overwrite each other.
/// </summary>
public static class GrabberPaths
{
    public const int MaxFileNameLength = 120;
    private const int MaxSegmentLength = 100;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CLOCK$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Returns the local relative path for a URL. When relative subfolders are
    /// off only the file name is returned. The result never contains a rooted
    /// path or traversal segment.
    /// </summary>
    public static string BuildRelativePath(string url, bool useRelativeSubfolders,
        bool isPage = false, string? fileNameOverride = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return SanitizeFileName(fileNameOverride ?? (isPage ? "index.html" : "file"));
        }

        var trailingSlash = uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal);
        var rawSegments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString)
            .ToList();

        string fileName;
        List<string> folderSegments;
        if (trailingSlash || rawSegments.Count == 0)
        {
            // A directory URL is stored as its index page. Keep the folder
            // segments that led to it.
            fileName = "index.html";
            folderSegments = rawSegments.Select(segment => SanitizeSegment(segment)).ToList();
        }
        else
        {
            fileName = SanitizeFileName(rawSegments[^1]);
            folderSegments = rawSegments
                .Take(rawSegments.Count - 1)
                .Select(segment => SanitizeSegment(segment))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(fileNameOverride))
        {
            fileName = SanitizeFileName(fileNameOverride!);
        }

        fileName = ClampFileName(fileName);
        if (!string.IsNullOrEmpty(uri.Query))
        {
            fileName = ClampFileName(AddQuerySuffix(fileName, uri.Query));
        }

        if (!useRelativeSubfolders) return fileName;

        var parts = new List<string>(folderSegments.Count + 1);
        parts.AddRange(folderSegments);
        parts.Add(fileName);
        return Path.Combine(parts.ToArray());
    }

    /// <summary>Returns a unique sibling name following the documented <c>name_2.ext</c> rule.</summary>
    public static string MakeUniqueFileName(string fileName, Func<string, bool> exists)
    {
        if (!exists(fileName)) return fileName;

        var extension = Path.GetExtension(fileName);
        if (extension.Length > 20) extension = "";
        var stem = extension.Length > 0
            ? fileName[..^extension.Length]
            : fileName;

        for (var index = 2; index < 10_000; index++)
        {
            var suffix = "_" + index;
            var candidate = WithSuffix(stem, suffix, extension);
            if (!exists(candidate)) return candidate;
        }

        return WithSuffix(stem, "_" + Guid.NewGuid().ToString("N"), extension);
    }

    // Clamps the stem so the numbering suffix survives; clamping the finished
    // name instead would drop "_2" from a maximum-length file name.
    private static string WithSuffix(string stem, string suffix, string extension)
    {
        var keep = Math.Max(1, MaxFileNameLength - extension.Length - suffix.Length);
        var trimmed = stem.Length > keep
            ? stem[..keep].TrimEnd().TrimEnd('.')
            : stem;
        if (trimmed.Length == 0) trimmed = "_";
        return trimmed + suffix + extension;
    }

    /// <summary>Joins a relative path to the output root and rejects escapes.</summary>
    public static string GetSafeFullPath(string root, string relativePath)
    {
        var rootFull = Path.GetFullPath(root);
        var combined = Path.GetFullPath(Path.Combine(rootFull, relativePath));
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Relative path '{relativePath}' escapes the output folder.", nameof(relativePath));
        }
        return combined;
    }

    /// <summary>Cleans one URL path segment so it is a legal Windows folder name.</summary>
    public static string SanitizeSegment(string segment, int maxLength = MaxSegmentLength)
    {
        if (string.IsNullOrEmpty(segment)) return "_";

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(segment.Length);
        foreach (var ch in segment)
        {
            builder.Append(ch < ' ' || Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.');
        if (cleaned.Length == 0) return "_";
        if (IsReserved(cleaned)) cleaned = "_" + cleaned;
        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd().TrimEnd('.');
            if (cleaned.Length == 0) return "_";
        }
        return cleaned;
    }

    /// <summary>Cleans a file name and preserves its extension while clamping length.</summary>
    public static string SanitizeFileName(string fileName)
    {
        var cleaned = SanitizeSegment(fileName, int.MaxValue);
        return ClampFileName(cleaned);
    }

    private static string ClampFileName(string fileName)
    {
        if (fileName.Length <= MaxFileNameLength) return fileName;

        var extension = Path.GetExtension(fileName);
        if (extension.Length > 20) extension = "";
        var stem = extension.Length > 0 ? fileName[..^extension.Length] : fileName;
        var keep = Math.Max(1, MaxFileNameLength - extension.Length);
        if (stem.Length > keep) stem = stem[..keep];
        return stem.TrimEnd().TrimEnd('.') + extension;
    }

    private static string AddQuerySuffix(string fileName, string query)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(query));
        var suffix = Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
        var extension = Path.GetExtension(fileName);
        if (extension.Length == 0 || extension.Length > 20) return $"{fileName}_{suffix}";
        var stem = fileName[..^extension.Length];
        return $"{stem}_{suffix}{extension}";
    }

    private static bool IsReserved(string name)
    {
        var dot = name.IndexOf('.');
        var stem = dot >= 0 ? name[..dot] : name;
        return ReservedNames.Contains(stem);
    }
}
