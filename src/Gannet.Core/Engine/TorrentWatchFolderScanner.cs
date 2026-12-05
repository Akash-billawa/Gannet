using System.Text;

namespace Gannet.Core.Engine;

// TASK 0.59 (Feature F18 / C3, spec pages 3, 4, 11, 17, 20, 24 / AT-04, AT-06,
// AT-08, AT-11, F4): watch folder for .torrent files.
//
// Deterministic, pure scanner used by the Shell watch controller. The scan:
//   * enumerates *.torrent candidates only (top directory, non-recursive);
//     ".torrent.imported", ".torrent.invalid", ".aria2" and ".part" files are
//     skipped by construction;
//   * skips files that are empty or still locked by a writer (retried on the
//     next tick, never quarantined for a transient lock);
//   * enforces the 10 MiB metainfo cap (AT-04) and parses strictly through
//     TorrentPreview.Parse (strict bencode, traversal rejection, BitTorrent
//     v2-only refusal "Not supported by the download engine" — F4);
//   * refuses duplicate infohashes that already have a row in any state
//     (AT-06): the file is renamed to <name>.torrent.imported and reported
//     as DuplicateSkipped, never as a second row;
//   * invokes onValidCandidate exactly once per valid new descriptor (the
//     caller caches the descriptor in TorrentDescriptorStore, creates the
//     row targeting the default torrent payload directory and stamps the
//     private flag), then renames the file in place to
//     <name>.torrent.imported (with a numeric collision suffix);
//   * quarantines malformed / v2-only descriptors to
//     <name>.torrent.invalid so they are never retried endlessly;
//   * emits one deterministic audit line per processed file when a sink is
//     supplied. Audit lines never contain payload paths beyond the bare
//     file name, and tracker URLs inside the descriptor are never logged.
//
// The scanner never throws: every failure is converted to a result row.
public enum WatchFolderFileStatus
{
    // Valid descriptor, ingest callback accepted it, file renamed .imported.
    Ingested = 0,
    // Infohash already present in the caller's row set; no row created.
    DuplicateSkipped = 1,
    // Malformed / oversize / v2-only / ingest declined; file renamed
    // (or left in place when the ingest callback itself failed) and the
    // reason is recorded. Callers must not treat this as retriable.
    Rejected = 2,
}

public sealed record WatchFolderFileResult(
    WatchFolderFileStatus Status,
    string FileName,
    string? InfoHash = null,
    string? Reason = null);

public sealed record TorrentWatchIngestCandidate(
    string SourceFilePath,
    string FileName,
    byte[] Bytes,
    TorrentPreviewResult Preview);

public sealed record WatchFolderScanSummary(
    IReadOnlyList<WatchFolderFileResult> Files)
{
    public int Ingested => Count(WatchFolderFileStatus.Ingested);
    public int DuplicatesSkipped => Count(WatchFolderFileStatus.DuplicateSkipped);
    public int Rejected => Count(WatchFolderFileStatus.Rejected);
    private int Count(WatchFolderFileStatus s)
    {
        var n = 0;
        foreach (var f in Files)
        {
            if (f.Status == s) n++;
        }
        return n;
    }
}

public static class TorrentWatchFolderScanner
{
    // AT-04: 10 MiB metainfo cap. Same source as TorrentPreview.MaxTorrentBytes
    // so the watch folder can never admit a descriptor the engine would refuse.
    public const int MaxMetainfoBytes = TorrentPreview.MaxTorrentBytes;

    public const string ImportedSuffix = ".imported";
    public const string InvalidSuffix = ".invalid";
    private const string TorrentExtension = ".torrent";

    public static IReadOnlyList<WatchFolderFileResult> ScanAndProcessDirectory(
        string? watchFolderPath,
        IReadOnlySet<string>? existingRowInfoHashes,
        Func<TorrentWatchIngestCandidate, bool>? onValidCandidate,
        Action<string>? audit = null)
        => ScanAndProcessDirectoryDetailed(watchFolderPath, existingRowInfoHashes, onValidCandidate, audit).Files;

    public static WatchFolderScanSummary ScanAndProcessDirectoryDetailed(
        string? watchFolderPath,
        IReadOnlySet<string>? existingRowInfoHashes,
        Func<TorrentWatchIngestCandidate, bool>? onValidCandidate,
        Action<string>? audit = null)
    {
        var results = new List<WatchFolderFileResult>();
        if (string.IsNullOrWhiteSpace(watchFolderPath) || !Path.IsPathFullyQualified(watchFolderPath))
        {
            return new WatchFolderScanSummary(results);
        }

        var root = Path.GetFullPath(watchFolderPath);
        if (!Directory.Exists(root))
        {
            return new WatchFolderScanSummary(results);
        }

        // Local mutable view so several descriptors in the same batch (and the
        // rest of the scan) observe infohashes ingested moments earlier.
        var seen = existingRowInfoHashes is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(
                existingRowInfoHashes.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(root, "*" + TorrentExtension, SearchOption.TopDirectoryOnly);
        }
        catch (Exception)
        {
            return new WatchFolderScanSummary(results);
        }

        foreach (var file in candidates)
        {
            try
            {
                var name = Path.GetFileName(file);
                if (!name.EndsWith(TorrentExtension, StringComparison.OrdinalIgnoreCase))
                {
                    continue; // .torrent.imported / .torrent.invalid / *.aria2 / *.part
                }

                long length;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    continue; // transient; next tick retries
                }

                if (length <= 0)
                {
                    continue; // not-yet-written file from an in-flight copy
                }

                if (length > MaxMetainfoBytes)
                {
                    var reason = $"torrent file too large ({length:N0} bytes; limit {MaxMetainfoBytes:N0})";
                    results.Add(Quarantine(file, name, WatchFolderFileStatus.Rejected, reason, null, audit));
                    continue;
                }

                byte[] bytes;
                try
                {
                    // FileShare.Read lets a same-user browser that still holds
                    // a read handle finish; an exclusive writer blocks us and
                    // we simply retry next tick.
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                    using var buffer = new MemoryStream((int)Math.Min(length, MaxMetainfoBytes));
                    stream.CopyTo(buffer);
                    bytes = buffer.ToArray();
                }
                catch (IOException)
                {
                    continue; // locked by a writer right now; next tick retries
                }
                catch (UnauthorizedAccessException)
                {
                    results.Add(Quarantine(file, name, WatchFolderFileStatus.Rejected, "access denied", null, audit));
                    continue;
                }

                var preview = TorrentPreview.Parse(bytes);
                if (!preview.Available)
                {
                    var reason = preview.Error ?? "torrent file is not valid";
                    results.Add(Quarantine(file, name, WatchFolderFileStatus.Rejected, reason, null, audit));
                    continue;
                }

                var infoHash = NormalizeInfoHash(preview.InfoHashHex)!;
                if (seen.Contains(infoHash))
                {
                    if (!TryRenameUnique(file, ImportedSuffix, out _))
                    {
                        results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Rejected, name, infoHash, "file rename failed; leaving for retry"));
                        continue;
                    }

                    audit?.Invoke($"watch-folder-duplicate-skipped: file={name} infohash={infoHash}");
                    results.Add(new WatchFolderFileResult(WatchFolderFileStatus.DuplicateSkipped, name, infoHash));
                    continue;
                }

