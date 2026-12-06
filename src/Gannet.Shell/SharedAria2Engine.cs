using System.Collections.Generic;
using System.IO;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process",
// Page 20 / Page 24): TWO application-owned aria2c child processes, each
// an independent slot with its own RPC port, its own random 32-hex
// --rpc-secret, its own session file and its own pid record:
//
//   Slot Torrent (Aria2EngineRole.Torrent) - exclusively for BitTorrent
//   payload jobs. Launches with Gannet's BitTorrent startup options
//   (TorrentEngineStartupOptions.Build): dht, listen-ports, bt-detach-
//   seed-only, disk-cache, interface binding, and the torrent-engine
//   session file.
//
//   Slot Http (Aria2EngineRole.Http) - for non-torrent engine jobs.
//   Launches with the carved HTTP-only flag set (HttpEngineStartupOptions.Build):
//   --enable-dht=false --enable-dht6=false --bt-enable-lpd=false
//   --enable-peer-exchange=false, its own session file
//   (http-engine.session), and NEVER binds BitTorrent ports 6881-6999
//   or touches dht.dat.
//
// Every inherited guard applies PER SLOT with slot-scoped state: the
// clean-stop sentinel + crash/unclean-exit signal track the Torrent slot
// only (only BitTorrent jobs survive a restart to be re-verified), the
// F1 engine-restart flow respawns ONLY the Torrent slot, and the HTTP
// slot gets `EnsureHttpEngineStartedAsync()` / `RestartHttpEngineAsync()`
// so both lanes can be started, inspected over RPC and restarted
// independently. Clean app shutdown stops both owned child processes;
// nothing outside this instance is touched (never the production orphan
// aria2c PIDs 21064 / 28728 / 23384).
//
// The magnet metadata probe keeps its own dedicated ephemeral engine
// (Aria2EngineRole.MetadataProbe) - see GetProbeEngineAsync.
internal static class SharedAria2Engine
{
    private static readonly object Gate = new();

    // TASK 0.58 (Feature F17 / bonus hygiene fix for TASK 0.57 honest
    // incident #1 - pid 29012): per-slot single-flight spawn locks. Every
    // check-and-spawn critical section for a slot runs under its semaphore,
    // so two concurrent callers (startup recovery and job submission, the
    // F1 restart flow and an eager spawn, ...) can never spawn two aria2c
    // processes for the same lane. A caller blocks on the semaphore until
    // the in-flight spawn completes - it then observes the SAME engine (or
    // the failure) instead of a second process.
    private static readonly SemaphoreSlim _torrentLock = new(1, 1);
    private static readonly SemaphoreSlim _httpLock = new(1, 1);

    // ---- Slot Torrent state ----------------------------------------------
    private static Task<Aria2Engine>? _startingTorrent;
    private static Aria2Engine? _engineTorrent;
    private static string? _pidRecordTorrent;

    // ---- Slot Http state --------------------------------------------------
    private static Task<Aria2Engine>? _startingHttp;
    private static Aria2Engine? _engineHttp;
    private static string? _pidRecordHttp;

    internal static string? SessionDirectory { get; private set; }
    internal static string SessionFile =>
        SessionDirectory is null ? "" : Path.Combine(SessionDirectory, TorrentSessionFileName);
    internal static string HttpSessionFile =>
        SessionDirectory is null ? "" : Path.Combine(SessionDirectory, HttpSessionFileName);

    // TASK 0.57: role-specific session files (spec).
    private const string TorrentSessionFileName = "torrent-engine.session";
    private const string HttpSessionFileName = "http-engine.session";

    // pid -> pid file, one per in-flight probe engine
    private static readonly Dictionary<int, string> _probePidRecords = new();

    // TASK 0.42 (Feature F1 / A1): crash/unclean-exit signal. Raised by the
    // engine watchdog when the managed child terminates and the app did not
    // request the stop. The host (DownloadManager) sets the
    // ForceVerifyOnNextResume latch in response.
    internal static Action? UncleanExitDetected;

    // TASK 0.42 (Feature F1 / A1): the snapshot of the TorrentSettings the
    // current Torrent engine child was started with. Set at spawn time;
    // cleared on clean stop. The settings surface diffs this against the
    // working candidate to decide whether the "Restart engine to apply"
    // bar shows.
    internal static Gannet.Core.Engine.TorrentSettings? ActiveEngineSettingsSnapshot { get; private set; }

