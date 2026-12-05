using System.IO;
using System.Linq;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Organization;

namespace Gannet.Shell;

// TASK 0.59 (Feature F18 / C3, spec pages 3, 4, 11, 17, 20, 24): live watch
// folder for .torrent files.
//
// Combines a FileSystemWatcher (*.torrent, Created + Renamed) with a
// 2-second DispatcherTimer belt-and-braces poll (guarded against re-entrant
// execution). Scans run on the UI thread: the *.torrent enumeration is the
// cheap path, and the ingest callback mutates DownloadManager rows, so no
// cross-thread affinity gymnastics are needed. A scan in flight coalesces
// further requests into one pending scan.
//
// Safety (spec pages 3/4/17, AT-04/06/08/11/13, IX4/IX5):
//   * Gannet scope: never arms a bt-remove-unselected-file option, never
//     signals F1/F2 (the settings are absent from both detectors);
//   * ingest selects ALL files (1..N) - no file is dropped unseen;
//   * private torrents are stamped as such on the row (tracker overrides
//     lock automatically) and passkeys live only inside DPAPI-protected
//     descriptor siblings;
//   * duplicate infohashes (any row state) never create a second row;
//   * malformed / oversize / v2-only descriptors are quarantined to
//     *.torrent.invalid with a deterministic audit line;
//   * in --test-mode the watched folder must be a canonical descendant of
//     the isolated profile root (D-017/D-027); anything else is refused,
//     fail-closed.
public sealed class WatchFolderController : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly DownloadManager _manager;
    private readonly Func<AppSettings> _settings;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _pollTimer;
    private FileSystemWatcher? _watcher;
    private string? _refusal;            // non-null when the configured folder is refused
    private bool _scanInProgress;
    private bool _scanPending;
    private string _status = "Watch folder is off";
    private DateTimeOffset? _lastScanUtc;
    private int _lastIngested;
    private int _lastSkipped;
    private int _lastRejected;

    public WatchFolderController(DownloadManager manager, Func<AppSettings> settings, Dispatcher dispatcher)
    {
        _manager = manager;
        _settings = settings;
        _dispatcher = dispatcher;
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = PollInterval };
        _pollTimer.Tick += (_, _) => RequestScan();
    }

    public string StatusText => _status;

    // Reconfigure from the saved settings. Safe to call at startup, on
    // SettingsDialog save, and on demand; always tears down the previous
    // watcher/timer first.
    public void Reconfigure()
    {
        StopWatching();
        var s = _settings().Torrents;
        _refusal = null;
        if (s.WatchFolderEnabled)
        {
            var (path, usable, refusal) = ResolveWatchPath(s.WatchFolderPath);
            _refusal = refusal;
            if (usable && path is not null)
            {
                try
                {
                    _watcher = new FileSystemWatcher(path, "*.torrent")
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                        // 64 KiB default covers editor/browser rename storms; overflow resets are handled in Error.
                        InternalBufferSize = 64 * 1024,
                    };
                    _watcher.Created += (_, _) => ScheduleScan();
                    _watcher.Renamed += (_, _) => ScheduleScan();
                    _watcher.Error += (_, e) => AuditQuietly($"watch-folder-watcher-error: reason={OneLine(e.GetException()?.Message)}");
                    _watcher.EnableRaisingEvents = true;
                    _pollTimer.Start();
                }
                catch (Exception ex)
                {
                    _refusal = OneLine(ex.Message);
                    StopWatching();
                }
            }
        }

        RefreshStatusText();
        if (s.WatchFolderEnabled && _refusal is null)
        {
            RequestScan(force: true);
        }
    }

    // "Scan now" entry point used by the settings dialog and by smoke
    // harnesses. Scans the folder currently typed in the dialog (falling
    // back to the saved path); does not persist anything; honors the same
    // validation as the live watcher. A manual scan reports its own status
    // line instead of clearing the watcher's refusal state.
    public void ScanNow(string? pathOverride = null)
    {
        var s = _settings().Torrents;
        var (path, usable, refusal) = ResolveWatchPath(pathOverride ?? s.WatchFolderPath);
        if (!usable)
        {
            _status = $"Watch folder refused: {refusal}";
            return;
        }

        RunScan(path!, manual: true);
    }

    private void ScheduleScan() => _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => RequestScan()));

    private void RequestScan(bool force = false)
    {
        var s = _settings().Torrents;
        if (!s.WatchFolderEnabled && !force)
        {
            RefreshStatusText();
            return;
        }

        if (_scanInProgress)
        {
            _scanPending = true;
            return;
        }

        var (path, usable, refusal) = ResolveWatchPath(s.WatchFolderPath);
        if (!usable)
        {
            _refusal = refusal;
            RefreshStatusText();
            return;
        }

        RunScan(path!);
    }

    private void RunScan(string path, bool manual = false)
    {
        if (_scanInProgress)
        {
            _scanPending = true;
            return;
        }

        _scanInProgress = true;
        try
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in _manager.Rows)
            {
                if (!string.IsNullOrWhiteSpace(row.TorrentInfoHash))
                {
                    existing.Add(row.TorrentInfoHash.Trim().ToLowerInvariant());
                }
            }

            var summary = TorrentWatchFolderScanner.ScanAndProcessDirectoryDetailed(
                path,
                existing,
                HandleCandidate,
                DownloadStore.Audit);

            // Counters are CUMULATIVE since the controller was armed: a
            // FileSystemWatcher burst can fragment one logical drop into
            // several partial scans, and per-scan counters would then show
            // only the last fragment. Cumulative totals are stable and
            // honest; the status label says exactly that.
            if (summary.Files.Count > 0)
            {
                _lastScanUtc = DateTimeOffset.UtcNow;
                _lastIngested += summary.Ingested;
                _lastSkipped += summary.DuplicatesSkipped;
                _lastRejected += summary.Rejected;
            }
            if (manual)
            {
                // A manual scan reports its own result verbatim (unlike the
                // cumulative since-start counters used by the live watcher).
                _status = $"Scanned {path} (ingested {summary.Ingested}, skipped {summary.DuplicatesSkipped}, rejected {summary.Rejected})";
            }
        }
        catch (Exception ex)
        {
            AuditQuietly($"watch-folder-scan-error: reason={OneLine(ex.Message)}");
            if (manual)
            {
                _status = $"Scan failed: {OneLine(ex.Message)}";
            }
        }
        finally
        {
            _scanInProgress = false;
            if (!manual)
            {
                RefreshStatusText();
            }
        }

        if (_scanPending)
        {
            _scanPending = false;
            RequestScan();
        }
    }

    // The single ingest path. Returns true when the row was created and
    // enqueued (the scanner then renames the .torrent to .imported); false
    // leaves the source file in place for a later retry.
    private bool HandleCandidate(TorrentWatchIngestCandidate candidate)
    {
        try
        {
            var preview = candidate.Preview;
            var infoHash = preview.InfoHashHex.Trim().ToLowerInvariant();
            var multiFile = preview.MultiFile && preview.Files.Count > 1;
            var rootFolder = multiFile ? DownloadOrganizer.SanitizeFileName(preview.Name, "torrent") : null;
            var fileName = multiFile
                ? rootFolder!
                : (string.IsNullOrWhiteSpace(preview.Name) ? candidate.FileName : preview.Name);
            var allFiles = preview.Files.ToList();
            var indices = allFiles.Select(f => f.Index).ToArray();
            var totalBytes = 0L;
            foreach (var f in allFiles)
            {
                totalBytes += Math.Max(0, f.Length);
            }

            // The magnet URI is the descriptor's canonical v1 identity: the
            // row re-attaches offline from the DPAPI-protected journal
            // sibling written below (the .imported rename removes the source
            // file anyway).
            var row = _manager.AddPendingRow(
                urlText: "magnet:?xt=urn:btih:" + infoHash,
                directory: null,
                connections: null,
                description: "Watch folder: " + candidate.FileName,
                streamType: "torrent",
                fileNameOverride: fileName,
                // Collision-only uniquification (never clobber, but keep the
                // torrent's plain payload name when free).
                forceUniqueName: false,
                fileSelection: indices,
                expectedFileSize: totalBytes,
                selectedFiles: allFiles,
                privateTorrent: preview.Private,
                // IX4: watch-folder auto-ingest never arms the destructive
                // unselected-file cleanup, even for single-file torrents.
                removeUnselectedFiles: false,
                allFiles: allFiles,
                torrentRootFolder: rootFolder);

            try { TorrentDescriptorStore.Write(row.JournalPath, candidate.Bytes); }
            catch { /* the engine job re-writes the sibling on submission */ }

            try
            {
                var cacheDir = TorrentStoragePathResolver.ResolveMetadataCacheDirectory(_settings().Torrents, ProfileRoot.Root);
                Directory.CreateDirectory(cacheDir);
                TorrentDescriptorStore.WriteAbsolute(Path.Combine(cacheDir, infoHash + ".torrent"), candidate.Bytes);
            }
            catch { /* the journal sibling is authoritative */ }

            row.NeedsFreshProbe = true;
            _manager.Enqueue(row);
            return true;
        }
        catch (Exception ex)
        {
            AuditQuietly($"watch-folder-ingest-error: file={candidate.FileName} reason={OneLine(ex.Message)}");
            return false;
        }
    }

    // Resolve and validate the configured folder. In --test-mode the folder
    // must be a canonical descendant of the isolation profile root (D-017/
    // D-027); outside test mode any absolute path is accepted. Folders are
    // never auto-created.
    private (string? Path, bool Usable, string? Refusal) ResolveWatchPath(string? rawPath)
    {
        var path = (rawPath ?? "").Trim();
        if (path.Length == 0)
        {
            return (null, false, "no folder configured");
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return (null, false, "not an absolute path");
        }

        if (ProfileRoot.TestModeEnabled)
        {
            if (!DestinationGuard.IsCanonicalDescendant(path, ProfileRoot.Root, out var diag))
            {
                AuditQuietly($"watch-folder-refused: reason={OneLine(diag ?? "outside the isolated profile")}");
                return (null, false, diag ?? "outside the isolated profile");
            }
        }

        if (!Directory.Exists(path))
        {
            return (null, false, "folder not found");
        }

        return (path, true, null);
    }

    private void StopWatching()
    {
        _pollTimer.Stop();
        if (_watcher is not null)
        {
            try { _watcher.EnableRaisingEvents = false; } catch { }
            _watcher.Dispose();
            _watcher = null;
        }
    }

    private void RefreshStatusText()
    {
        var s = _settings().Torrents;
        if (!s.WatchFolderEnabled)
        {
            _status = "Watch folder is off";
            return;
        }

        var path = (s.WatchFolderPath ?? "").Trim();
        if (_refusal is not null)
        {
            _status = $"Watch folder refused: {_refusal}";
            return;
        }

        if (path.Length == 0)
        {
            _status = "Watch folder is on, but no folder is configured";
            return;
        }

        if (!Directory.Exists(path))
        {
            _status = $"Watch folder {path} does not exist";
            return;
        }

        _status = _lastScanUtc is null
            ? $"Watching {path}"
            : $"Watching {path} (since start: ingested {_lastIngested}, skipped {_lastSkipped}, rejected {_lastRejected})";
    }

    private static void AuditQuietly(string message)
    {
        try { DownloadStore.Audit(message); } catch { /* best effort */ }
    }

    private static string OneLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "unknown error";
        var chars = text.Select(c => char.IsControl(c) ? ' ' : c).ToArray();
        return new string(chars).Trim();
    }

    public void Dispose() => StopWatching();
}
