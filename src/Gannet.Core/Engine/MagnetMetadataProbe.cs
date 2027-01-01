using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using Gannet.Core.Processes;

namespace Gannet.Core.Engine;

// Magnet metadata probe. Downloads ONLY the metadata dict of a magnet URI
// (a few KB) by spawning aria2c with --bt-metadata-only=true. The metadata
// artifact is written into a fresh temp directory and returned as a
// TorrentPreviewResult (the same shape produced for .torrent files).
//
// This is used to enumerate files without committing to a full download:
// the File Info dialog shows the file list and only the picked one carries
// to aria2 --select-file=N.
//
// Return value semantics: when Available=false the probe failed. Callers
// must not start a transfer without the list — without it Gannet cannot
// select the payload or verify the finished file.
public sealed record MagnetMetadataProbeResult(
    bool Available,
    string? Error,
    TorrentPreviewResult? Preview);

public sealed record MagnetProbeProgress(
    int Connections,
    int Seeders,
    long DownloadSpeed,
    long CompletedLength,
    long TotalLength,
    string Status);

public static class MagnetMetadataProbe
{
    // How long the probe may spend before it stops waiting. Gannet passes a
    // configurable watchdog; these are only fallback defaults.
    public static readonly TimeSpan DefaultHintTimeout = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan DefaultCancelTimeout = TimeSpan.FromSeconds(300);

    // cancelTimeout controls the hard cancel watchdog. The magnet swarm may
    // need longer than 45 s; a hint is shown at DefaultHintTimeout and the
    // caller kills the probe at cancelTimeout.
    // The probe never injects Gannet fallback trackers - it carries only the
    // trackers the magnet itself advertises (aria2 applies bt-tracker when a
    // magnet job is created, download_helper.cc:277). DHT/PEX/LPD behaviour
    // during the probe follows the operator's global switches (spec rule 2);
    // the private flag is unknown until metadata arrives. When settings is
    // null (CLI callers), aria2's own defaults apply.
    public static Dictionary<string, string> BuildEngineProbeOptions(string cacheDirectory, TorrentSettings? settings = null)
    {
        var options = new Dictionary<string, string>
        {
            ["bt-metadata-only"] = "true",
            ["bt-save-metadata"] = "true",
            ["dir"] = cacheDirectory.Replace('\\', '/'),
            ["seed-time"] = "0",
            ["summary-interval"] = "1",
            ["console-log-level"] = "warn"
        };
        if (settings is not null)
        {
            options["enable-dht"] = settings.EnableDht ? "true" : "false";
            options["enable-dht6"] = settings.EnableDht6 ? "true" : "false";
            options["enable-peer-exchange"] = settings.EnablePeerExchange ? "true" : "false";
            options["bt-enable-lpd"] = settings.EnableLocalPeerDiscovery ? "true" : "false";
        }
        return options;
    }