    // TASK 0.42 (Feature F1 / A1): startup settings source for the engine
    // args. Recorded by the host (MainWindow) before the first engine spawn
    // and re-recorded by the engine-restart orchestrator before each restart.
    // A null value spawns without settings-derived args.
    private static Gannet.Core.Engine.TorrentSettings? _startupSettings;

    internal static void RecordStartupSettings(Gannet.Core.Engine.TorrentSettings torrents)
    {
        ArgumentNullException.ThrowIfNull(torrents);
        lock (Gate) { _startupSettings = torrents.Clone(); }
    }

    // ---- Restart semantics (spec): only the named slot is stopped ---------

    // TASK 0.57 (Feature F16 / C1): respawn ONLY the Torrent slot. Stopping +
    // re-spawning the Torrent engine MUST NOT touch the HTTP slot (if
    // running): same PID TorrentEnginePid_after != before, pid_http stays
    // identical, http jobs keep transferring. Deterministic audit line per
    // the spec: engine-restart: role=torrent oldPid=.. newPid=.. httpPid=..
    // httpUntouched=true.
    internal static async Task RestartTorrentEngineAsync(string reason = "restart")
    {
        int oldPid = -1;
        int httpPid = -1;
        lock (Gate)
        {
            oldPid = _engineTorrent?.ProcessId ?? -1;
            httpPid = _engineHttp?.ProcessId ?? -1;
        }

        await StopSlotAsync(StopTarget.Torrent, reason).ConfigureAwait(false);

        // Re-spawn immediately so callers see the new engine when they ask.
        var engine = await GetAsync(Aria2EngineRole.Torrent).ConfigureAwait(false);
        var newPid = engine?.ProcessId ?? -1;
        try
        {
            DownloadStore.Audit($"engine-restart: role=torrent reason={reason} oldPid={oldPid} newPid={newPid} httpPid={(httpPid > 0 ? httpPid : "none")} httpUntouched=true");
        }
        catch { }
    }

    // TASK 0.57 (Feature F16 / C1): respawn ONLY the Http slot. Stops and
    // re-spawns only HttpEnginePid; the Torrent engine slot and every
    // BitTorrent job (row.IsTorrent) keep the same PID, GIDs and state.
    // Deterministic audit line: engine-restart: role=http oldPid=..
    // newPid=.. torrentPid=.. torrentUntouched=true.
    internal static async Task RestartHttpEngineAsync(string reason = "restart")
    {
        int oldPid = -1;
        int torrentPid = -1;
        lock (Gate)
        {
            oldPid = _engineHttp?.ProcessId ?? -1;
            torrentPid = _engineTorrent?.ProcessId ?? -1;
        }

        await StopSlotAsync(StopTarget.Http, reason).ConfigureAwait(false);

        var engine = await EnsureHttpEngineStartedAsync().ConfigureAwait(false);
        var newPidVal = engine?.ProcessId ?? -1;
        try
        {
            DownloadStore.Audit($"engine-restart: role=http reason={reason} oldPid={oldPid} newPid={newPidVal} torrentPid={(torrentPid > 0 ? torrentPid : "none")} torrentUntouched=true");
        }
        catch { }
    }

    // TASK 0.42 compatibility alias: Torrent-only stop, then caller re-spawns.
    // Kept as the orchestration seam used by the F1 "Restart engine to apply"
    // flow; the restart-with-audit lives in RestartTorrentEngineAsync.
    internal static async Task StopForEngineRestartAsync() => await StopSlotAsync(StopTarget.Torrent, "stop").ConfigureAwait(false);

    private enum StopTarget { Torrent, Http }

    private static async Task StopSlotAsync(StopTarget target, string reason)
    {
        Aria2Engine? engine = null;
        string? pidRecord = null;
        lock (Gate)
        {
            if (target == StopTarget.Torrent)
            {
                engine = _engineTorrent;
                _engineTorrent = null;
                _startingTorrent = null;
                pidRecord = _pidRecordTorrent;
                _pidRecordTorrent = null;
            }
            else
            {
                engine = _engineHttp;
                _engineHttp = null;
                _startingHttp = null;
                pidRecord = _pidRecordHttp;
                _pidRecordHttp = null;
            }
        }
        if (engine is null) return;
        try { await engine.SaveSessionAsync().ConfigureAwait(false); }
        catch { }
        try { await engine.DisposeAsync().AsTask().ConfigureAwait(false); }
        catch { }
        try { EngineOrphanCleanup.DeleteRecord(pidRecord); } catch { }
        // Only the Torrent slot owns the settings snapshot and the session
        // sentinel; an HTTP-slot restart must leave them untouched.
        if (target == StopTarget.Torrent)
        {
            ActiveEngineSettingsSnapshot = null;
            DeleteSessionSentinel();
        }
    }

