using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>
/// Decodes thumbnails for the Grabber's thumbnails view.
///
/// Files the crawl already downloaded to disk are read straight from that
/// local copy - never re-fetched. Everything else is fetched one file at a
/// time, under a hard byte cap and per-request timeout, decoded to a ceiling
/// pixel size, and cached as a small PNG so re-opening the view performs no
/// network call at all. Every failure and every non-raster format ends in an
/// explicit placeholder, never a silent hole or a crash.
/// </summary>
public sealed class GrabberThumbnailLoader
{
    /// <summary>Per-file read cap: a thumbnail never justifies a big download.</summary>
    public const int MaxBytes = 512 * 1024;

    /// <summary>Decode ceiling; tiles are 126x94, so this is generous slack.</summary>
    public const int CeilingPixels = 256;

    /// <summary>Per-fetch timeout; a hung host must not freeze the view.</summary>
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(8);

    private readonly GrabberProject _project;

    public GrabberThumbnailLoader(GrabberProject project) => _project = project;

    /// <summary>Absolute cache folder for this project.</summary>
    public string CacheFolder => Path.Combine(
        GrabberProjectStore.Root, _project.Id, GrabberThumbnails.CacheFolderName);

    // CachePath is already relative to the project folder (thumbs/<hash>.png),
    // so it must be joined to the project root - not to CacheFolder - or the
    // folder name is repeated twice on disk.
    private string ResolveCache(string cachePath) =>
        Path.Combine(GrabberProjectStore.Root, _project.Id,
            cachePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Resolves thumbnails for <paramref name="plans"/>, updating each row.
    /// Returns a summary for the smoke: how many came from disk, how many were
    /// fetched, how many are placeholders, and whether the fetch cap held.
    /// </summary>
    public async Task<ThumbnailLoadSummary> HydrateAsync(
        IReadOnlyList<GrabberThumbnailPlan> plans,
        Func<GrabberThumbnailPlan, GrabberFileRow> rowFor,
        Func<System.Net.Http.HttpClient> clientFactory,
        CancellationToken cancellation = default)
    {
        var summary = new ThumbnailLoadSummary();
        foreach (var plan in plans)
        {
            if (cancellation.IsCancellationRequested) break;
            var row = rowFor(plan);
            if (row is null) continue;

            summary.Total++;
            if (plan.Source == ThumbnailSource.None)
            {
                row.ClearThumbnail(HintFor(plan));
                continue;
            }
            ImageSource? image = plan.Source == ThumbnailSource.Local
                ? TryDecodeLocal(plan.LocalPath, summary)
                : await TryFetchAndDecodeAsync(plan, clientFactory, summary, cancellation);
            if (image is null)
            {
                row.ClearThumbnail("Not available");
                summary.Placeholders++;
            }
            else
            {
                row.SetThumbnail(image);
                summary.Loaded++;
            }
        }
        return summary;
    }

    private ImageSource? TryDecodeLocal(string path, ThumbnailLoadSummary summary)
    {
        // The crawl stores the site-relative path; the file lives under the
        // project's save folder, so both spellings are accepted.
        var resolved = GrabberDialog.ResolveLocalPath(_project, path);
        try
        {
            var image = DecodeFromFile(resolved);
            if (image is not null)
            {
                summary.LocalReused++;
                return image;
            }
        }
        catch
        {
            // An unreadable local file is a placeholder, never a crash.
        }
        summary.Placeholders++;
        return null;
    }

    private async Task<ImageSource?> TryFetchAndDecodeAsync(
        GrabberThumbnailPlan plan,
        Func<System.Net.Http.HttpClient> clientFactory,
        ThumbnailLoadSummary summary,
        CancellationToken cancellation)
    {
        using var client = clientFactory();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(FetchTimeout);

        try
        {
            using var request = new System.Net.Http.HttpRequestMessage(
                System.Net.Http.HttpMethod.Get, plan.Url);
            using var response = await client.SendAsync(request,
                System.Net.Http.HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                summary.FetchFailures++;
                summary.Placeholders++;
                return null;
            }

            var declared = response.Content.Headers.ContentLength;
            if (declared is > MaxBytes)
            {
                summary.OversizeSkipped++;
                summary.Placeholders++;
                return null;
            }

            var bytes = response.Content.ReadAsByteArrayAsync(timeout.Token);
            var data = await bytes;
            if (data.Length == 0 || data.Length > MaxBytes)
            {
                summary.OversizeSkipped++;
                summary.Placeholders++;
                return null;
            }

            var image = DecodeFromBytes(data, out var rendered);
            if (image is null)
            {
                summary.FetchFailures++;
                summary.Placeholders++;
                return null;
            }

            summary.Fetched++;
            WriteCache(plan.CachePath, data);
            return image;
        }
        catch
        {
            summary.FetchFailures++;
            summary.Placeholders++;
            return null;
        }
    }

    /// <summary>Reads a cached PNG into memory. A miss returns null, never throws.</summary>
    public static byte[]? TryReadCacheFile(string cachePath) => GrabberThumbnails.TryReadCache(cachePath);

    /// <summary>Persists raw bytes for <paramref name="cachePath"/>, relative to the project cache folder.</summary>
    public void WriteCache(string cachePath, byte[] data)
    {
        if (string.IsNullOrEmpty(cachePath) || data.Length == 0) return;
        try
        {
            var full = ResolveCache(cachePath);
            var directory = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(full, data);
        }
        catch
        {
            // The cache is a pure optimisation; failures are silently ignored.
        }
    }

    /// <summary>Loads a cached PNG as an image, or null when it is absent/unreadable.</summary>
    public ImageSource? TryLoadCache(string cachePath)
    {
        var data = TryReadCacheFile(ResolveCache(cachePath));
        return data is null ? null : DecodeFromBytes(data, out _);
    }

    private static ImageSource? DecodeFromBytes(byte[] data, out bool rendered)
    {
        rendered = false;
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var frame = BitmapFrame.Create(stream,
                BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var image = ScaleToCeiling(frame);
            rendered = true;
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? DecodeFromFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapFrame.Create(stream,
                BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return ScaleToCeiling(frame);
        }
        catch
        {
            return null;
        }
    }

    // Tiles are small, so a large source is scaled once here and the result is
    // what WPF caches for redraws.
    private static BitmapFrame ScaleToCeiling(BitmapFrame frame)
    {
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width <= 0 || height <= 0) return frame;
        if (Math.Max(width, height) <= CeilingPixels) return frame;

        var scale = (double)CeilingPixels / Math.Max(width, height);
        var scaled = new TransformedBitmap(frame,
            new System.Windows.Media.ScaleTransform(scale, scale));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(scaled));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static string HintFor(GrabberThumbnailPlan plan) =>
        GrabberThumbnails.IsRasterImage(plan.FileName)
            ? "Preview unavailable"
            : "No preview for this format";
}

/// <summary>Result of one hydration pass.</summary>
public sealed class ThumbnailLoadSummary
{
    public int Total { get; set; }
    public int Loaded { get; set; }
    public int Placeholders { get; set; }
    public int LocalReused { get; set; }
    public int Fetched { get; set; }
    public int FetchFailures { get; set; }
    public int OversizeSkipped { get; set; }
}