    public static async Task<MagnetMetadataProbeResult> ScanAsync(
        string aria2cPath, string magnetUri, CancellationToken ct,
        TimeSpan? cancelTimeout = null, TorrentSettings? settings = null)
    {
        var probeDir = Path.Combine(Path.GetTempPath(), "gannet-mprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(probeDir);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(cancelTimeout ?? DefaultCancelTimeout);
        var token = timeoutCts.Token;

        try
        {
            var addPublicTrackers = settings?.AutoAddPublicTrackers ?? true;
            var effectiveMagnetUri = TorrentPublicTrackers.EnsureTrackers(magnetUri, addPublicTrackers);
            var (dhtPath4, dhtPath6) = TorrentStoragePathResolver.ResolveDhtFilePaths(
                settings?.DhtRoutingTableFile, ProfileRoot.Root);
            var dhtArgs = $" --dht-file-path={QuoteArg(dhtPath4)} --dht-file-path6={QuoteArg(dhtPath6)}";
            foreach (var node in TorrentPublicTrackers.DhtBootstrapNodes)
            {
                dhtArgs += $" --dht-entry-point={node}";
            }
            // The discovery-only bt-tracker injection is part of the same
            // opt-out as the magnet augmentation; otherwise a "no public
            // trackers" choice would still announce to all of them.
            var trackerList = addPublicTrackers ? string.Join(",", TorrentPublicTrackers.Trackers) : "";
            var trackerArg = addPublicTrackers ? $" --bt-tracker={QuoteArg(trackerList)}" : "";

            var cliExtra = settings is null
                ? " --enable-dht=true --enable-dht6=true --enable-peer-exchange=true --bt-enable-lpd=true"
                : " --enable-dht=" + (settings.EnableDht ? "true" : "false") +
                  " --enable-dht6=" + (settings.EnableDht6 ? "true" : "false") +
                  " --enable-peer-exchange=" + (settings.EnablePeerExchange ? "true" : "false") +
                  " --bt-enable-lpd=" + (settings.EnableLocalPeerDiscovery ? "true" : "false");
            var args =
                "--bt-metadata-only=true" +
                " --bt-save-metadata=true" +
                " --no-conf" +
                " --seed-time=0" +
                $" --listen-port={FindFreePort()}" +
                $" --dht-listen-port={FindFreeUdpPort()}" +
                $" --dir={QuoteArg(probeDir)}" +
                " --console-log-level=warn" +
                cliExtra +
                dhtArgs +
                trackerArg +
                " " + QuoteArg(effectiveMagnetUri);

            var process = new Process
            {
                StartInfo = SafeChildWorkingDirectory.Apply(new ProcessStartInfo(aria2cPath, args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }),
                EnableRaisingEvents = true
            };
            try
            {
                if (!process.Start())
                    return new MagnetMetadataProbeResult(false, "aria2c.exe failed to start.", null);
            }
            catch (Exception ex)
            {
                return new MagnetMetadataProbeResult(false, "aria2c.exe failed to start: " + ex.Message, null);
            }

            // Drain both streams so the child never blocks on a full pipe.
            // Output is only kept for the last lines of stderr (error text).
            var stdout = process.StandardOutput;
            var stderr = new System.Text.StringBuilder();
            _ = Task.Run(async () => { try { _ = await stdout.ReadToEndAsync().ConfigureAwait(false); } catch { } }, CancellationToken.None);
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var line = await process.StandardError.ReadLineAsync().ConfigureAwait(false);
                        if (line is null) break;
                        if (stderr.Length < (16 << 10)) stderr.AppendLine(line);
                    }
                }
                catch { /* process is exiting/killed */ }
            }, CancellationToken.None);

            try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                return new MagnetMetadataProbeResult(false,
                    ct.IsCancellationRequested
                        ? "Cancelled."
                        : $"Timed out waiting for the swarm after {(cancelTimeout ?? DefaultCancelTimeout).TotalSeconds:N0} seconds.",
                    null);
            }

            if (process.ExitCode != 0)
            {
                var reason = stderr.Length > 0
                    ? stderr.ToString().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"aria2c exited with code {process.ExitCode}"
                    : $"aria2c exited with code {process.ExitCode}";
                return new MagnetMetadataProbeResult(false, reason, null);
            }

            // Find the .torrent file aria2 saved into the probe directory.
            var candidates = Directory.EnumerateFiles(probeDir, "*.torrent").ToArray();
            if (candidates.Length == 0)
                return new MagnetMetadataProbeResult(false,
                    "aria2c reported success but produced no .torrent file.", null);

            byte[] data;
            try
            {
                data = await File.ReadAllBytesAsync(candidates[0], ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new MagnetMetadataProbeResult(false,
                    $"Could not read the downloaded metadata: {ex.Message}", null);
            }
            var preview = TorrentPreview.Parse(data);
            if (!preview.Available)
                return new MagnetMetadataProbeResult(false,
                    $"Metadata was not a valid .torrent file: {preview.Error}", preview);
            return new MagnetMetadataProbeResult(true, null, preview);
        }
        finally
        {
            try { Directory.Delete(probeDir, recursive: true); } catch { }
        }
    }

    // Engine-backed probe: uses the application-owned shared aria2 engine.
    // Downloads only the magnet's metadata dict; it never requests payload
    // pieces. The probe GID is removed after parsing so it is not confused
    // with a payload job.
    public static async Task<MagnetMetadataProbeResult> ScanWithEngineAsync(
        Aria2Engine engine, string magnetUri, CancellationToken ct,
        TimeSpan? cancelTimeout = null,
        string? cacheDirectory = null,
        TorrentSettings? settings = null,
        IProgress<MagnetProbeProgress>? progress = null)
    {
        // TASK 0.44 (Feature F3 / A3): the probe's dir= is ALWAYS the resolved
        // metadata cache - settings.MetadataCacheFolder when configured,
        // otherwise <profileRoot>\metadata-cache. Never $HOME or the OS temp
        // area (the DPAPI <infohash>.torrent entries live next to what the
        // cleanup prunes).
        // TASK 0.45 (Feature F4 / A4): never start a probe engine for a
        // v2-only (btmh-only) magnet - there is no v1 infohash to resolve and
        // no v1 piece layer to fetch. Refuse immediately with the exact spec
        // message. Hybrid magnets (btmh + btih in either order) proceed.
        if (BitTorrentV2Detector.IsV2OnlyMagnet(magnetUri))
        {
            return new MagnetMetadataProbeResult(false, BitTorrentV2Detector.NotSupportedMessage, null);
        }
        var cache = string.IsNullOrWhiteSpace(cacheDirectory)
            ? TorrentStoragePathResolver.ResolveMetadataCacheDirectory(settings, ProfileRoot.Root)
            : cacheDirectory;
        Directory.CreateDirectory(cache);
        // Snapshot the metadata directory before the probe writes into it:
        // aria2 saves the downloaded dictionary as <infohash>.torrent, but a
        // cache that already holds entries from other torrents must not leak
        // one torrent's file list into another's dialog. Only a file that is
        // new or whose timestamp moved is this probe's artifact.
        var before = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var path in Directory.EnumerateFiles(cache, "*.torrent"))
            {
                try { before[path] = File.GetLastWriteTimeUtc(path); } catch { }
            }
        }
        catch { }
        TimeSpan timeout = cancelTimeout ?? DefaultCancelTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var token = timeoutCts.Token;

        string gid = "";
        try
        {
            var effectiveMagnetUri = TorrentPublicTrackers.EnsureTrackers(
                magnetUri, settings?.AutoAddPublicTrackers ?? true);
            gid = await engine.AddUriAsync(new[] { effectiveMagnetUri },
                BuildEngineProbeOptions(cache, settings)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new MagnetMetadataProbeResult(false, "aria2 rejected magnet metadata probe: " + ex.Message, null);
        }

        string? lastStatus = null;
        JsonNode? lastNode = null;
        while (!token.IsCancellationRequested)
        {
            try
            {
                lastNode = await engine.TellStatusAsync(gid).ConfigureAwait(false);
                if (lastNode is not null && progress is not null)
                {
                    int.TryParse(lastNode["connections"]?.ToString(), out var conns);
                    int.TryParse(lastNode["numSeeders"]?.ToString(), out var seeders);
                    long.TryParse(lastNode["downloadSpeed"]?.ToString(), out var speed);
                    long.TryParse(lastNode["completedLength"]?.ToString(), out var completed);
                    long.TryParse(lastNode["totalLength"]?.ToString(), out var total);
                    var status = lastNode["status"]?.ToString() ?? "active";
                    progress.Report(new MagnetProbeProgress(conns, seeders, speed, completed, total, status));
                }
            }
            catch (OperationCanceledException)
            {
                lastStatus = "removed";
                break;
            }
            catch (Exception ex)
            {
                await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
                return new MagnetMetadataProbeResult(false, "Could not read probe status: " + ex.Message, null);
            }
            lastStatus = lastNode?["status"]?.ToString();
            if (string.Equals(lastStatus, "complete", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lastStatus, "error", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lastStatus, "removed", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
            await Task.Delay(500, token).ConfigureAwait(false);
        }

        if (token.IsCancellationRequested && !string.Equals(lastStatus, "complete", StringComparison.OrdinalIgnoreCase))
        {
            await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
            return new MagnetMetadataProbeResult(false, ct.IsCancellationRequested
                ? "Cancelled."
                : $"Timed out waiting for the swarm after {timeout.TotalSeconds:N0} seconds.", null);
        }

        if (!string.Equals(lastStatus, "complete", StringComparison.OrdinalIgnoreCase))
        {
            await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
            return new MagnetMetadataProbeResult(false, $"Magnet metadata probe ended with status '{lastStatus ?? "unknown"}'.", null);
        }

        // Artifact preference: (1) a fresh plaintext file aria2 just wrote —
        // re-protect it in place (D-029) exactly as before; (2) the D-029
        // protected descriptor already in the cache for THIS infohash —
        // aria2 does not overwrite it (documented --bt-save-metadata
        // behaviour), so re-probes produce no new artifact and the probe
        // must reuse the authenticated descriptor instead of refusing
        // forever (D-032). Reading it goes only through the authenticated
        // decode path; the raw protected bytes are never parsed as a torrent.
        byte[]? data = null;
        var artifact = PickMetadataArtifact(cache, before);
        if (artifact is not null)
        {
            try
            {
                data = await File.ReadAllBytesAsync(artifact, ct).ConfigureAwait(false);
                // D-029: aria2 writes the cache artifact in plaintext on every
                // probe; re-protect it before anything else touches it.
                try { TorrentDescriptorStore.WriteAbsolute(artifact, data); } catch { }
            }
            catch (Exception ex)
            {
                await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
                return new MagnetMetadataProbeResult(false, $"Could not read the cached metadata: {ex.Message}", null);
            }
        }

        // D-032: the protected cache descriptor is the authenticated reuse
        // path for an existing entry. It is decoded (DPAPI + fail-closed
        // parse) and its infohash is validated against the magnet's — never
        // guessed, never trusted by filename alone.
        data ??= TryReadCachedArtifact(cache, magnetUri);
        if (data is null)
        {
            await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
            return new MagnetMetadataProbeResult(false,
                "Magnet metadata probe completed but produced no identifiable .torrent artifact (refusing to guess between cached torrents).", null);
        }
        var preview = TorrentPreview.Parse(data);
        await TryForceRemoveAsync(engine, gid).ConfigureAwait(false);
        if (!preview.Available)
        {
            return new MagnetMetadataProbeResult(false, $"Metadata was not a valid .torrent file: {preview.Error}", preview);
        }
        return new MagnetMetadataProbeResult(true, null, preview);
    }

    private static async Task TryForceRemoveAsync(Aria2Engine engine, string gid)
    {
        if (string.IsNullOrEmpty(gid)) return;
        try { await engine.ForceRemoveAsync(gid).ConfigureAwait(false); } catch { }
    }

    // Identifies the .torrent artifact this probe just produced. `before` maps
    // cache paths (case-insensitive) to their last-write times captured before
    // the probe ran. An artifact is either brand-new or had its timestamp
    // refreshed by the write; anything else is another torrent's cached file
    // and is never returned. When the outcome is ambiguous, null is returned -
    // the caller refuses to guess rather than cross-contaminate file lists.
    // Internal + pure so tests can pin the selection semantics (D-014).
    internal static string? PickMetadataArtifact(string cacheDirectory,
        IReadOnlyDictionary<string, DateTime> before)
    {
        try
        {
            var fresh = new List<string>();
            foreach (var path in Directory.EnumerateFiles(cacheDirectory, "*.torrent"))
            {
                DateTime mtime;
                try { mtime = File.GetLastWriteTimeUtc(path); }
                catch { continue; }
                if (before.TryGetValue(path, out var old))
                {
                    if (mtime > old) fresh.Add(path);
                }
                else
                {
                    fresh.Add(path);
                }
            }
            if (fresh.Count == 1) return fresh[0];
            if (fresh.Count > 1)
            {
                // Multiple refreshed artifacts (e.g. identical infohash from two
                // sources): the newest write wins; the others are pre-existing.
                return fresh.OrderByDescending(p =>
                {
                    try { return File.GetLastWriteTimeUtc(p); }
                    catch { return DateTime.MinValue; }
                }).First();
            }
            return null;
        }
        catch { return null; }
    }

    // D-032: the protected cache descriptor is the authenticated second
    // chance when this probe refreshed nothing. aria2 never overwrites an
    // existing <infohash>.torrent (documented --bt-save-metadata semantics),
    // so a re-probe for the same infohash must reuse the descriptor that is
    // already there. The D-029 format is honoured: the file is decoded via
    // TorrentDescriptorStore.TryReadBytes (marker check -> DPAPI unprotect ->
    // fail-closed parse -> expected infohash validation), and only the
    // successfully decoded torrent bytes are returned to the caller. The
    // raw protected payload is never parsed as a torrent, the filename alone
    // is never trusted, and the descriptor itself is left byte-for-byte
    // untouched (no rewrite, no plaintext spill).
    internal static byte[]? TryReadCachedArtifact(string cacheDirectory, string magnetUri)
    {
        try
        {
            if (!MagnetLink.TryParse(magnetUri, out var magnet, out _)) return null;
            var hash = magnet.InfoHash?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(hash)) return null;
            var path = Path.Combine(cacheDirectory, hash + ".torrent");
            if (!File.Exists(path)) return null;
            return TorrentDescriptorStore.TryReadBytes(File.ReadAllBytes(path), hash);
        }
        catch { return null; }
    }

    private static int FindFreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static int FindFreeUdpPort()
    {
        using var socket = new System.Net.Sockets.Socket(
            System.Net.Sockets.AddressFamily.InterNetwork,
            System.Net.Sockets.SocketType.Dgram,
            System.Net.Sockets.ProtocolType.Udp);
        socket.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        return ((System.Net.IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static string QuoteArg(string value) =>
        value.IndexOfAny(new[] { ' ', '"', '\t', '\n', '\r' }) < 0 ? value
        : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