    private static string SessionSentinelPath
        => Path.Combine(SessionDirectory ?? Path.Combine(Gannet.Core.Engine.ProfileRoot.Root, "sessions"),
            "engine-session.lock");

    private static void WriteSessionSentinel()
    {
        try { File.WriteAllText(SessionSentinelPath, DateTime.UtcNow.ToString("o")); }
        catch { }
    }

    private static void DeleteSessionSentinel()
    {
        try { File.Delete(SessionSentinelPath); } catch { }
    }

    // TASK 0.42 (Feature F1 / A1): crash/unclean-exit probe. True when a
    // sentinel from a previous session is still present (i.e. the previous
    // process died without a clean stop). Consuming callers delete it.
    internal static bool UncleanSessionDetected
    {
        get
        {
            try { return File.Exists(SessionSentinelPath); }
            catch { return false; }
        }
    }

    internal static void ConsumeSessionSentinel() => DeleteSessionSentinel();

    // D-030: the magnet metadata probe reaches the authenticated tracker of
    // the swarm through a credential-bearing magnet. aria2 serializes a
    // job's original magnet (and RPC option values) verbatim into its
    // session file (verified against the bundled binary), so that job must
    // never live on the shared engine. The probe therefore runs on a
    // dedicated, ephemeral aria2c with NO session persistence configured at
    // all: there is no session file to sanitize and no save window to race.
    // The engine writes nothing to disk but the metadata .torrent (into the
    // metadata cache; the probe path re-protects it). It is disposed when
    // the probe ends; a hard kill leaves an orphan that is reaped on the
    // next app start through the shared orphan-cleanup records.
    public static async Task<Aria2Engine> GetProbeEngineAsync(CancellationToken ct = default)
    {
        var path = DownloadManager.ResolveAria2cPath();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Bundled aria2c.exe was not found.", path);
        }

        EnsureSessionDirectory();

        var probeArgs = new List<string>
        {
            "--enable-dht=true",
            "--enable-dht6=true",
            "--enable-peer-exchange=true",
            "--bt-enable-lpd=true",
            $"--listen-port={FindFreeTcpPort()}",
            $"--dht-listen-port={FindFreeUdpPort()}"
        };

        var (dhtPath4, dhtPath6) = TorrentStoragePathResolver.ResolveDhtFilePaths(
            _startupSettings?.DhtRoutingTableFile, ProfileRoot.Root);
        probeArgs.Add($"--dht-file-path={dhtPath4.Replace('\\', '/')}");
        probeArgs.Add($"--dht-file-path6={dhtPath6.Replace('\\', '/')}");

        foreach (var node in TorrentPublicTrackers.DhtBootstrapNodes)
        {
            probeArgs.Add($"--dht-entry-point={node}");
        }

        var trackerList = string.Join(",", TorrentPublicTrackers.Trackers);
        probeArgs.Add($"--bt-tracker={trackerList}");

