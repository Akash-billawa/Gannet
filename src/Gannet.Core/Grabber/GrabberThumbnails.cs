using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Gannet.Core.Grabber;

public enum ThumbnailSource
{
    /// <summary>Not an image file, so no thumbnail can exist.</summary>
    None,
    /// <summary>A raster image already downloaded to disk; reuse it with no network call.</summary>
    Local,
    /// <summary>An image that still has to be fetched under the caller's caps.</summary>
    Fetch
}

/// <summary>One row of the thumbnail plan the Shell renders.</summary>
public sealed class GrabberThumbnailPlan
{
    public required string Url { get; init; }
    public required string FileName { get; init; }
    public ThumbnailSource Source { get; set; }
    public string LocalPath { get; set; } = "";
    public string CachePath { get; set; } = "";
}

/// <summary>
/// Pure classification, cache-path and fetch-planning rules for the Site
/// Grabber thumbnails view. Everything here is deterministic and WPF-free, so
/// the Shell only has to render and fetch. Local files always win over network
/// fetches, and only Fetch entries count against the caller's cap.
/// </summary>
public static class GrabberThumbnails
{
    /// <summary>Extensions that are image files by MIME convention.</summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Raster: decodable by a standard image decoder into pixels.
        "jpg", "jpeg", "png", "gif", "bmp", "webp", "tif", "tiff", "avif",
        // Not raster (vector or icon): classified as images, never as fetches.
        "svg", "ico"
    };

    private static readonly HashSet<string> RasterExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "png", "gif", "bmp", "webp", "tif", "tiff", "avif"
    };

    /// <summary>Cache file names are fixed-length hashes; this is the folder name.</summary>
    public const string CacheFolderName = "thumbs";

    public static bool IsImageFile(string? fileNameOrUrl)
    {
        var extension = ExtensionOf(fileNameOrUrl);
        return extension.Length > 0 && ImageExtensions.Contains(extension);
    }

    /// <summary>
    /// True only for extensions a decoder can turn into pixels. SVG and ICO
    /// are images but stay placeholders, because rasterizing them needs an
    /// external renderer this app does not ship.
    /// </summary>
    public static bool IsRasterImage(string? fileNameOrUrl)
    {
        var extension = ExtensionOf(fileNameOrUrl);
        return extension.Length > 0 && RasterExtensions.Contains(extension);
    }

    /// <summary>
    /// Deterministic cache path for a URL: a SHA-256 hex name so query
    /// variants of the same path cannot overwrite each other, capped short so
    /// no path can approach the Windows limit.
    /// </summary>
    public static string ThumbnailCachePath(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) return "";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        var name = Convert.ToHexString(hash)[..20].ToLowerInvariant();
        return CacheFolderName + System.IO.Path.DirectorySeparatorChar + name + ".png";
    }

    /// <summary>
    /// Builds the thumbnail plan for the given crawl files. Files that exist on
    /// disk are marked Local and never fetched; non-images are None. At most
    /// <paramref name="maxFetches"/> files are marked Fetch - the rest get
    /// None-like placeholders so the grid still has one tile per row.
    /// </summary>
    public static IReadOnlyList<GrabberThumbnailPlan> Plan(
        IEnumerable<GrabberFile> files,
        int maxFetches,
        Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        exists ??= FileExists;

        var plans = new List<GrabberThumbnailPlan>();
        var fetches = 0;
        foreach (var file in files)
        {
            var url = file.Url ?? "";
            var plan = new GrabberThumbnailPlan
            {
                Url = url,
                FileName = file.FileName ?? "",
                CachePath = ThumbnailCachePath(url)
            };

            if (!IsRasterImage(file.FileName))
            {
                plan.Source = ThumbnailSource.None;
            }
            else if (!string.IsNullOrEmpty(file.LocalPath) && exists(file.LocalPath))
            {
                plan.Source = ThumbnailSource.Local;
                plan.LocalPath = file.LocalPath;
            }
            else if (fetches < Math.Max(0, maxFetches))
            {
                fetches++;
                plan.Source = ThumbnailSource.Fetch;
            }
            else
            {
                plan.Source = ThumbnailSource.None;
            }

            plans.Add(plan);
        }

        return plans;
    }

    /// <summary>Loads a cached thumbnail from disk. Missing cache is a placeholder, never a crash.</summary>
    public static byte[]? TryReadCache(string cacheFilePath)
    {
        if (string.IsNullOrEmpty(cacheFilePath)) return null;
        try
        {
            return File.ReadAllBytes(cacheFilePath);
        }
        catch
        {
            return null;
        }
    }

    private static bool FileExists(string path)
    {
        try
        {
            return System.IO.File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static string ExtensionOf(string? fileNameOrUrl)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrUrl)) return "";

        var text = fileNameOrUrl.Trim();
        // A URL may carry a query or fragment after the extension; a query can
        // also fake one ("?x=a.png"), so the file name part is what counts.
        var question = text.IndexOf('?');
        if (question >= 0) text = text[..question];
        var hash = text.IndexOf('#');
        if (hash >= 0) text = text[..hash];

        var extension = System.IO.Path.GetExtension(text);
        return extension.TrimStart('.');
    }
}