                var candidate = new TorrentWatchIngestCandidate(file, name, bytes, preview);
                bool accepted;
                try
                {
                    accepted = onValidCandidate?.Invoke(candidate) ?? false;
                }
                catch (Exception ex)
                {
                    // The file is left in place so the next tick can retry a
                    // transient failure (e.g. engine not up yet). No rename,
                    // no infinite retry outside the normal poll cadence.
                    audit?.Invoke($"watch-folder-ingest-error: file={name} reason={OneLine(ex.Message)}");
                    results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Rejected, name, infoHash, $"ingest failed: {OneLine(ex.Message)}"));
                    continue;
                }

                if (!accepted)
                {
                    audit?.Invoke($"watch-folder-ingest-error: file={name} reason=candidate declined");
                    results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Rejected, name, infoHash, "ingest declined the candidate"));
                    continue;
                }

                seen.Add(infoHash);
                if (!TryRenameUnique(file, ImportedSuffix, out _))
                {
                    // The row exists; the leftover file is harmless but must
                    // not be re-ingested: it is renamed by the next scan only
                    // after the rename succeeds. Report honestly.
                    audit?.Invoke($"watch-folder-ingested: file={name} infohash={infoHash} private={preview.Private.ToString().ToLowerInvariant()} rename=failed");
                    results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Ingested, name, infoHash));
                    continue;
                }

                audit?.Invoke($"watch-folder-ingested: file={name} infohash={infoHash} private={preview.Private.ToString().ToLowerInvariant()}");
                results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Ingested, name, infoHash));
            }
            catch (Exception ex)
            {
                // Absolute containment: one bad candidate must never break the
                // scan (or the watcher's poll) for the rest of the folder.
                var name = Path.GetFileName(file) ?? file;
                audit?.Invoke($"watch-folder-rejected: file={name} reason={OneLine(ex.Message)}");
                results.Add(new WatchFolderFileResult(WatchFolderFileStatus.Rejected, name, null, OneLine(ex.Message)));
            }
        }

        return new WatchFolderScanSummary(results);
    }

    private static WatchFolderFileResult Quarantine(
        string file,
        string name,
        WatchFolderFileStatus status,
        string reason,
        string? infoHash,
        Action<string>? audit)
    {
        TryRenameUnique(file, InvalidSuffix, out _);
        var oneLine = OneLine(reason);
        audit?.Invoke($"watch-folder-rejected: file={name} reason={oneLine}");
        return new WatchFolderFileResult(status, name, infoHash, oneLine);
    }

    private static string? NormalizeInfoHash(string? infoHash)
        => string.IsNullOrWhiteSpace(infoHash) ? null : infoHash.Trim().ToLowerInvariant();

    private static string OneLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "unknown error";
        }

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(char.IsControl(ch) ? ' ' : ch);
        }

        return sb.ToString().Trim();
    }

    // Renames <file> to a unique destination "<file><suffix>" or
    // "<base>-2.torrent<suffix>", "<base>-3.torrent<suffix>", … when the plain
    // destination already exists. Never overwrites. Returns false when every
    // attempt failed (e.g. file deleted or locked mid-scan).
    public static bool TryRenameUnique(string file, string suffix, out string destination)
    {
        destination = file + suffix;
        try
        {
            if (!File.Exists(file))
            {
                return false;
            }

            var directory = Path.GetDirectoryName(file) ?? ".";
            var name = Path.GetFileName(file);
            var baseName = name.EndsWith(TorrentExtension, StringComparison.OrdinalIgnoreCase)
                ? name[..^TorrentExtension.Length]
                : Path.GetFileNameWithoutExtension(name);

            for (var attempt = 0; attempt < 64; attempt++)
            {
                var candidate = attempt == 0
                    ? Path.Combine(directory, name + suffix)
                    : Path.Combine(directory, $"{baseName}-{attempt + 1}{TorrentExtension}{suffix}");
                if (File.Exists(candidate))
                {
                    continue;
                }

                File.Move(file, candidate);
                destination = candidate;
                return true;
            }
        }
        catch (Exception)
        {
            destination = file;
            return false;
        }

        destination = file;
        return false;
    }
}
