namespace Gannet.Core.Grabber;

/// <summary>
/// Remote metadata recorded for one downloaded Grabber file. Periodic
/// synchronization compares a fresh crawl against this stamp, not against the
/// local file's timestamp (a local timestamp is the download time, not the
/// server's modification time).
/// </summary>
public sealed record GrabberFileStamp(
    long? Size,
    string LastModified,
    string ETag,
    string LocalPath);

/// <summary>
/// Per-project synchronization stamps, keyed by the crawler's absolute URL.
/// The file lives beside the explore result as grabber/&lt;id&gt;.sync.json so a
/// project can be reset by deleting its two data files.
/// </summary>
public sealed class GrabberSyncManifest
{
    public int Version { get; set; } = 1;
    public Dictionary<string, GrabberFileStamp> Files { get; set; } = new();

    public GrabberFileStamp? Find(string url)
        => Files is not null && Files.TryGetValue(url, out var stamp) ? stamp : null;

    public void Set(string url, GrabberFileStamp stamp)
    {
        Files ??= new Dictionary<string, GrabberFileStamp>();
        Files[url] = stamp;
    }
}

/// <summary>
/// Change detection for periodic synchronization. A missing local file always
/// downloads. With a recorded stamp, a changed remote size, ETag, or
/// Last-Modified value means the file changed. Without a stamp, only the size
/// can be compared; equal size is treated as unchanged and the next pass seeds
/// the stamp. Unknown remote sizes are treated as changed so a sync never
/// silently skips a file it cannot verify.
/// </summary>
public static class GrabberSync
{
    public static GrabberFileStamp Stamp(GrabberFile file, string localPath) => new(
        file.Size,
        file.LastModified ?? "",
        file.ETag ?? "",
        localPath ?? "");

    public static bool NeedsDownload(GrabberFile file, string localPath, long localSize,
        GrabberFileStamp? previous)
    {
        if (file.Size is null) return true;
        if (previous is null) return file.Size.Value != localSize;
        if (!string.Equals(NormalizePath(previous.LocalPath), NormalizePath(localPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (previous.Size != file.Size) return true;

        var previousValidators = !string.IsNullOrEmpty(previous.LastModified)
            || !string.IsNullOrEmpty(previous.ETag);
        var currentValidators = !string.IsNullOrEmpty(file.LastModified)
            || !string.IsNullOrEmpty(file.ETag);

        // A server that suddenly drops its validators leaves the change state
        // unverifiable; download once so the stamp can be rebuilt.
        if (previousValidators && !currentValidators) return true;

        if (!string.IsNullOrEmpty(previous.ETag) && !string.IsNullOrEmpty(file.ETag)
            && !string.Equals(previous.ETag, file.ETag, StringComparison.Ordinal))
        {
            return true;
        }
        if (!string.IsNullOrEmpty(previous.LastModified) && !string.IsNullOrEmpty(file.LastModified)
            && !string.Equals(previous.LastModified, file.LastModified, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static string NormalizePath(string path)
        => string.IsNullOrWhiteSpace(path) ? "" : path.Replace('\\', '/').Trim('/');
}