        var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = path,
            RpcSecret = Guid.NewGuid().ToString("N"),
            ExtraArguments = probeArgs,
            Role = Aria2EngineRole.MetadataProbe
            // Deliberately no --save-session, --save-session-interval or
            // --input-file: the probe must never create a session file.
        }, ct).ConfigureAwait(false);
        string? record = null;
        try
        {
            record = EngineOrphanCleanup.WriteRecord(SessionDirectory!, engine.ProcessId,
                new DateTime(Math.Max(0, engine.ProcessStartUtcTicks), DateTimeKind.Utc));
        }
        catch { /* best effort */ }
        lock (Gate) { _probePidRecords[engine.ProcessId] = record ?? ""; }
        return engine;
    }

    // Disposes a probe engine and drops its pid record. Safe to call even
    // when the probe failed; never throws to the caller.
    public static async Task ReleaseProbeEngineAsync(Aria2Engine engine)
    {
        string? record = null;
        lock (Gate)
        {
            if (_probePidRecords.TryGetValue(engine.ProcessId, out var r))
            {
                record = r;
                _probePidRecords.Remove(engine.ProcessId);
            }
        }
        EngineOrphanCleanup.DeleteRecord(record);
        try { await engine.DisposeAsync().AsTask().ConfigureAwait(false); } catch { }
    }

    private static void EnsureSessionDirectory()
    {
        if (SessionDirectory is not null) return;
        var sessionDirectory = Path.Combine(
            Gannet.Core.Engine.ProfileRoot.Root,
            "sessions");
        var directory = new DirectoryInfo(sessionDirectory);
        directory.Create();
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The session directory is a reparse point and cannot be used.");
        }
        SessionDirectory = sessionDirectory;

        // TASK 0.57 (F16): the torrent session file is renamed
        // aria2-session.txt -> torrent-engine.session. Migrate an existing
        // pre-F16 production session so Running jobs are not orphaned.
        try
        {
            var legacy = Path.Combine(sessionDirectory, "aria2-session.txt");
            var modern = Path.Combine(sessionDirectory, TorrentSessionFileName);
            if (File.Exists(legacy) && !File.Exists(modern))
            {
                File.Move(legacy, modern);
            }
        }
        catch { /* best effort */ }
    }

    // Spawn the lane lazily on first use; the slot lock makes the whole
    // check-and-spawn sequence single-flight per lane. Callers may also call
    // EnsureHttpEngineStartedAsync() explicitly.
    public static async Task<Aria2Engine> GetAsync(Aria2EngineRole role = Aria2EngineRole.Torrent, CancellationToken ct = default)
    {
        var slotLock = role == Aria2EngineRole.Torrent ? _torrentLock : _httpLock;
        await slotLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Task<Aria2Engine> starting;
            StopTarget slot;
            lock (Gate)
            {
                if (role == Aria2EngineRole.Torrent)
                {
                    if (_engineTorrent is not null) return _engineTorrent;
                    if (_startingTorrent is null)
                    {
                        _startingTorrent = StartTorrentEngineAsync();
                    }
                    starting = _startingTorrent!;
                    slot = StopTarget.Torrent;
                }
                else
                {
                    if (_engineHttp is not null) return _engineHttp;
                    if (_startingHttp is null)
                    {
                        _startingHttp = StartHttpEngineAsync();
                    }
                    starting = _startingHttp!;
                    slot = StopTarget.Http;
                }
            }
            // Wait for the spawn while holding the slot lock: concurrent
            // callers pile up on the semaphore instead of double-spawning.
            return await Await(ct, slot, starting).ConfigureAwait(false);
        }
        finally
        {
            slotLock.Release();
        }
    }

    /// <summary>
    /// Spawn the HTTP engine if it is not already running. Returns the
    /// (possibly already-running) engine. TASK 0.57 (Feature F16 / C1): the
    /// dedicated non-torrent aria2c child (role=http). Never touches the
    /// Torrent slot; the two engines never collide on ports, DHT files or
    /// session files.
    /// </summary>
    public static async Task<Aria2Engine> EnsureHttpEngineStartedAsync(CancellationToken ct = default)
    {
        return await GetAsync(Aria2EngineRole.Http, ct).ConfigureAwait(false);
    }

    // TASK 0.38 (AT-11 / D-044): non-starting peek at the running engine of
    // <paramref name="role"/>. Live settings application must never spawn an
    // engine just to push options into it; callers no-op when none exists yet.
    public static Aria2Engine? TryGet(Aria2EngineRole role = Aria2EngineRole.Torrent)
    {
        lock (Gate) { return role == Aria2EngineRole.Torrent ? _engineTorrent : _engineHttp; }
    }

    private static async Task<Aria2Engine> Await(CancellationToken ct, StopTarget slot, Task<Aria2Engine> starting)
    {
        try
        {
            var engine = await starting.ConfigureAwait(false);
            lock (Gate)
            {
                if (slot == StopTarget.Torrent)
                {
                    if (ReferenceEquals(_startingTorrent, starting))
                    {
                        _engineTorrent = engine;
                        _startingTorrent = null;
                    }
                }
                else
                {
                    if (ReferenceEquals(_startingHttp, starting))
                    {
                        _engineHttp = engine;
                        _startingHttp = null;
                    }
                }
            }
            return engine;
        }
        catch
        {
            lock (Gate)
            {
                if (slot == StopTarget.Torrent)
                {
                    if (ReferenceEquals(_startingTorrent, starting))
                    {
                        _startingTorrent = null;
                    }
                }
                else
                {
                    if (ReferenceEquals(_startingHttp, starting))
                    {
                        _startingHttp = null;
                    }
                }
            }
            throw;
        }
    }

    private static async Task<Aria2Engine> StartTorrentEngineAsync()
    {
        var path = DownloadManager.ResolveAria2cPath();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Bundled aria2c.exe was not found.", path);
        }

        EnsureSessionDirectory();

        // D-007: reap any engine left over from a hard-killed earlier session
        // (its jobs are in the session file, so nothing is lost). Only verified
        // Gannet-owned orphans are stopped; anything unverifiable is left alone.
        // TASK 0.57 (F16): never reap the OTHER slot - it is a live member of
        // this instance (its pid record may exist here).
        int? protectedOther = null;
        lock (Gate) { protectedOther = _engineHttp?.ProcessId; }
        EngineOrphanCleanup.Cleanup(path, SessionDirectory!,
            protectedOther is { } otherPid ? new[] { otherPid } : null);

        // D-029: scrub the session file before the engine reads it. Anything
        // credential-bearing (e.g. a magnet with a tracker passkey from the
        // metadata-probe window) is dropped; the affected jobs are re-created
        // by Gannet's own recovery from protected artifacts.
        SessionSanitizer.Sanitize(SessionFile, DownloadStore.Audit);

        var engineArguments = new List<string>
        {
            "--save-session=" + SessionFile.Replace('\\', '/'),
            "--save-session-interval=30",
            "--pause=true"
        };
        if (File.Exists(SessionFile) && new FileInfo(SessionFile).Length > 0)
        {
            // Saved jobs come back from aria2 in the paused state; individual
            // rows can be restored to the right state before resuming.
            engineArguments.Add("--input-file=" + SessionFile.Replace('\\', '/'));
        }
        Gannet.Core.Engine.TorrentSettings? startup = null;
        lock (Gate) { startup = _startupSettings?.Clone(); }
        string? effectiveInterfaceOverride = ResolveAdapterGuard(startup);
        try { DownloadStore.Audit($"engine-spawn: role=torrent pid-args disk-cache={startup?.DiskCacheMegabytes}M seed-detach={startup?.SeedDetachFromQueue} disable-ipv6={startup?.DisableIpv6}"); } catch { }
        if (startup is not null)
        {
            engineArguments.AddRange(Gannet.Core.Engine.TorrentEngineStartupOptions.Build(startup, effectiveInterfaceOverride));
        }

        var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = path,
            RpcSecret = Guid.NewGuid().ToString("N"),
            ExtraArguments = engineArguments,
            Role = Aria2EngineRole.Torrent
        }).ConfigureAwait(false);
        try
        {
            _pidRecordTorrent = EngineOrphanCleanup.WriteRecord(SessionDirectory!, engine.ProcessId,
                new DateTime(Math.Max(0, engine.ProcessStartUtcTicks), DateTimeKind.Utc));
        }
        catch { _pidRecordTorrent = null; }
        ActiveEngineSettingsSnapshot = startup?.Clone();
        WriteSessionSentinel();
        WatchChild(engine);
        return engine;
    }

    private static async Task<Aria2Engine> StartHttpEngineAsync()
    {
        var path = DownloadManager.ResolveAria2cPath();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Bundled aria2c.exe was not found.", path);
        }

        EnsureSessionDirectory();

        // TASK 0.57 (F16): never reap our own Torrent slot - it is a live
        // member of this instance (its pid record may precede this call).
        int? protectedOther = null;
        lock (Gate) { protectedOther = _engineTorrent?.ProcessId; }
        EngineOrphanCleanup.Cleanup(path, SessionDirectory!,
            protectedOther is { } otherPid ? new[] { otherPid } : null);

        // Reuse the same adapter-guard resolution as the torrent slot: the
        // bound adapter covers the whole aria2 process family on this host.
        Gannet.Core.Engine.TorrentSettings? startup = null;
        lock (Gate) { startup = _startupSettings?.Clone(); }
        string? effectiveInterfaceOverride = ResolveAdapterGuard(startup);

        var port = FindFreeTcpPort();
        var sessionFile = Path.Combine(SessionDirectory!, HttpSessionFileName);
        var engineArguments = new List<string>(
            Gannet.Core.Engine.HttpEngineStartupOptions.Build(sessionFile, effectiveInterfaceOverride));

        var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = path,
            RpcSecret = Guid.NewGuid().ToString("N"),
            RpcListenPort = port,
            ExtraArguments = engineArguments,
            Role = Aria2EngineRole.Http
        }).ConfigureAwait(false);
        try
        {
            _pidRecordHttp = EngineOrphanCleanup.WriteRecord(SessionDirectory!, engine.ProcessId,
                new DateTime(Math.Max(0, engine.ProcessStartUtcTicks), DateTimeKind.Utc));
        }
        catch { _pidRecordHttp = null; }
        try { DownloadStore.Audit($"engine-spawn: role=http pid={engine.ProcessId} session={HttpSessionFileName}"); } catch { }
        return engine;
    }

    private static string? ResolveAdapterGuard(Gannet.Core.Engine.TorrentSettings? startup)
    {
        if (startup is null) return null;
        var resolution = Gannet.Core.Engine.TorrentNetworkAdapterGuard.Resolve(
            startup.BoundNetworkAdapterId, startup.BoundNetworkAdapterName, startup.BindInterface);
        if (!resolution.AllowedToStart)
        {
            try { DownloadStore.Audit(resolution.AuditReason ?? "adapter-guard-blocked: Adapter not found"); } catch { }
            throw new InvalidOperationException(resolution.ErrorMessage ?? "Adapter not found");
        }
        if (resolution.AuditReason is { } adapterReason)
        {
            try { DownloadStore.Audit(adapterReason); } catch { }
        }
        return resolution.EffectiveIpAddress;
    }

    private static int FindFreeTcpPort()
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

    // TASK 0.42 (Feature F1 / A1): in-session unclean-exit watchdog. Raises
    // UncleanExitDetected when this instance's managed Torrent child
    // terminates without Gannet having requested a clean stop.
    private static void WatchChild(Aria2Engine engine)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    if (engine.IsRunning)
                    {
                        await Task.Delay(500).ConfigureAwait(false);
                        continue;
                    }
                    bool unexpected = false;
                    lock (Gate)
                    {
                        // Only flag while the engine object is still the active
                        // one and no stop was requested (Shutdown / restart null
                        // _engineTorrent first, so a requested stop never trips this).
                        unexpected = ReferenceEquals(_engineTorrent, engine);
                    }
                    if (!unexpected) return;
                    lock (Gate)
                    {
                        if (ReferenceEquals(_engineTorrent, engine))
                        {
                            _engineTorrent = null;
                            ActiveEngineSettingsSnapshot = null;
                        }
                    }
                    UncleanExitDetected?.Invoke();
                    return;
                }
            }
            catch
            {
                // Best effort; a watchdog failure must never kill the app.
            }
        });
    }

    public static void Shutdown()
    {
        Aria2Engine? torrent = null;
        Task<Aria2Engine>? startingTorrent = null;
        Aria2Engine? http = null;
        Task<Aria2Engine>? startingHttp = null;
        lock (Gate)
        {
            torrent = _engineTorrent;
            startingTorrent = _startingTorrent;
            http = _engineHttp;
            startingHttp = _startingHttp;
            _engineTorrent = null;
            _startingTorrent = null;
            _engineHttp = null;
            _startingHttp = null;
        }
        try
        {
            if (startingTorrent is not null && startingTorrent.IsCompleted && !startingTorrent.IsFaulted)
            {
                torrent = startingTorrent.Result;
            }
            if (startingHttp is not null && startingHttp.IsCompleted && !startingHttp.IsFaulted)
            {
                http = startingHttp.Result;
            }
            if (torrent is { } tEngine)
            {
                _ = tEngine.SaveSessionAsync().ContinueWith(static t => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(2));
                // D-029: aria2 rewrites the session file on save; scrub it
                // before the process exits so no credential persists at rest.
                SessionSanitizer.Sanitize(SessionFile, DownloadStore.Audit);
                _ = tEngine.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(4));
            }
            if (http is { } hEngine)
            {
                _ = hEngine.SaveSessionAsync().ContinueWith(static t => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(2));
                SessionSanitizer.Sanitize(HttpSessionFile, DownloadStore.Audit);
                _ = hEngine.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(4));
            }
        }
        catch
        {
            // Engine shutdown already attempted; owned process is killed by DisposeAsync.
        }
        finally
        {
            // The engines died with this graceful shutdown; drop our records.
            EngineOrphanCleanup.DeleteRecord(_pidRecordTorrent);
            EngineOrphanCleanup.DeleteRecord(_pidRecordHttp);
            _pidRecordTorrent = null;
            _pidRecordHttp = null;
            ActiveEngineSettingsSnapshot = null;
            DeleteSessionSentinel();
        }
    }
}
