using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Shell;

// Wires UI rows to real engine downloads: probe -> run -> pause/resume/cancel,
// with per-download crash journals under the configured temporary folder's journal subfolder and a
// downloads.json list persisted safely on every lifecycle change.
// Concurrency: new/resumed rows enter a FIFO queue; the pump starts journal
// runs while ActiveRuns < MaxConcurrentDownloads (fresh rows probe first while
// holding their slot). Manual smoke paths may bypass the gate deliberately.
public sealed class DownloadManager
{
    private static readonly IntegrityVerifier CompletedFileFinalizer = new(new SafeFileGuard(), new MotwWriter());

    // New crash journals and HLS/DASH work directories live under the
    // configurable temporary folder. Existing rows keep their recorded paths.
    private string TempRoot =>
        DownloadStorage.ResolveTempRoot(_settings().TempDirectory, DownloadStorage.DefaultRoot);
    private string JournalDir => Path.Combine(TempRoot, "journal");
    // Stable scratch space for resumable HLS/DASH runs (completed parts and a
    // plan signature). Unlike the old per-run temp directory it survives a
    // pause or a restart, and is deleted when the row completes or is removed.
    private string StreamWorkRoot => Path.Combine(TempRoot, "streams");

    private readonly HttpClient _http = BuildClient(null, "", "", null);
    // Per-proxy-profile clients, cached by profile name: journal-resumed runs
    // and later probes of the same row must ride the same route the row was
    // stamped with. Profiles are resolved from settings on first use.
    private readonly ConcurrentDictionary<string, HttpClient> _profileClients = new();
    private readonly Func<AppSettings> _settings;
    private readonly Action _persist;
    private readonly Action<bool>? _persistAllowEmpty;
    private readonly object _gate = new();
    private readonly List<DownloadRow> _queue = new();
    private readonly Dictionary<DownloadRow, List<RateLimiter>> _rowLimiterLists = new();
    // Shared aggregate speed cap across concurrently running rows.
    private RateLimiter? _limiter;
    private readonly Action<AppSettings>? _persistSettings;

    public ObservableCollection<DownloadRow> Rows { get; } = new();

    public int ActiveRuns { get; private set; }
    public int QueuedCount { get { lock (_gate) return _queue.Count; } }

    // Raised after a run slot is released and before the pump starts the next
    // row. The queue scheduler uses it to implement the reference retry policy
    // (failed row -> end of its queue -> retry after 30 s).
    public event Action<DownloadRow>? RowFinished;
    // Raised from the existing tellStatus poll after a torrent row's swarm
    // counters change. The UI aggregates visible rows on the dispatcher; no
    // second timer or engine query is created.
    public event Action<DownloadRow>? TorrentSwarmTelemetryChanged;

    // TASK 0.84 (F25 / E-84-07): watchdog re-driven from the REAL background
    // engine poll loop (after TellStatusAsync), NOT from a UI DispatcherTimer.
    // The hook runs off the UI thread (ConfigureAwait(false)), so protection
    // does not lapse when the window is minimised/hidden or the UI thread stalls.
    public static Action<IReadOnlyList<long>>? EnginePollHook;

    // TASK 0.85 (F4 / Swarm Balance Controller, AD-85-01): narrow-key-only
    // observation from the SAME existing TellStatusAsync poll (no getPeers,
    // no bitfield, no new RPC). Runs off the UI thread on ConfigureAwait(false).
    public sealed record BalancePollObservation(
        IReadOnlyDictionary<string, string> Status, int ActiveTorrents, bool EngineRunning);

    public static Action<BalancePollObservation>? BalancePollHook;

    // TASK 0.86 (F12 Health Score, read-only): per-torrent Observer narrow keys
    // from the SAME existing TellStatusAsync poll. No getPeers/bitfield on the
    // cadence, no new RPC, off the UI thread. On-demand piece reads stay in the
    // inspector only.
    public sealed record HealthPollObservation(
        string Gid, IReadOnlyDictionary<string, string> Status, bool EngineRunning);

    public static Action<IReadOnlyList<HealthPollObservation>>? HealthPollHook;

    // TASK 0.87 (F6 / AD-87-01): the Gate-attributed engine-apply hook. Set by
    // the DownloadManager instance in its ctor; invoked by the shipped
    // PiecePriorityHost's ApplyPublished event. (gid, bt-prioritize-piece value,
    // reason). Persists the per-torrent override value then reconnects the row
    // via RestartTorrentRowAsync (restart-scope), preserving payload.
    public static Func<string, string, string, System.Threading.Tasks.Task<string>>? PiecePriorityHook;

    // F6 display-only badge sink, invoked on the UI thread BEFORE the restart
    // hook clears the old GID. Without this, the badge update races the
    // restart-scope reconnect and the row can no longer be matched by GID.
    public static Action<string, string>? PiecePriorityBadgeHook;

    // F6 apply-time inputs from the real row: file size (for percent->bytes)
    // and private-tracker flag (for Gate Ask-first). Bound in the ctor.
    public static Func<string, (long? FileSize, bool IsPrivate)>? PiecePriorityInfoHook;

    // TASK 0.88 (F2): stall detection rides the SAME TellStatus narrow-key poll.
    public static Action<IReadOnlyList<HealthPollObservation>>? SwarmPollHook;

    // TASK 0.83 (F18): production rules observation from the SAME existing
    // TellStatusAsync poll (Observer narrow keys only; zero new RPC, no
    // getPeers/bitfield, off the UI thread). Privacy/metadata from SwarmPrivacyHook.
    public sealed record RulesPollObservation(
        string Gid,
        IReadOnlyDictionary<string, string> Status,
        bool IsPrivate,
        bool HasMetadata,
        string? LaneId,
        int ActiveCount,
        bool EngineRunning,
        TorrentHoldReason? HoldReason = null);

    public static Action<IReadOnlyList<RulesPollObservation>>? RulesPollHook;

    // F2 privacy + metadata availability from the shipped row (metadata absent
    // => Unknown => fail-safe private). Bound in the ctor.
    public static Func<string, (bool IsPrivate, bool HasMetadata)>? SwarmPrivacyHook;

    // Gate-attributed additive tracker substitution. (gid, tracker list, reason).
    public static Func<string, IReadOnlyList<string>, string, System.Threading.Tasks.Task<string>>? SwarmRecoveryHook;

    // TASK 0.89 (F23): Gate-attributed global binding action. (action, old PID,
    // new PID). EngineRestart uses the shipped full-restart path (new PID).
    public static Func<Gannet.Core.VpnGuard.VpnAction, int, int, System.Threading.Tasks.Task<string>>? VpnGuardHook;

    // F23 local interface socket bind address for newly constructed HttpClients
    // (existing in-flight clients are not retrofitted).
    public static IPAddress? HttpBindAddress;

    // TASK 0.90 (F24): real scan process (ArgumentList, no shell) and real file
    // MOVE for quarantine/restore. Never deletes.
    public static Func<Gannet.Core.Scanner.ScanRequest, System.Threading.Tasks.Task<Gannet.Core.Scanner.ScanObservation>>? ScannerHook;
    public static Func<Gannet.Core.Scanner.FileActionResult, System.Threading.Tasks.Task<Gannet.Core.Scanner.FileActionResult>>? ScannerFileHook;
    public static string? ScannerQuarantineDirectory;
    public static Func<int>? ScannerTimeoutProvider;

    // TASK 0.91 (F13): shipped hook that writes a user's variant selection into
    // the existing persisted DownloadRow.Dash*Id fields (no pipeline mutation).
    public static Action<string, Gannet.Core.VariantPicker.VariantSelection>? VariantSelectionHook;

    public static void ApplyVariantSelection(
        string downloadId, Gannet.Core.VariantPicker.VariantSelection selection)
        => VariantSelectionHook?.Invoke(downloadId, selection);

    // AD-91-05: releases a picker-held (deferred) row after selection/default.
    public static Action<string>? VariantHoldReleaseHook;
    public static void ReleaseVariantHold(string downloadId)
        => VariantHoldReleaseHook?.Invoke(downloadId);

    // Static completion edge for the shipped ScannerHost (RowFinished is an
    // instance event; the manager forwards it here in its ctor).
    public static Action<DownloadRow>? ScannerCompletionHook;

    public DownloadManager(Func<AppSettings> settings, Action persist, Action<AppSettings>? saveSettings = null,
        Action<bool>? persistAllowEmpty = null)
    {
        _settings = settings;
        _persist = persist;
        _persistSettings = saveSettings;
        _persistAllowEmpty = persistAllowEmpty;
        // TASK 0.87 (F6): bind the shipped engine-apply hook to this instance.
        PiecePriorityHook = ApplyPiecePriorityValueAsync;
        PiecePriorityBadgeHook = SetPiecePriorityBadge;
        PiecePriorityInfoHook = GetPiecePriorityInfo;
        // TASK 0.88 (F2): bind the shipped swarm-recovery hooks to this instance.
        SwarmPrivacyHook = GetSwarmPrivacy;
        SwarmRecoveryHook = ApplySwarmTrackerRecoveryAsync;
        VpnGuardHook = ApplyVpnGuardActionAsync;
        ScannerHook = RunScannerProcessAsync;
        ScannerFileHook = ApplyScannerFileActionAsync;
        VariantSelectionHook = ApplyVariantSelectionToRow;
        VariantHoldReleaseHook = ReleaseVariantHoldRow;
        RowFinished += row => ScannerCompletionHook?.Invoke(row);
        // TASK 0.68: the notification coordinator owns the two event edges;
        // this manager owns row/list/file state. Hook Event B so the configured
        // "When the goal is reached" action runs with full instance state.
        TorrentEngineCoordinator.SeedingCompleteHook = HandleSeedingComplete;
        SeedingGoalConfiguredHook = () => _settings().Torrents.SeedGoal != Gannet.Core.Engine.TorrentSeedGoalMode.NoSeed;
        Directory.CreateDirectory(JournalDir);
        // TASK 0.42 (Feature F1 / A1): an unclean previous session (crash or
        // hard kill without a clean stop) forces check-integrity=true on the
        // next resume regardless of the configured ReverifyExistingData mode.
        if (SharedAria2Engine.UncleanSessionDetected)
        {
            ForceVerifyOnNextResume = true;
            SharedAria2Engine.ConsumeSessionSentinel();
            DownloadStore.Audit("unclean-exit: forcing check-integrity=true on next resume");
        }
        // TASK 0.42 (Feature F1 / A1): in-session child death (crash/kill of
        // our managed aria2c) latches the same forcing for the next resume.
        SharedAria2Engine.UncleanExitDetected += () =>
        {
            ForceVerifyOnNextResume = true;
            try { DownloadStore.Audit("unclean-exit: managed aria2c child terminated unexpectedly; forcing check-integrity=true on next resume"); } catch { }
        };
    }

    // TASK 0.42 (Feature F1 / A1): crash-recovery latch. Set when the previous
    // session did not stop cleanly (or when the engine child dies
    // unexpectedly). While set, every torrent re-submission re-verifies its
    // payload (check-integrity=true) regardless of ReverifyExistingData, and
    // Resume() reattaches rows through the engine-restart path (bypassing the
    // startup-recovery gate whose stale siblings cannot exist in a fresh
    // engine). Cleared only at process exit (it is process-local, in-memory).
    internal bool ForceVerifyOnNextResume { get; private set; }

    public HttpClient Http => _http;

    // Proxy profile set support: rows carry the profile name they were stamped
    // with; unknown/absent names fall back to the direct client. HTTP profiles
    // tunnel via CONNECT (or absolute-URI for plain http), SOCKS profiles use
    // the runtime's native socks scheme support in SocketsHttpHandler.
    private HttpClient ClientFor(DownloadRow row)
    {
        if (string.Equals(row.StreamType, "browser-stream", StringComparison.OrdinalIgnoreCase))
            return BrowserBridgeHttp;
        var settings = _settings();
        var bind = HttpBindAddress;
        var bindPrefix = bind is null ? "" : $"bind={bind}|";
        // "Use the Windows system proxy" (Options > Proxy/Socks) wins over every
        // profile: the runtime resolves PAC and WPAD exactly as the browsers do.
        if (settings.UseSystemProxy)
        {
            var systemKey = BuildClientCacheKey(row.AuthUser, row.AuthPass, row.Referrer,
                row.BrowserCookies, row.UserAgent);
            return _profileClients.GetOrAdd(bindPrefix + "system|" + systemKey,
                _ => BuildClient(null, row.AuthUser, row.AuthPass, row.Referrer,
                    row.BrowserCookies, row.UserAgent, row.Url, useSystemProxy: true,
                    bindAddress: bind));
        }

        var name = ResolveProxyForScheme(settings, row.Url, row.ProxyProfileName);
        var referrer = row.Referrer;
        var cookies = row.BrowserCookies;
        if (cookies.Count == 0 && Uri.TryCreate(row.Url, UriKind.Absolute, out var rowUriForCookie))
        {
            var cached = BrowserCookieStore.GetCookiesForHost(rowUriForCookie.Host);
            if (cached.Count > 0)
            {
                cookies = cached.ToList();
            }
        }
        var userAgent = row.UserAgent;
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(row.AuthUser)
            && string.IsNullOrWhiteSpace(referrer) && cookies.Count == 0
            && string.IsNullOrWhiteSpace(userAgent))
        {
            if (bind is null) return _http;
            return _profileClients.GetOrAdd(bindPrefix + "direct",
                _ => BuildClient(null, "", "", null, bindAddress: bind));
        }
        var profile = settings.ProxyProfiles.FirstOrDefault(p => p.Name == name);
        var key = BuildClientCacheKey(row.AuthUser, row.AuthPass, referrer, cookies, userAgent);
        if (string.IsNullOrWhiteSpace(name) || profile is null
            || profile.Port is <= 0 || string.IsNullOrWhiteSpace(profile.Address))
        {
            // No usable profile: build a credential/referrer/cookie-only client
            // when any of them is present.
            if (string.IsNullOrWhiteSpace(row.AuthUser) && string.IsNullOrWhiteSpace(referrer)
                && cookies.Count == 0 && string.IsNullOrWhiteSpace(userAgent))
            {
                if (bind is null) return _http;
                return _profileClients.GetOrAdd(bindPrefix + "direct",
                    _ => BuildClient(null, "", "", null, bindAddress: bind));
            }
            return _profileClients.GetOrAdd(bindPrefix + "direct|" + key,
                _ => BuildClient(null, row.AuthUser, row.AuthPass, referrer, cookies, userAgent, row.Url,
                    bindAddress: bind));
        }
        // Credential/referrer/cookie changes rebuild the client: the key covers them.
        return _profileClients.GetOrAdd(bindPrefix + name + "|" + key,
            _ => BuildClient(profile, row.AuthUser, row.AuthPass, referrer, cookies, userAgent, row.Url,
                bindAddress: bind));
    }

    // FTP uses a raw control connection plus one data connection per transfer,
    // so it cannot use the HttpClient proxy configuration. Resolve the same
    // profile selection into a transport-neutral Core proxy description.
    internal static FtpProxySettings? ResolveFtpProxyForCrawl(AppSettings settings, string url)
    {
        // HTTP(S) crawls use their own HttpClient route; only an FTP start URL
        // needs the raw FTP tunnel.
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && FtpProtocol.IsFtp(uri)
            ? ResolveFtpProxy(settings, url, "")
            : null;
    }

    internal static FtpProxySettings? ResolveFtpProxy(AppSettings settings, string url, string stamped)
    {
        // The Windows system-proxy option overrides the profile grid. FTP has
        // no PAC-aware client of its own, so use the system FTP proxy (which
        // Windows commonly points at the HTTP proxy) for a raw tunnel.
        if (settings.UseSystemProxy)
        {
            var system = SystemProxyReader.Read();
            if (!system.Enabled) return null;
            if (TryParseProxyEndpoint(system.Ftp, out var ftpHost, out var ftpPort))
                return new FtpProxySettings(FtpProxyKind.HttpConnect, ftpHost, ftpPort);
            if (TryParseProxyEndpoint(system.Socks, out var socksHost, out var socksPort))
                return new FtpProxySettings(FtpProxyKind.Socks5, socksHost, socksPort);
            return null;
        }

        var name = ResolveProxyForScheme(settings, url, stamped);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var profile = settings.ProxyProfiles.FirstOrDefault(p => p.Name == name);
        if (profile is null || string.IsNullOrWhiteSpace(profile.Address)
            || profile.Port is <= 0 or > 65535)
        {
            // A named FTP proxy must never silently fall back to a direct
            // connection: that would bypass the route the operator selected.
            throw new InvalidOperationException($"FTP proxy profile '{name}' is missing or invalid.");
        }
        var kind = profile.Type switch
        {
            ProxyType.SOCKS5 => FtpProxyKind.Socks5,
            ProxyType.SOCKS4 => FtpProxyKind.Socks4,
            ProxyType.SOCKS4a => FtpProxyKind.Socks4a,
            _ => FtpProxyKind.HttpConnect
        };
        return new FtpProxySettings(kind, profile.Address.Trim(), profile.Port,
            profile.Username, profile.Password);
    }

    private static bool TryParseProxyEndpoint(string? value, out string host, out int port)
    {
        host = "";
        port = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
            host = uri.DnsSafeHost;
            port = uri.IsDefaultPort ? 80 : uri.Port;
            return host.Length > 0 && port is > 0 and <= 65535;
        }

        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0 || close + 1 >= text.Length || text[close + 1] != ':') return false;
            host = text[1..close];
            return int.TryParse(text[(close + 2)..], out port) && port is > 0 and <= 65535;
        }

        var colon = text.LastIndexOf(':');
        if (colon <= 0) return false;
        host = text[..colon];
        return int.TryParse(text[(colon + 1)..], out port) && port is > 0 and <= 65535;
    }

    // Options > Proxy/Socks: per-protocol routing. A row stamped with an
    // explicit profile keeps it; otherwise the scheme's own mapping wins, and an
    // unmapped scheme falls back to the shared default profile. Empty everywhere
    // means direct, exactly like before.
    private static string ResolveProxyForScheme(AppSettings settings, string url, string stamped)
    {
        var scheme = "";
        if (!string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)) scheme = uri.Scheme.ToLowerInvariant();
        var mapped = scheme switch
        {
            "http" => settings.ProxyProfileHttp,
            "https" => settings.ProxyProfileHttps,
            "ftp" => settings.ProxyProfileFtp,
            "socks" => settings.ProxyProfileSocks,
            _ => ""
        };
        if (!string.IsNullOrWhiteSpace(mapped)) return mapped;
        return stamped;
    }

    private static string BuildClientCacheKey(string authUser, string authPass,
        string referrer, IReadOnlyList<BrowserCookie> cookies, string userAgent)
    {
        var cookieText = new StringBuilder();
        foreach (var cookie in cookies)
        {
            cookieText.Append(cookie.Name).Append('=').Append(cookie.Value).Append(';')
                .Append(cookie.Domain).Append(';').Append(cookie.Path).Append(';')
                .Append(cookie.Secure ? '1' : '0').Append(cookie.HttpOnly ? '1' : '0').Append(';');
        }
        var cookieHash = cookieText.Length == 0
            ? ""
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cookieText.ToString())));
        return $"{authUser}|{authPass}|{referrer}|{cookieHash}|{userAgent}";
    }

    internal static HttpClient BuildClient(ProxyProfile? p, string authUser, string authPass,
        string? referrer = null, IReadOnlyList<BrowserCookie>? cookies = null,
        string? userAgent = null, string? targetUrl = null, bool useSystemProxy = false,
        IPAddress? bindAddress = null)
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler());
        var effectiveBindAddress = bindAddress ?? HttpBindAddress;
        if (effectiveBindAddress is not null)
        {
            handler.ConnectCallback = async (context, cancellationToken) =>
            {
                var targetEndPoint = context.DnsEndPoint;
                IReadOnlyList<IPAddress> candidates;
                if (IPAddress.TryParse(targetEndPoint.Host, out var literalIp))
                {
                    candidates = new[] { literalIp };
                }
                else
                {
                    var addresses = await Dns.GetHostAddressesAsync(targetEndPoint.Host, cancellationToken)
                        .ConfigureAwait(false);
                    var matchingFamily = Array.FindAll(addresses,
                        a => a.AddressFamily == effectiveBindAddress.AddressFamily);
                    candidates = matchingFamily.Length > 0 ? matchingFamily : addresses;
                }

                if (candidates.Count == 0)
                {
                    var socket = new Socket(effectiveBindAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        socket.NoDelay = true;
                        socket.Bind(new IPEndPoint(effectiveBindAddress, 0));
                        await socket.ConnectAsync(targetEndPoint, cancellationToken)
                            .ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }

                return await TlsPolicyFactory.ConnectFirstSuccessAsync(candidates, async (address, token) =>
                {
                    var socket = new Socket(effectiveBindAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        socket.NoDelay = true;
                        socket.Bind(new IPEndPoint(effectiveBindAddress, 0));
                        await socket.ConnectAsync(new IPEndPoint(address, targetEndPoint.Port), token)
                            .ConfigureAwait(false);
                        return (Stream)new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }, cancellationToken).ConfigureAwait(false);
            };
        }
        if (useSystemProxy)
        {
            // Options > Proxy/Socks "Get System..." / PAC: the runtime resolves the
            // machine's configured proxy, which honours PAC and WPAD scripts.
            handler.Proxy = System.Net.WebRequest.DefaultWebProxy;
            handler.UseProxy = true;
        }
        else if (p is { })
        {
            var scheme = p.Type switch
            {
                ProxyType.SOCKS5 => "socks5",
                ProxyType.SOCKS4 or ProxyType.SOCKS4a => "socks4",
                _ => "http"
            };
            var proxy = new WebProxy($"{scheme}://{p.Address.Trim()}:{p.Port}") { BypassProxyOnLocal = false };
            if (!string.IsNullOrWhiteSpace(p.Username))
            {
                proxy.Credentials = new NetworkCredential(p.Username, p.Password ?? "");
            }
            handler.Proxy = proxy;
            handler.UseProxy = true;
        }
        else
        {
            handler.UseProxy = false;
            handler.Proxy = null;
            if (effectiveBindAddress is null)
            {
                handler.ConnectCallback = TlsPolicyFactory.CreateValidatedConnectCallback(
                    new UrlGuard(), new UrlValidationContext(UrlSourceKind.UserTypedDirect));
            }
        }
        if (!string.IsNullOrWhiteSpace(authUser))
        {
            // Standard suite: the handler performs the 401 dance (Basic,
            // Digest, Negotiate) before any segment request succeeds.
            handler.Credentials = new NetworkCredential(authUser, authPass ?? "");
        }
        handler.UseCookies = true;
        handler.CookieContainer = new CookieContainer();
        var targetUri = Uri.TryCreate(targetUrl, UriKind.Absolute, out var parsedTarget)
            && parsedTarget.Scheme is "http" or "https" ? parsedTarget : null;
        if (cookies is { Count: > 0 } && targetUri is not null)
        {
            foreach (var cookie in cookies)
            {
                try
                {
                    var item = new Cookie(cookie.Name, cookie.Value,
                        string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path, cookie.Domain)
                    {
                        Secure = cookie.Secure,
                        HttpOnly = cookie.HttpOnly
                    };
                    if (cookie.ExpirationDate is > 0 and < 4102444800)
                    {
                        item.Expires = DateTimeOffset.FromUnixTimeSeconds(
                            (long)cookie.ExpirationDate.Value).UtcDateTime;
                    }
                    handler.CookieContainer.Add(targetUri, item);
                }
                catch
                {
                    // Ignore a malformed cookie; the rest of the capture still works.
                }
            }
        }
        var client = HttpProtocol.Configure(new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        });
        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent.Trim());
        }
        // Media captures carry the page that embedded the stream: hotlink
        // protection keys off the Referer header for probe and segments alike.
        if (Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri)
            && referrerUri.Scheme is "http" or "https")
        {
            client.DefaultRequestHeaders.Referrer = referrerUri;
        }
        return client;
    }

    public DownloadRow AddPendingRow(string urlText, string? directory, int? connections,
        string? description = null, string? categoryOverride = null, string? fileNameOverride = null,
        string? authUser = null, string? authPass = null, string? queue = null, string? referrer = null,
        string? streamType = null, string? dashVideoId = null, string? dashAudioId = null,
        string? dashTextId = null,
        IReadOnlyList<BrowserCookie>? browserCookies = null, string? userAgent = null,
        bool forceUniqueName = false, bool allowExistingTarget = false, int? payloadIndex = null,
        string? contentType = null, string? sourceUrl = null,
        int[]? fileSelection = null, long expectedFileSize = -1,
        IReadOnlyList<TorrentFileInfo>? selectedFiles = null,
        bool privateTorrent = false,
        bool removeUnselectedFiles = false,
        IReadOnlyList<TorrentFileInfo>? allFiles = null,
        string? torrentRootFolder = null,
        // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption.
        // When true the row points at the EXISTING payload path (never
        // collision-renamed) and the job runs check-integrity=true.
        bool seedExistingFiles = false,
        string? seedExistingTargetPath = null,
        IReadOnlyList<string>? metalinkMirrors = null,
        string? expectedSha256 = null)
    {
        EnsureQuotaWindow(_settings());
        string? seedExistingTarget = null;
        if (seedExistingFiles && !string.IsNullOrWhiteSpace(seedExistingTargetPath))
        {
            try { seedExistingTarget = Path.GetFullPath(seedExistingTargetPath!); } catch { seedExistingTarget = null; }
        }

        var settings = _settings();
        var effectiveUrl = NormalizeFtpUrl(urlText, ref authUser, ref authPass);
        var effectiveUserAgent = userAgent?.Trim();
        if (string.IsNullOrEmpty(effectiveUserAgent))
        {
            effectiveUserAgent = settings.ManualUserAgent?.Trim() ?? "";
        }
        var fileName = string.IsNullOrWhiteSpace(fileNameOverride)
            ? ExtractFileName(effectiveUrl)
            : fileNameOverride.Trim();
        // "torrent" stays distinct from "hls"/"dash" for category routing:
        // torrent rows keep DetectCategory(fileName) — Video is wrong for .iso.
        var stream = streamType?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl" or "torrent" or "browser-stream" or "mega" or "mega-zip"
            ? streamType!.Trim().ToLowerInvariant() : "";
        var magnetInfoHash = stream == "torrent"
            && MagnetLink.TryParse(effectiveUrl, out var magnetInfo, out var _)
                ? magnetInfo.InfoHash.ToLowerInvariant()
                : null;
        string categoryName;
        string saveDir;
        if (settings.DownloadOrganizationEnabled)
        {
            // Automatic category folders under the configured root (Windows
            // Downloads by default). Torrent payloads are classified by their
            // payload filename (an ISO is a Disk Image, never "Torrents");
            // only .torrent descriptors land in Torrents.
            var isTorrentDescriptor = stream == ""
                && fileName.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase);
            var isVideoStream = stream is "hls" or "dash" or "youtube" or "ytdl";
            var detected = isVideoStream
                ? Gannet.Core.Organization.DownloadOrganizer.Videos
                : Gannet.Core.Organization.DownloadOrganizer.Categorize(
                    fileName, contentType,
                    isTorrentPayload: stream == "torrent",
                    isTorrentDescriptor: isTorrentDescriptor);
            var wanted = categoryOverride?.Trim();
            if (!string.IsNullOrEmpty(wanted)
                && Gannet.Core.Organization.DownloadOrganizer.Categories.Contains(wanted))
            {
                detected = wanted;
            }
            categoryName = detected;
            var root = string.IsNullOrWhiteSpace(settings.OrganizationRoot)
                ? Gannet.Core.Organization.DownloadOrganizer.DefaultRoot()
                : settings.OrganizationRoot;
            if (string.IsNullOrEmpty(directory) || !settings.AllowCustomSaveLocations)
            {
                saveDir = Gannet.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
                    root, categoryName, settings.OrganizationFolderNames, out var orgError);
                if (!string.IsNullOrEmpty(orgError))
                    System.Diagnostics.Debug.WriteLine("download organization: " + orgError);
            }
            else
            {
                saveDir = directory;
            }
        }
        else
        {
            var category = stream.Length > 0 && stream != "youtube" && stream != "torrent" && stream != "mega" && stream != "mega-zip"
                ? CategoryTaxonomy.All.FirstOrDefault(c => c.Name == "Video") ?? CategoryTaxonomy.General
                : CategoryTaxonomy.DetectCategory(fileName);
            if (categoryOverride is { } wanted2 && wanted2 != category.Name)
            {
                category = CategoryTaxonomy.All.FirstOrDefault(c => c.Name == wanted2) ?? CategoryTaxonomy.General;
            }
            categoryName = category.Name;
            // Category routing is a "categories basic" MVP behavior: files added
            // without an explicit save directory land in the category's resolved
            // folder (user-defined categories may carry a rooted absolute dir).
            saveDir = string.IsNullOrEmpty(directory)
                ? category.ResolveDir(settings.DefaultDirectory)
                : directory;
        }
        // TASK 0.44 (Feature F3 / A3): the default destination for saving
        // .torrent metadata files (a plain-HTTP descriptor row) is the
        // configured TorrentFileFolder, falling back to <downloads>\Torrents.
        // An explicitly picked directory wins as before; only the DEFAULT is
        // redirected.
        if (string.IsNullOrWhiteSpace(directory)
            && stream.Length == 0
            && fileName.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
        {
            saveDir = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveTorrentFileDirectory(
                settings.Torrents, settings.DefaultDirectory);
        }
        var (resolvedUser, resolvedPass) = settings.ResolveLoginForUrl(effectiveUrl, authUser, authPass);
        var persistedSelection = selectedFiles is { Count: > 0 } rawSelectedFiles
            ? rawSelectedFiles
                .GroupBy(f => f.Index)
                .Select(g => g.First())
                .OrderBy(f => f.Index)
                .Select(f => new PersistedTorrentFile { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
                .ToList()
            : null;
        var resolvedSelection = persistedSelection is { Count: > 0 }
            ? persistedSelection.Select(f => f.Index).ToArray()
            : (fileSelection is { Length: > 0 } rawSelection
                ? rawSelection.Where(i => i > 0).Distinct().OrderBy(i => i).ToArray()
                : null);
        if (resolvedSelection is { Length: 0 }) resolvedSelection = null;
        var expectedTotal = expectedFileSize > 0
            ? expectedFileSize
            : persistedSelection is { Count: > 0 }
                ? persistedSelection.Sum(f => f.Length)
                : -1;
        var multiFileTorrent = stream == "torrent" && persistedSelection is { Count: > 1 };
        var resumeTarget = stream == "torrent"
            && !forceUniqueName
            && File.Exists(Path.Combine(saveDir, fileName + ".aria2"))
            && File.Exists(Path.Combine(saveDir, fileName))
                ? Path.Combine(saveDir, fileName)
                : null;
        var effectiveCookies = browserCookies?.ToList() ?? new();
        if (effectiveCookies.Count == 0 && Uri.TryCreate(effectiveUrl, UriKind.Absolute, out var targetUriForCookie))
        {
            var cached = BrowserCookieStore.GetCookiesForHost(targetUriForCookie.Host);
            if (cached.Count > 0)
            {
                effectiveCookies.AddRange(cached);
            }
        }

        var row = new DownloadRow
        {
            Url = effectiveUrl,
            TargetPath = resumeTarget
                ?? seedExistingTarget
                ?? (multiFileTorrent
                    // aria2 lays out a multi-file torrent under <dir>/<info name>.
                    // That folder name is not ours to rename, so use the exact
                    // root even if a pre-existing folder sits there; aria2's
                    // no-overwrite rule protects whatever it finds inside.
                    ? Path.Combine(saveDir, fileName)
                    : MakeTargetPathNamed(fileName, saveDir, Rows.Select(r => r.TargetPath),
                        forceUniqueName, allowExistingTarget)),
            JournalPath = Path.Combine(JournalDir, $"{Guid.NewGuid():N}.state.json"),
            SourceUrl = string.IsNullOrWhiteSpace(sourceUrl) ? "" : sourceUrl.Trim(),
            Connections = settings.ResolveConnectionsForUrl(effectiveUrl, connections),
            Category = categoryName,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            ProxyProfileName = settings.DefaultProxyProfile ?? "",
            AuthUser = resolvedUser,
            AuthPass = resolvedPass,
            Referrer = referrer ?? "",
            ParentUrl = referrer ?? "",
            BrowserCookies = effectiveCookies,
            UserAgent = effectiveUserAgent,
            Queue = QueueNames.NormalizeKey(queue),
            StreamType = stream,
            DashVideoId = dashVideoId?.Trim() ?? "",
            DashAudioId = dashAudioId?.Trim() ?? "",
            DashTextId = dashTextId?.Trim() ?? "",
            AllowOverwrite = allowExistingTarget,
            TorrentPayloadIndex = payloadIndex,
            TorrentFileSelection = resolvedSelection,
            TorrentIsPrivate = privateTorrent,
            TorrentInfoHash = magnetInfoHash ?? "",
            TorrentSelectedFiles = persistedSelection,
            TorrentRootFolder = (torrentRootFolder ?? string.Empty).Trim(),
            TorrentRemoveUnselectedFiles = removeUnselectedFiles,
            SeedExistingFiles = seedExistingFiles,
            MetalinkMirrors = metalinkMirrors,
            ExpectedSha256 = expectedSha256,
            TorrentAllFiles = allFiles is { Count: > 0 } fullList
                ? fullList.Select(f => new PersistedTorrentFile { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) }).ToList()
                : null,
            State = DownloadState.Probing
        };
        if (expectedTotal > 0)
        {
            // Seed the expected total so a magnet row created with picked
            // files knows the exact number of bytes before aria2 reports
            // progress.
            row.NoteProgress(0, expectedTotal);
        }
        Rows.Add(row);
        TryRestoreOverridesFromInfoHash(row);
        _persist();
        return row;
    }

    public Task<DownloadRow> AddFromUrlAsync(string urlText, string? directory, int? connections,
        string? description = null, string? categoryOverride = null, string? fileNameOverride = null,
        string? authUser = null, string? authPass = null, string? queue = null, string? referrer = null,
        string? streamType = null, string? dashVideoId = null, string? dashAudioId = null,
        string? dashTextId = null,
        IReadOnlyList<BrowserCookie>? browserCookies = null, string? userAgent = null,
        bool forceUniqueName = false, bool allowExistingTarget = false, int? payloadIndex = null,
        string? contentType = null, string? sourceUrl = null,
        int[]? fileSelection = null, long expectedFileSize = -1,
        IReadOnlyList<TorrentFileInfo>? selectedFiles = null,
        bool privateTorrent = false,
        bool removeUnselectedFiles = false,
        IReadOnlyList<TorrentFileInfo>? allFiles = null,
        string? torrentRootFolder = null,
        // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption.
        bool seedExistingFiles = false,
        string? seedExistingTargetPath = null,
        IReadOnlyList<string>? metalinkMirrors = null,
        string? expectedSha256 = null)
    {
        if (TryReuseBrowserCaptureDuplicate(urlText, fileNameOverride, referrer, streamType,
                forceUniqueName, sourceUrl, expectedFileSize) is { } existing)
        {
            return Task.FromResult(existing);
        }
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl, fileSelection, expectedFileSize, selectedFiles, privateTorrent,
            removeUnselectedFiles, allFiles, torrentRootFolder, seedExistingFiles, seedExistingTargetPath,
            metalinkMirrors, expectedSha256);
        row.NeedsFreshProbe = true;
        Enqueue(row);
        return Task.FromResult(row);
    }

    // Local-file basket intake: the source is read-only. A new destination row
    // is allocated exactly once, copied in the background, and marked complete
    // only after the destination file is closed. Incomplete destinations are
    // newly created owned targets and are removed on failure; the source is
    // never deleted or modified.
    public async Task<DownloadRow> AddLocalFileCopyAsync(string sourcePath, string? directory = null,
        string? queue = null, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("source path is required", nameof(sourcePath));

        var source = new FileInfo(sourcePath);
        if (!source.Exists) throw new FileNotFoundException("source file was not found", sourcePath);

        var sourceUri = new Uri(source.FullName).AbsoluteUri;
        var row = AddPendingRow(sourceUri, directory, connections: null, description,
            categoryOverride: null, fileNameOverride: source.Name, queue: queue);
        row.NeedsFreshProbe = false;
        var journal = row.JournalPath;
        var stagedPath = StagingPath(row);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(row.TargetPath)!);
            try { if (File.Exists(stagedPath)) File.Delete(stagedPath); } catch { }
            row.SetTerminated(DownloadState.Running);
            await System.Threading.Tasks.Task.Run(async () =>
            {
                const int bufferSize = 1024 * 1024;
                var total = source.Length;
                row.NoteProgress(0, Math.Max(total, 1));
                await using var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
                await using var output = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
                var buffer = new byte[bufferSize];
                long copied = 0;
                while (true)
                {
                    var read = await input.ReadAsync(buffer).ConfigureAwait(false);
                    if (read <= 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    copied += read;
                    row.NoteProgress(copied, Math.Max(total, copied));
                }
                await output.FlushAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            var finalization = await CompletedFileFinalizer.FinalizeCompletedFileAsync(
                Path.GetDirectoryName(row.TargetPath)!, stagedPath, row.TargetPath, source.Length,
                sourceUrl: new Uri(sourceUri), collisionPolicy: DestinationCollisionPolicy.FailIfExists);
            if (!finalization.Succeeded)
                throw new IOException(finalization.Reason ?? finalization.ErrorCode ?? "Local file finalization failed.");
            row.TargetPath = finalization.FinalFilePath!;
            row.NoteProgress(source.Length, Math.Max(source.Length, 1));
            row.SetTerminated(DownloadState.Completed);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(stagedPath)) File.Delete(stagedPath); } catch { }
            try { if (File.Exists(journal)) File.Delete(journal); } catch { }
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            _persist();
        }
        return row;
    }

    // Adds a file that was already saved or moved into its destination (e.g. browser staged download).
    public DownloadRow AddCompletedLocalFile(string finalPath, string url, string? category = null,
        string? queue = null, string? description = null)
    {
        var fileInfo = new FileInfo(finalPath);
        if (!fileInfo.Exists) throw new FileNotFoundException("Completed local file was not found.", finalPath);
        if (fileInfo.Length == 0) throw new InvalidDataException("Completed local file is empty.");
        var dir = fileInfo.DirectoryName;
        var name = fileInfo.Name;
        var row = AddPendingRow(url, dir, connections: 1, description,
            categoryOverride: category, fileNameOverride: name, queue: queue, allowExistingTarget: true);
        row.TargetPath = finalPath;
        row.NeedsFreshProbe = false;
        var total = fileInfo.Exists ? fileInfo.Length : 0;
        row.NoteProgress(total, Math.Max(total, 1));
        row.SetTerminated(DownloadState.Completed);
        _persist();
        return row;
    }

    // Deferred add ("Add Later" in the File Info dialog): the row joins its
    // lane's queue WITHOUT opening the limiter now. Unlike Enqueue there is no
    // pump call, so the row waits for a user Resume or for the pump that fires
    // when another download completes — the deferred task is listed and
    // persisted from the moment the dialog closes.
    public Task<DownloadRow> AddFromUrlDeferredAsync(string urlText, string? directory, int? connections,
        string? description = null, string? categoryOverride = null, string? fileNameOverride = null,
        string? authUser = null, string? authPass = null, string? queue = null,
        string? referrer = null, IReadOnlyList<BrowserCookie>? browserCookies = null, string? userAgent = null,
        string? streamType = null, string? dashVideoId = null, string? dashAudioId = null,
        string? dashTextId = null,
        bool forceUniqueName = false, bool allowExistingTarget = false, int? payloadIndex = null,
        string? contentType = null, string? sourceUrl = null,
        int[]? fileSelection = null, long expectedFileSize = -1,
        IReadOnlyList<TorrentFileInfo>? selectedFiles = null,
        bool privateTorrent = false,
        bool removeUnselectedFiles = false,
        IReadOnlyList<TorrentFileInfo>? allFiles = null,
        string? torrentRootFolder = null,
        // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption.
        bool seedExistingFiles = false,
        string? seedExistingTargetPath = null,
        IReadOnlyList<string>? metalinkMirrors = null,
        string? expectedSha256 = null)
    {
        if (TryReuseBrowserCaptureDuplicate(urlText, fileNameOverride, referrer, streamType,
                forceUniqueName, sourceUrl, expectedFileSize) is { } existing)
        {
            return Task.FromResult(existing);
        }
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl, fileSelection, expectedFileSize, selectedFiles, privateTorrent,
            removeUnselectedFiles, allFiles, torrentRootFolder, seedExistingFiles, seedExistingTargetPath,
            metalinkMirrors, expectedSha256);
        row.NeedsFreshProbe = true;
        EnqueueDeferred(row);
        return Task.FromResult(row);
    }

    // Held add (untrusted browser batch): the row is listed and persisted but
    // never enters the pump queue, so a batch that arrives without an explicit
    // operator confirmation cannot start downloads on its own. Resume/Start
    // Queue is the only path out of this state.
    public Task<DownloadRow> AddFromUrlHeldAsync(string urlText, string? directory, int? connections,
        string? description = null, string? categoryOverride = null, string? fileNameOverride = null,
        string? authUser = null, string? authPass = null, string? queue = null, string? referrer = null,
        string? streamType = null, string? dashVideoId = null, string? dashAudioId = null,
        string? dashTextId = null,
        IReadOnlyList<BrowserCookie>? browserCookies = null, string? userAgent = null,
        bool forceUniqueName = false, bool allowExistingTarget = false, int? payloadIndex = null,
        string? contentType = null, string? sourceUrl = null,
        int[]? fileSelection = null, long expectedFileSize = -1,
        IReadOnlyList<TorrentFileInfo>? selectedFiles = null,
        bool privateTorrent = false,
        bool removeUnselectedFiles = false,
        IReadOnlyList<TorrentFileInfo>? allFiles = null,
        string? torrentRootFolder = null,
        // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption.
        bool seedExistingFiles = false,
        string? seedExistingTargetPath = null,
        IReadOnlyList<string>? metalinkMirrors = null,
        string? expectedSha256 = null)
    {
        if (TryReuseBrowserCaptureDuplicate(urlText, fileNameOverride, referrer, streamType,
                forceUniqueName, sourceUrl, expectedFileSize) is { } existing)
        {
            return Task.FromResult(existing);
        }
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl, fileSelection, expectedFileSize, selectedFiles, privateTorrent,
            removeUnselectedFiles, allFiles, torrentRootFolder, seedExistingFiles, seedExistingTargetPath,
            metalinkMirrors, expectedSha256);
        row.NeedsFreshProbe = true;
        row.IsHeld = true;
        row.SetTerminated(DownloadState.Paused);
        _persist();
        return Task.FromResult(row);
    }

    internal static readonly TimeSpan BrowserCaptureDedupeWindow = TimeSpan.FromSeconds(120);

    internal static bool IsDuplicateBrowserCaptureRow(
        DownloadRow existing,
        string? rawFileName,
        long expectedTotalSize,
        string? parentUrl,
        string? sourceUrl,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (existing.State is not (DownloadState.Running or DownloadState.Paused or DownloadState.Queued or DownloadState.Probing))
            return false;
        if (string.IsNullOrWhiteSpace(rawFileName) ||
            !string.Equals(existing.FileNameText, rawFileName.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (expectedTotalSize <= 0 || existing.TotalSize <= 0 || existing.TotalSize != expectedTotalSize)
            return false;

        var hasBothParents = !string.IsNullOrWhiteSpace(existing.ParentUrl) && !string.IsNullOrWhiteSpace(parentUrl);
        if (hasBothParents)
        {
            if (!string.Equals(existing.ParentUrl.Trim(), parentUrl!.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(existing.SourceUrl) || string.IsNullOrWhiteSpace(sourceUrl) ||
                !string.Equals(existing.SourceUrl.Trim(), sourceUrl.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
        }

        var timestampUtc = existing.LastAttemptUtc ?? existing.StartedUtc;
        if (timestampUtc is null)
            return false;

        return utcNow - timestampUtc.Value <= BrowserCaptureDedupeWindow;
    }

    internal DownloadRow? FindDuplicateBrowserCapture(
        string? rawFileName,
        long expectedTotalSize,
        string? parentUrl,
        string? sourceUrl,
        DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        foreach (var existing in Rows)
        {
            if (IsDuplicateBrowserCaptureRow(existing, rawFileName, expectedTotalSize, parentUrl, sourceUrl, now))
                return existing;
        }
        return null;
    }

    private DownloadRow? TryReuseBrowserCaptureDuplicate(
        string urlText,
        string? fileNameOverride,
        string? referrer,
        string? streamType,
        bool forceUniqueName,
        string? sourceUrl,
        long expectedFileSize)
    {
        if (forceUniqueName) return null;
        if (!string.Equals(streamType?.Trim(), "browser-stream", StringComparison.OrdinalIgnoreCase))
            return null;

        var rawFileName = string.IsNullOrWhiteSpace(fileNameOverride)
            ? ExtractFileName(urlText)
            : fileNameOverride.Trim();
        var existing = FindDuplicateBrowserCapture(rawFileName, expectedFileSize, referrer, sourceUrl);
        if (existing is not null)
        {
            BrowserStreamServer.Current?.CancelByDownloadUrl(urlText);
        }
        return existing;
    }

    public IReadOnlyList<DownloadRow> FindDuplicateLinks(string? urlText,
        string? dashVideoId = null, string? dashAudioId = null, string? dashTextId = null)
    {
        var url = urlText?.Trim() ?? "";
        if (url.Length == 0) return Array.Empty<DownloadRow>();
        var video = dashVideoId?.Trim() ?? "";
        var audio = dashAudioId?.Trim() ?? "";
        var text = dashTextId?.Trim() ?? "";
        var hasStreamKey = video.Length > 0 || audio.Length > 0 || text.Length > 0;
        return Rows
            .Where(r => r.State is not (DownloadState.Error or DownloadState.Cancelled)
                && string.Equals((r.Url ?? "").Trim(), url, StringComparison.OrdinalIgnoreCase)
                && (!hasStreamKey
                    || (string.Equals(r.DashVideoId, video, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(r.DashAudioId, audio, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(r.DashTextId, text, StringComparison.OrdinalIgnoreCase))))
            .ToList();
    }

    // Overwrite is destructive: settle an active writer first, then drop the
    // old row, target and journal before the caller adds the replacement.
    public async Task<bool> RemoveDuplicateForOverwriteAsync(DownloadRow row)
    {
        if (row.State == DownloadState.Running)
        {
            row.SuppressPauseSound = true;
            Pause(row);
        }
        for (var i = 0; i < 100 && row.State is DownloadState.Running or DownloadState.Probing; i++)
            await Task.Delay(50);
        if (row.State is DownloadState.Running or DownloadState.Probing) return false;

        var target = row.TargetPath;
        var journal = row.JournalPath;
        try { if (File.Exists(target)) File.Delete(target); }
        catch { return false; }

        RemoveAt(row);
        try { if (File.Exists(journal)) File.Delete(journal); } catch { }
        return true;
    }

    private static DateTime NormalizeUtc(DateTime value)
        => value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    // Stops a provisional or active transfer when parking the row into a
    // deferred or scheduled queue slot. Bumping RunGeneration before cancelling
    // ensures stale completion and cancellation handlers ignore this park.
    private static bool StopActiveRunForPark(DownloadRow row)
    {
        if (row.State is not (DownloadState.Running or DownloadState.Probing or DownloadState.Seeding))
            return false;
        row.IsPauseRequested = false;
        row.ManualPause = false;
        row.RunGeneration++;
        try { row.Cts.Cancel(); } catch { }
        return true;
    }

    public void ScheduleRow(DownloadRow row, DateTime startUtc)
    {
        StopActiveRunForPark(row);
        row.IsPauseRequested = false;
        row.ManualPause = false;
        row.IsHeld = false;
        row.IsDeferred = true;
        row.ScheduledStartUtc = NormalizeUtc(startUtc);
        lock (_gate)
        {
            if (!_queue.Contains(row)) _queue.Add(row);
        }
        if (row.State != DownloadState.Queued) row.SetTerminated(DownloadState.Queued);
        _persist();
    }

    public void ChangeSchedule(DownloadRow row, DateTime startUtc)
    {
        if (row.ScheduledStartUtc is null) return;
        row.ScheduledStartUtc = NormalizeUtc(startUtc);
        _persist();
    }

    public void RemoveSchedule(DownloadRow row)
    {
        if (row.ScheduledStartUtc is null) return;
        row.ScheduledStartUtc = null;
        _persist();
    }

    public int ReleaseDueScheduledRows(DateTime utcNow)
    {
        var nowUtc = NormalizeUtc(utcNow);
        var count = 0;
        lock (_gate)
        {
            foreach (var row in Rows)
            {
                if (row.State == DownloadState.Queued
                    && row.ScheduledStartUtc is { } scheduled
                    && scheduled <= nowUtc)
                {
                    row.ScheduledStartUtc = null;
                    row.IsDeferred = false;
                    if (!_queue.Contains(row)) _queue.Add(row);
                    count++;
                }
            }
        }
        if (count == 0) return 0;
        _persist();
        Pump();
        return count;
    }

    public DateTime? NextScheduledStartUtc()
    {
        lock (_gate)
        {
            DateTime? earliest = null;
            foreach (var row in Rows)
            {
                if (row.ScheduledStartUtc is not { } s) continue;
                if (earliest is null || s < earliest.Value) earliest = s;
            }
            return earliest;
        }
    }

    public bool HasScheduledRowWithin(DateTime utcNow, TimeSpan window)
    {
        var cutoff = NormalizeUtc(utcNow) + window;
        lock (_gate)
        {
            return Rows.Any(r => r.ScheduledStartUtc is { } s && s <= cutoff);
        }
    }

    public void EnqueueDeferred(DownloadRow row)
    {
        var stoppedActive = StopActiveRunForPark(row);
        row.IsHeld = false;
        // "Add Later" parks the row in the lane queue without ever opening the
        // limiter, so it must also be immune to the periodic PumpQueued tick.
        row.IsDeferred = true;
        var added = false;
        lock (_gate)
        {
            if (!_queue.Contains(row))
            {
                _queue.Add(row);
                added = true;
            }
        }
        if (!added && !stoppedActive && row.State == DownloadState.Queued) return;
        if (row.State != DownloadState.Queued) row.SetTerminated(DownloadState.Queued);
        _persist();
    }

    public void Enqueue(DownloadRow row, bool jumpFront = false)
    {
        // Any explicit start path ends the unconfirmed-batch hold. Automatic
        // scheduling filters held rows out before it calls Enqueue. An explicit
        // enqueue is also an explicit start, so the deferred flag goes away.
        row.IsHeld = false;
        row.IsDeferred = false;
        row.ScheduledStartUtc = null;
        lock (_gate)
        {
            if (_queue.Contains(row)) return;
            if (jumpFront) _queue.Insert(0, row); else _queue.Add(row);
        }
        row.SetTerminated(DownloadState.Queued);
        _persist();
        Pump();
    }

    private void Pump()
    {
        lock (_gate)
        {
            var max = Math.Clamp(_settings().MaxConcurrentDownloads, 1, 20);
            while (ActiveRuns < max && _queue.Count > 0)
            {
                if (QuotaReached(_settings()))
                {
                    // Daily quota consumed: the queued row keeps its place in
                    // line and the pump waits for the day to roll over.
                    break;
                }
                // Deferred rows hold their place in line but are never started
                // by a pump: they run only on an explicit Resume or lane Start.
                var next = _queue.FindIndex(r => !r.IsDeferred && r.ScheduledStartUtc is null);
                if (next < 0) break;
                var row = _queue[next];
                _queue.RemoveAt(next);
                ActiveRuns++;
                row.SetTerminated(DownloadState.Running);
                _persist();
                _ = row.NeedsFreshProbe ? LaunchFresh(row) : LaunchJournal(row);
            }
        }
    }

    // Quota bookkeeping: bytes are credited when a download COMPLETES
    // (v1 approximation: a resumed row counts its full size on the day it
    // completes), the counter resets on the first activity of a new window, and
    // reaching the cap pauses in-flight rows and holds the queue. The window is
    // a day or, when Options > Connection selects the hourly meter, an hour.
    internal void EnsureQuotaDay(AppSettings settings)
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        if (string.Equals(settings.QuotaDayStamp, today, StringComparison.Ordinal)) return;
        settings.QuotaDayStamp = today;
        settings.BytesToday = 0;
        _persist();
        // Day-roll writes settings.json immediately: a crash right after
        // midnight must not restore yesterday's counts.
        _persistSettings?.Invoke(settings);
    }

    internal void EnsureQuotaWindow(AppSettings settings)
    {
        if (string.Equals(settings.QuotaWindow, "hour", StringComparison.OrdinalIgnoreCase))
        {
            EnsureQuotaHour(settings);
            return;
        }
        EnsureQuotaDay(settings);
    }

    internal void EnsureQuotaHour(AppSettings settings)
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd:HH");
        if (string.Equals(settings.QuotaHourStamp, stamp, StringComparison.Ordinal)) return;
        settings.QuotaHourStamp = stamp;
        settings.BytesThisHour = 0;
        _persist();
        // An hour-roll must also survive a hard exit, exactly like the day-roll.
        _persistSettings?.Invoke(settings);
    }

    internal bool QuotaReached(AppSettings settings)
    {
        if (string.Equals(settings.QuotaWindow, "hour", StringComparison.OrdinalIgnoreCase))
        {
            return settings.BytesQuotaPerDay > 0
                   && Math.Max(settings.BytesThisHour, 0) >= settings.BytesQuotaPerDay;
        }
        return settings.BytesQuotaPerDay > 0 && Math.Max(settings.BytesToday, 0) >= settings.BytesQuotaPerDay;
    }

    internal void RegisterQuotaBytesForRow(DownloadRow row) => RegisterQuotaBytes(row);

    // Public entry for the dispatcher (CompletionActionDispatcher) to credit a
    // finished torrent cycle into the quota window; shares the HTTP path.
    internal static void EnqueuePayloadCompleteIntentsForRow(DownloadRow row)
    {
        try
        {
            Gannet.Core.Engine.CompletionOutbox.EnqueuePayloadComplete(
                row.JournalPath,
                row.TorrentInfoHash ?? string.Empty,
                row.CycleId,
                CompletionActionDispatcher.IntentsFor(row));
        }
        catch
        {
            // Never let intent persistence break the download path.
        }
    }

    private void RegisterQuotaBytes(DownloadRow row)
    {
        var settings = _settings();
        if (settings.BytesQuotaPerDay <= 0) return;
        EnsureQuotaWindow(settings);
        settings.BytesToday += Math.Max(row.TotalSize, 0);
        settings.BytesThisHour += Math.Max(row.TotalSize, 0);
        var reached = QuotaReached(settings);
        // Daily totals must survive a hard exit (kill/crash), so settings.json
        // is rewritten here instead of waiting for a graceful close.
        _persistSettings?.Invoke(settings);
        _persist();
        if (!reached) return;
        foreach (var running in Rows.Where(r => r.State == DownloadState.Running).ToList())
        {
            // The quota limiter pauses the row, not the user: when the window
            // rolls over the scheduler may resume it.
            Pause(running, userInitiated: false);
        }
    }

    // TASK 0.68: the per-job snapshot is the contract handed to aria2 - never
    // the current global setting (which may have changed since submission).
    // Homes the per-job contract; for a row persisted BEFORE the snapshot was
    // stamped (race on fast jobs), fall back to the live seeding goal so a
    // configured 30 s seed is never misread as Don't-seed.
    internal static Func<bool>? SeedingGoalConfiguredHook { get; set; }

    internal static bool TorrentSeedingConfigured(DownloadRow row)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(row.TorrentJobOptionsSnapshotJson))
            {
                var snapshot = System.Text.Json.JsonSerializer
                    .Deserialize<Gannet.Core.Engine.TorrentJobOptionsSnapshot>(row.TorrentJobOptionsSnapshotJson);
                return snapshot?.SeedGoal != Gannet.Core.Engine.TorrentSeedGoalMode.NoSeed;
            }
        }
        catch { }
        return SeedingGoalConfiguredHook?.Invoke() ?? false;
    }

    // TASK 0.68: Event B (aria2.onDownloadComplete / seeding goal reached).
    // Audits the seeding edge and executes the configured goal action. Removing
    // the row NEVER deletes payload files (DiscardStreamWork only touches
    // HLS/DASH scratch dirs), and downloads.json is persisted even when empty.
    private void HandleSeedingComplete(DownloadRow row)
    {
        var goalAction = _settings().Torrents.SeedCompletionAction.ToGoalAction();
        try
        {
            DownloadStore.Audit($"torrent-seeding-complete: id={row.CycleId} infohash={row.TorrentInfoHash} action={goalAction}");
        }
        catch { }
        if (goalAction != TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles) return;

        var seedingWasConfigured = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(row.TorrentJobOptionsSnapshotJson))
            {
                var snapshot = System.Text.Json.JsonSerializer
                    .Deserialize<Gannet.Core.Engine.TorrentJobOptionsSnapshot>(row.TorrentJobOptionsSnapshotJson);
                seedingWasConfigured = snapshot?.SeedGoal != Gannet.Core.Engine.TorrentSeedGoalMode.NoSeed;
            }
            else seedingWasConfigured = _settings().Torrents.SeedGoal != Gannet.Core.Engine.TorrentSeedGoalMode.NoSeed;
        }
        catch { }
        if (!seedingWasConfigured) return;

        try
        {
            RemoveAt(row, allowEmptyStore: true);
            DownloadStore.Audit($"torrent-seed-goal-reached-removed: id={row.CycleId} infohash={row.TorrentInfoHash} payloadPreserved=true");
        }
        catch (Exception ex)
        {
            try { DownloadStore.Audit($"torrent-seed-goal-reached-removed: id={row.CycleId} infohash={row.TorrentInfoHash} payloadPreserved=false error={ex.Message}"); } catch { }
        }
    }

    // Payload-completion edge (Event A / onBtDownloadComplete equivalent).
    // Fires once, even if seeding continues for minutes afterwards.
    internal static void AuditPayloadComplete(DownloadRow row, bool seeding)
    {
        try
        {
            DownloadStore.Audit($"torrent-payload-complete: id={row.CycleId} infohash={row.TorrentInfoHash} seeding={(seeding ? "true" : "false")}");
        }
        catch { }
    }

    // Final torrent completion. Engine fact: status==\"complete\" (seeding over
    // or Don't-seed). Idempotent: when the coordination path already moved the
    // row to Completed (e.g. Event B or a fast don't-seed Event A), this only
    // re-asserts the seeding facts and persists.
    private void ApplyTorrentPayloadFinal(DownloadRow row, BitTorrentDownloader.Result verify, bool countQuota)
    {
        // Event A may already have fired while seeding was active; remember it
        // so Event B can audit the seeding edge and run the goal action.
        var hadPayloadEdge = row.PayloadCompleteAtUtc is not null;
        row.NoteProgress(Math.Max(verify.WrittenBytes, 0), Math.Max(verify.WrittenBytes, 0));
        if (!verify.Completed)
        {
            row.SetTerminated(DownloadState.Error, verify.Error ?? "Torrent payload verification failed.");
            _persist();
            return;
        }
        EnqueuePayloadCompleteIntentsForRow(row);
        if (row.PayloadCompleteAtUtc is null)
        {
            row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
            AuditPayloadComplete(row, seeding: false);
        }
        row.SeedingActive = false;
        row.SeedingStopped = true;
        if (row.State != DownloadState.Completed)
        {
            row.SetTerminated(DownloadState.Completed);
            if (countQuota) RegisterQuotaBytes(row);
        }
        _persist();
        if (hadPayloadEdge) HandleSeedingComplete(row);
    }

    // Payload completion reconciliation from the engine poll. The WebSocket
    // notification path can miss the payload-complete event (the listener may
    // attach after the job already reached the seeding phase), so the poll
    // independently promotes a verified payload to the Seeding state. Every
    // guard is cheap; the method only does work once per payload completion.
    private void TryApplyTorrentSeedingFromPoll(DownloadRow row, System.Text.Json.Nodes.JsonNode? statusNode,
        long expectedPayloadSize, IReadOnlyList<Gannet.Core.Engine.TorrentFileInfo>? selectedFiles)
    {
        if (row.PayloadCompleteAtUtc is not null) return;
        if (statusNode is null) return;
        var st = statusNode["status"]?.ToString();
        if (!string.Equals(st, "active", StringComparison.OrdinalIgnoreCase)) return;
        var isSeeder = string.Equals(statusNode["seeder"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        // TASK 0.69 Seam 1: completedLength >= totalLength while aria2 still
        // reports active/seeder is NOT completion - it is the seeding phase.
        // The pure helper is the single source of truth for that decision.
        var completed = long.TryParse(statusNode["completedLength"]?.ToString(), out var cd) ? cd : 0;
        var total = long.TryParse(statusNode["totalLength"]?.ToString(), out var tl) ? tl : 0;
        var seedingBySize = Gannet.Core.Engine.TorrentSeedingLifecycle.MustRemainSeeding(
            st, isSeeder, completed, total);
        if (!isSeeder && !seedingBySize && !TorrentSeedingConfigured(row)) return;
        // D-031 / TASK 0.21: aria2's control artefact proves the job never finished; a
        // size-based verify proves nothing about piece integrity. Refuse the
        // promotion outright when it is present or cannot be inspected.
        if (TorrentControlMarkers.GetControlState(row.TargetPath, row.TorrentRootFolder) != TorrentControlState.Absent) return;
        var verify = BitTorrentDownloader.VerifyPayloadSelection(row.TargetPath, expectedPayloadSize, selectedFiles);
        if (!verify.Completed) return;
        row.NoteProgress(verify.WrittenBytes, verify.WrittenBytes);
        EnqueuePayloadCompleteIntentsForRow(row);
        row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
        AuditPayloadComplete(row, seeding: true);
        row.SeedingActive = true;
        row.SeedingStopped = false;
        row.SetTorrentSeeding();
        _persist();
    }

    private async Task LaunchFresh(DownloadRow row)
    {
        try
        {
            row.LastResumeDecision = null;
            row.SetTerminated(DownloadState.Probing);
            await RunRowAsync(row);
        }
        catch (Exception ex)
        {
            // Probe failures surface as row errors; nothing may silently keep
            // the row in Probing forever with no retry path.
            row.SetTerminated(DownloadState.Error, ex.Message);
            _persist();
        }
        finally
        {
            OnSlotFreed(row);
        }
    }

    private async Task LaunchJournal(DownloadRow row)
    {
        try
        {
            var journal = TryReadJournal(row.JournalPath);
            if (journal is null || journal.TotalSize <= 0 || journal.Segments.Count == 0)
            {
                // The journal disappeared or cannot describe a resumable file;
                // fall back to a fresh probe instead of trusting it.
                row.NeedsFreshProbe = true;
                row.LastResumeDecision = null;
                await RunRowAsync(row);
                return;
            }

            row.SetTerminated(DownloadState.Probing);
            DownloadJournalData probe;
            try
            {
                var uri = new Uri(journal.Url);
                var isFtp = FtpProtocol.IsFtp(uri);
                probe = await SegmentedDownloader.ProbeAsync(ClientFor(row), uri,
                    isFtp ? FtpProtocol.CredentialsFor(uri, row.AuthUser, row.AuthPass) : null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A transient probe failure must not destroy resumable bytes:
                // keep the journal and partial file for the next attempt.
                row.SetTerminated(DownloadState.Error, "Resume validation failed: " + ex.Message);
                _persist();
                return;
            }

            if (probe.TotalSize <= 0)
            {
                row.SetTerminated(DownloadState.Error, "Resume validation failed: server did not report a file size.");
                _persist();
                return;
            }

            var restart = ResumeGuard.Decide(journal, probe, _settings().IgnoreModificationTimeOnResume)
                == ResumeDecision.Restart
                || !PartialCoversJournal(row, journal);
            row.LastResumeDecision = restart ? ResumeDecision.Restart : ResumeDecision.Continue;
            if (restart)
            {
                if (!TryDiscardResumeState(row)) return;
                // Reuse the probe as the fresh plan so the restart does not
                // issue a second server probe.
                await StartRunAsync(row, probe);
                return;
            }
            // Continue with the saved journal; passing the probe would replace
            // its segment offsets and discard the partial progress.
            if (!TryMigrateLegacyPartialToStaging(row)) return;
            await StartRunAsync(row, null);
        }
        catch (Exception ex)
        {
            row.SetTerminated(DownloadState.Error, ex.Message);
            _persist();
        }
        finally
        {
            OnSlotFreed(row);
        }
    }

    // A journal may claim completed ranges that are no longer present in the
    // partial file (manual deletion, truncated temp, restored row). Continuing
    // would leave zero-filled holes, so require the file to cover every range
    // the journal marks as written.
    private static string StagingPath(DownloadRow row) => row.TargetPath + ".rdmpart";

    private bool TryMigrateLegacyPartialToStaging(DownloadRow row)
    {
        var staged = StagingPath(row);
        if (File.Exists(staged) || !File.Exists(row.TargetPath)) return true;
        try
        {
            File.Move(row.TargetPath, staged, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.SetTerminated(DownloadState.Error, "Could not stage the legacy partial file: " + ex.Message);
            _persist();
            return false;
        }
    }

    private static bool PartialCoversJournal(DownloadRow row, DownloadJournalData journal)
    {
        long required = 0;
        foreach (var segment in journal.Segments)
        {
            if (segment.Status != SegmentStatus.Completed && !segment.IsComplete) continue;
            var length = Math.Max(segment.End - segment.Start + 1, 0);
            var written = Math.Clamp(segment.Downloaded, 0, length);
            required = Math.Max(required, segment.Start + written);
        }
        try
        {
            var staged = StagingPath(row);
            var file = new FileInfo(File.Exists(staged) ? staged : row.TargetPath);
            return file.Exists && file.Length >= required;
        }
        catch
        {
            return false;
        }
    }

    // Restart is destructive by design, but only after the probe proved the
    // server object changed. A failed delete is reported instead of writing
    // the new object over the old bytes.
    private bool TryDiscardResumeState(DownloadRow row)
    {
        try
        {
            var staged = StagingPath(row);
            if (File.Exists(staged)) File.Delete(staged);
            else if (File.Exists(row.TargetPath)) File.Delete(row.TargetPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.SetTerminated(DownloadState.Error, "Could not discard the changed partial file: " + ex.Message);
            _persist();
            return false;
        }
        try { if (File.Exists(row.JournalPath)) File.Delete(row.JournalPath); } catch { }
        try { if (File.Exists(row.JournalPath + ".tmp")) File.Delete(row.JournalPath + ".tmp"); } catch { }
        return true;
    }

    private void OnSlotFreed(DownloadRow row)
    {
        lock (_gate)
        {
            if (ActiveRuns > 0) ActiveRuns--;
        }
        _persist();
        try { RowFinished?.Invoke(row); } catch { }
        Pump();
    }

    // Probe-time collision hardening: the add-time check only sees paths
    // already claimed by other rows; a fresh run can still hit a conflicting
    // file (junk in the save dir, a re-added URL, rows restored from the store).
    // Before any write, a fresh row's target is resolved to a free name like
    // "f (1).ext". Resumable rows keep their journal-recorded path untouched.
    private void UniquifyTargetForFreshRun(DownloadRow row)
    {
        lock (_gate)
        {
            if (row.ForceOverwrite)
            {
                // Explicit redownload writes INTO this exact path on purpose
                // (the operator already knows the old content is the junk).
                row.OverwriteOnPublish = true;
                row.ForceOverwrite = false;
                return;
            }
            if (row.AllowOverwrite)
            {
                // A Grabber project with overwrite enabled keeps its planned
                // path across fresh runs; the old file is meant to be replaced.
                return;
            }
            var dir = Path.GetDirectoryName(row.TargetPath);
            if (string.IsNullOrEmpty(dir)) return;
            // A torrent row whose payload is a multi-file folder is owned by
            // aria2; keeping the exact folder is what lets aria2 resume the
            // pieces inside it. Do not rename it to "folder (1)" on retries.
            if (row.StreamType == "torrent" && row.TorrentSelectedFiles is { Count: > 1 }
                && Directory.Exists(row.TargetPath))
            {
                return;
            }
            // A torrent row whose payload has a .aria2 control file next to it
            // is a resume of an existing partial, not a fresh duplicate. Keep
            // the exact target path so aria2 reuses its piece bitmap instead
            // of probing a fresh (1)/(2) name and erroring with exit 13.
            if (row.StreamType == "torrent" && File.Exists(row.TargetPath + ".aria2"))
            {
                return;
            }
            var takenPaths = Rows.Where(r => r != row).Select(r => r.TargetPath);
            var resolved = MakeTargetPathNamed(Path.GetFileName(row.TargetPath), dir, takenPaths);
            if (string.Equals(resolved, row.TargetPath, StringComparison.OrdinalIgnoreCase)) return;
            row.TargetPath = resolved;
        }
    }

    // Next free "name (N).ext" inside the same folder. Used when an existing
    // target turns out to be foreign data the download must not touch. The
    // result avoids every path already claimed by a live row.
    private string NextFreeSibling(string targetPath)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(dir)) return targetPath;
        var name = Path.GetFileNameWithoutExtension(targetPath);
        var ext = Path.GetExtension(targetPath);
        var taken = new HashSet<string>(Rows.Select(r => Path.GetFileName(r.TargetPath)),
            StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
        {
            var candidateName = $"{name} ({n}){ext}";
            var candidate = Path.Combine(dir, candidateName);
            if (!File.Exists(candidate) && !taken.Contains(candidateName))
                return candidate;
        }
    }

    public async Task RunRowAsync(DownloadRow row)
    {
        if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(row.TargetPath, out var destError))
        {
            row.SetTerminated(DownloadState.Error, destError ?? "Refusing download: destination is outside the authorized downloads folder.");
            _persist();
            return;
        }
        if (row.StreamType is "mega" or "mega-zip" || MegaClient.IsMegaFileUrl(row.Url))
        {
            UniquifyTargetForFreshRun(row);
            await RunMegaDownloadAsync(row);
            return;
        }
        if (row.StreamType is "hls" or "dash" or "torrent")
        {
            await RunStreamRowAsync(row);
            return;
        }
        var isYouTube = row.StreamType is "youtube" or "ytdl" || IsYouTubeWatchUrl(row.Url) || IsYouTubeWatchUrl(row.Referrer) || IsStreamingPlatformUrl(row.Url) || IsStreamingPlatformUrl(row.Referrer);
        if (isYouTube)
        {
            if (IsTextTrackRow(row) && IsYouTubeCaptionUrl(row.Url))
            {
                await RunYouTubeSubtitleRowAsync(row);
                return;
            }
            if (!IsTextTrackRow(row))
            {
                await RunYouTubeRowAsync(row);
                return;
            }
            // A <track> row points at a direct VTT/SRT URL; let the ordinary
            // file path fetch it instead of asking yt-dlp for the page track.
        }
        UniquifyTargetForFreshRun(row);
        var rowUri = new Uri(row.Url);
        var isFtp = FtpProtocol.IsFtp(rowUri);
        FtpProxySettings? ftpProxy = null;
        if (isFtp)
        {
            try
            {
                ftpProxy = ResolveFtpProxy(_settings(), row.Url, row.ProxyProfileName);
            }
            catch (InvalidOperationException ex)
            {
                row.SetTerminated(DownloadState.Error, ex.Message);
                _persist();
                return;
            }
        }
        DownloadJournalData probe;
        try
        {
            probe = await SegmentedDownloader.ProbeAsync(ClientFor(row), rowUri,
                isFtp ? FtpProtocol.CredentialsFor(rowUri, row.AuthUser, row.AuthPass) : null,
                ftpProxy: ftpProxy);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (row.MetalinkMirrors is { Count: > 1 } mirrors)
            {
                probe = null!;
                foreach (var mirror in mirrors)
                {
                    if (Uri.TryCreate(mirror, UriKind.Absolute, out var mirrorUri))
                    {
                        try
                        {
                            probe = await SegmentedDownloader.ProbeAsync(ClientFor(row), mirrorUri);
                            if (probe.TotalSize > 0) break;
                        }
                        catch { }
                    }
                }
                if (probe is null || probe.TotalSize <= 0)
                {
                    row.SetTerminated(DownloadState.Error, "All mirrors failed to probe: " + ex.Message);
                    _persist();
                    return;
                }
            }
            else
            {
                // FTP has no streaming fallback: report the protocol error instead
                // of retrying the same URL through the HTTP path.
                if (isFtp)
                {
                    row.SetTerminated(DownloadState.Error, ex.Message);
                    _persist();
                    return;
                }
                await RunStreamingDownloadAsync(row);
                return;
            }
        }

        ApplyProbeFileName(row, probe.FileName);
        if (probe.TotalSize <= 0)
        {
            if (isFtp)
            {
                row.SetTerminated(DownloadState.Error, "FTP server did not report the file size.");
                _persist();
                return;
            }
            await RunStreamingDownloadAsync(row);
            return;
        }
        row.NoteProgress(0, probe.TotalSize);
        await StartRunAsync(row, probe);
    }

    private static bool IsTextTrackRow(DownloadRow row)
    {
        var extension = Path.GetExtension(row.FileNameText).ToLowerInvariant();
        if (extension is ".vtt" or ".srt" or ".ttml" or ".dfxp" or ".sub" or ".ass") return true;
        var description = row.Description ?? "";
        return description.Contains("[Subtitle", StringComparison.OrdinalIgnoreCase)
            || description.Contains("[SRT", StringComparison.OrdinalIgnoreCase)
            || description.Contains("[VTT", StringComparison.OrdinalIgnoreCase);
    }

    private async Task RunStreamRowAsync(DownloadRow row)
    {
        if (row.StreamType == "torrent")
        {
            await RunTorrentRowAsync(row);
            return;
        }
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Probing);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        var work = StreamWorkDirectoryFor(row);
        _persist();
        try
        {
            if (row.StreamType == "dash" && !string.IsNullOrWhiteSpace(row.DashTextId))
            {
                var textPlan = await TextTrackDownloader.PrepareDashAsync(ClientFor(row), new Uri(row.Url),
                    row.DashTextId, token);
                if (row.RunGeneration != generation) return;
                EnsureTargetExtension(row, textPlan.Extension);
                row.NoteProgress(0, 0);
                row.SetTerminated(DownloadState.Running);
                _persist();

                var textDownloader = new TextTrackDownloader(ClientFor(row), ResolveLimiter(_settings()), CompletedFileFinalizer);
                var textWritten = await textDownloader.RunAsync(textPlan, row.TargetPath,
                    (done, total) => row.NoteProgress(done, total), token);
                if (row.RunGeneration != generation) return;
                row.NoteProgress(textWritten, textWritten);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                return;
            }

            if (row.StreamType == "hls" && IsTextTrackRow(row))
            {
                var textPlan = await TextTrackDownloader.PrepareHlsAsync(ClientFor(row), new Uri(row.Url), token);
                if (row.RunGeneration != generation) return;
                EnsureTargetExtension(row, textPlan.Extension);
                row.NoteProgress(0, 0);
                row.SetTerminated(DownloadState.Running);
                _persist();

                var textDownloader = new TextTrackDownloader(ClientFor(row), ResolveLimiter(_settings()), CompletedFileFinalizer);
                var textWritten = await textDownloader.RunAsync(textPlan, row.TargetPath,
                    (done, total) => row.NoteProgress(done, total), token);
                if (row.RunGeneration != generation) return;
                row.NoteProgress(textWritten, textWritten);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                return;
            }

            if (row.StreamType == "dash")
            {
                string? cachedText = null;
                var manifestFile = Path.Combine(work, "manifest.mpd");
                if (File.Exists(manifestFile))
                {
                    try { cachedText = await File.ReadAllTextAsync(manifestFile, token); } catch { }
                }

                var isDashAudio = string.Equals(row.DashVideoId, "audio", StringComparison.OrdinalIgnoreCase)
                    || row.StreamType == "music"
                    || row.TargetPath.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase)
                    || row.TargetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);

                var dashPlan = await DashDownloader.PrepareAsync(ClientFor(row), new Uri(row.Url),
                    isDashAudio ? "audio" : (string.IsNullOrWhiteSpace(row.DashVideoId) ? null : row.DashVideoId),
                    string.IsNullOrWhiteSpace(row.DashAudioId) ? null : row.DashAudioId, token,
                    cachedManifestText: cachedText, audioOnly: isDashAudio);
                if (row.RunGeneration != generation) return;
                EnsureTargetExtension(row, isDashAudio
                    ? (row.TargetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? ".mp3" : DashDownloader.AudioExtension)
                    : DashDownloader.ContainerExtension);
                row.NoteProgress(0, dashPlan.TotalBytes);
                row.SetTerminated(DownloadState.Running);
                _persist();

                var dashDownloader = new DashDownloader(ClientFor(row), row.Connections, ResolveLimiter(_settings()), CompletedFileFinalizer,
                    reconnectAttempt: (n, max, delay) => NoteReconnectAttempt(row, n, max, delay));
                var draft = await dashDownloader.RunAsync(dashPlan, row.TargetPath,
                    (done, total) => row.NoteProgress(done, total), work, token);
                if (row.RunGeneration != generation) return;
                row.NoteProgress(draft, draft);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                return;
            }

            var isHlsAudio = string.Equals(row.DashVideoId, "audio", StringComparison.OrdinalIgnoreCase)
                || row.StreamType == "music"
                || row.TargetPath.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase)
                || row.TargetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);

            var plan = await HlsDownloader.PrepareAsync(ClientFor(row), new Uri(row.Url),
                string.IsNullOrWhiteSpace(row.DashAudioId) ? null : row.DashAudioId, token,
                audioOnly: isHlsAudio,
                preferredVariantUri: !isHlsAudio && Uri.TryCreate(row.DashVideoId, UriKind.Absolute, out var preferredVariant)
                    ? preferredVariant.ToString() : null);
            if (row.RunGeneration != generation) return;
            EnsureTargetExtension(row, isHlsAudio
                ? (row.TargetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? ".mp3" : HlsDownloader.ContainerExtension(plan.Media, isAudioOnly: true))
                : HlsDownloader.ContainerExtension(plan.Media, plan.Audio is not null,
                    preferMp4: !_settings().MediaPanelAllowTs || DashMuxer.CanRemuxToMp4()));
            row.NoteProgress(0, plan.TotalBytes);
            row.SetTerminated(DownloadState.Running);
            _persist();

            var downloader = new HlsDownloader(ClientFor(row), row.Connections, ResolveLimiter(_settings()), CompletedFileFinalizer,
                reconnectAttempt: (n, max, delay) => NoteReconnectAttempt(row, n, max, delay));
            var written = await downloader.RunAsync(plan, row.TargetPath,
                (done, total) => row.NoteProgress(done, total), work, token);
            if (row.RunGeneration != generation) return;
            row.NoteProgress(written, written);
            row.SetTerminated(DownloadState.Completed);
            RegisterQuotaBytes(row);
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
            // Pause keeps the completed parts for Resume; Cancel abandons them.
            if (!row.IsPauseRequested) DiscardStreamWork(row);
        }
        catch (Exception ex) when (ex is HlsDrmException or DashDrmException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, "DRM-protected stream (not supported)");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            if (row.DiscardStreamWorkOnFinish)
            {
                row.DiscardStreamWorkOnFinish = false;
                DiscardStreamWork(row);
            }
            _persist();
        }
    }

    // Torrent rows defer to aria2c (bundled next to the executable). The row
    // URL is the .torrent descriptor; row.FileNameText is the payload's name
    // parsed from the descriptor preview, row.TargetPath is the uniquified save
    // target in the chosen folder. aria2 resumes through its own .aria2 control
    // file in that folder; Cancel cleans both payload and bitmap.
    // Magnet rows: the magnet URI is never submitted as the payload job itself.
    // aria2 1.37 handles a bare magnet addUri by completing a metadata-only job
    // first and spawning the payload as a separate gid (followedBy); the row
    // would be permanently bound to the metadata job while the real payload ran
    // untracked. Instead the row submits the cached .torrent bytes of the
    // metadata probe (authoritative spec: Start adds a new job from the cached
    // bytes; nothing from the probe is reused but the bytes), with --select-file=N,...;
    // one picked file also gets --index-out (so it is saved under the File
    // name in the dialog). several picked files keep aria2's default layout
    // (<save dir>/<torrent root folder>/...), verified file-by-file.
    // Shared entry point for both magnet and .torrent payload jobs. Reuses
    // the same delivery helpers as before (selected files, preflight, etc.).
    // A fresh torrent download cycle re-arms the payload-completion edge.
    // Never called on restore/resume paths; restored rows keep their
    // historical payload-completion facts by design.
    private static void ResetTorrentLifecycleFacts(DownloadRow row)
    {
        row.PayloadCompleteAtUtc = null;
        row.SeedingActive = false;
        row.SeedingStopped = false;
        row.ResetTorrentSwarmTelemetry();
    }

    // TASK 0.45 (Feature F4 / A4): a pure v2 .torrent descriptor reaching the
    // job-creation seam (e.g. a stale cache entry from before the refusal
    // shipped) is refused with the exact spec message and never reaches
    // aria2.addTorrent. Returns true when the row was refused.
    private bool RefuseIfV2Only(byte[] descriptorBytes, DownloadRow row)
    {
        try
        {
            var preview = Gannet.Core.Engine.TorrentPreview.Parse(descriptorBytes);
            if (!preview.Available && Gannet.Core.Engine.BitTorrentV2Detector.IsNotSupportedMessage(preview.Error))
            {
                row.SetTerminated(DownloadState.Error, Gannet.Core.Engine.BitTorrentV2Detector.NotSupportedMessage);
                try { DownloadStore.Audit($"bit-v2-refused: {row.Url} (v2-only .torrent descriptor)"); } catch { }
                _persist();
                return true;
            }
        }
        catch { /* normal path shows the real parse/engine diagnostics elsewhere */ }
        return false;
    }

    // TASK 0.44 (Feature F3 / A3): KeepFetchedMetadata=false -> the magnet
    // probe's cached <infohash>.torrent (and any .aria2 sidecar) is not
    // retained once the payload job is created. Best-effort; failures are
    // swallowed (this is retention policy, not correctness). The durable
    // sibling descriptor next to the journal (D-007) is unaffected.
    private static void TryDeleteCachedMetadata(Gannet.Core.Engine.TorrentSettings jobTorrents, string infohash)
    {
        if (jobTorrents.KeepFetchedMetadata) return;
        if (string.IsNullOrWhiteSpace(infohash)) return;
        try
        {
            var cacheDir = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(
                jobTorrents, Gannet.Core.Engine.ProfileRoot.Root);
            foreach (var suffix in new[] { ".torrent", ".torrent.aria2" })
            {
                try { File.Delete(Path.Combine(cacheDir, infohash + suffix)); } catch { }
            }
        }
        catch { }
    }

    // Reads the durable sibling descriptor first (verified against the row's
    // infohash), then the metadata cache written by the magnet probe.
    // TASK 0.44 (Feature F3 / A3): the cache directory is the resolved
    // MetadataCacheFolder (default <profileRoot>\metadata-cache), the same
    // location the probe writes and the cleanup prunes. Returns null when
    // neither yields a valid descriptor for this torrent.
    private static byte[]? TryReadMagnetMetadata(string infohash, string? journalPath, Gannet.Core.Engine.TorrentSettings? torrents)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(journalPath))
            {
                var sibling = Gannet.Core.Engine.TorrentDescriptorStore.TryRead(journalPath, infohash);
                if (sibling is not null) return sibling;
            }
            if (string.IsNullOrWhiteSpace(infohash)) return null;
            var cache = Gannet.Core.Engine.TorrentStoragePathResolver.ResolveMetadataCacheDirectory(
                torrents, Gannet.Core.Engine.ProfileRoot.Root);
            var file = Path.Combine(cache, infohash + ".torrent");
            var fi = new FileInfo(file);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > TorrentPreview.MaxTorrentBytes) return null;
            var raw = File.ReadAllBytes(file);
            // TASK 0.70: a cache hit refreshes last-write so actively reused
            // metadata is never aged out by the 90-day eviction pass.
            Gannet.Core.Engine.MetadataCacheCleaner.TouchCacheEntry(file, DateTime.UtcNow);
            // D-029: the cache artifact may be stored protected; ReadBytes
            // handles both formats transparently.
            return Gannet.Core.Engine.TorrentDescriptorStore.TryReadBytes(raw, infohash);
        }
        catch { return null; }
    }

    private async Task RunMagnetRowAsync(DownloadRow row)
    {
        if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(row.TargetPath, out var destErrorMagnet))
        {
            row.SetTerminated(DownloadState.Error, destErrorMagnet ?? "Refusing magnet job: destination is outside the authorized downloads folder.");
            _persist();
            return;
        }
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        // A restored row whose payload is already complete AND whose seeding
        // facts are live must re-attach as a seed-add with those facts
        // preserved; only a genuinely fresh torrent job starts clear.
        var reattach = row.PayloadCompleteAtUtc is not null && row.SeedingActive;
        if (!reattach) ResetTorrentLifecycleFacts(row);
        row.SetTerminated(DownloadState.Running);
        if (reattach) row.SetTorrentSeeding(); // keep honest Seeding display; facts preserved
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        var expectedPayloadSize = row.TotalSize > 0 ? row.TotalSize : -1;
        List<TorrentFileInfo>? selectedFiles = row.TorrentSelectedFiles is { Count: > 0 } persistedSelection
            ? persistedSelection
                .GroupBy(f => f.Index)
                .Select(g => g.First())
                .OrderBy(f => f.Index)
                .Select(f => new TorrentFileInfo { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
                .ToList()
            : null;
        IEnumerable<int>? selected = (row.TorrentFileSelection?.Length ?? 0) > 0
            ? row.TorrentFileSelection!
            : null;
        // A deliberate re-download (RowMenu "Redownload") force-overwrites the
        // existing payload: thread it into the engine job so aria2 replaces the
        // file instead of refusing it (magnet payload jobs otherwise submit
        // allow-overwrite=false and errorCode 13 / 'error' when the payload
        // already exists). Consumed once, mirroring the .torrent path.
        var allowOverwrite = row.ForceOverwrite;
        if (allowOverwrite) row.ForceOverwrite = false;
        await RunSharedTorrentJobAsync(row, selectedFiles, selected, expectedPayloadSize, generation, token, allowOverwrite);
    }

    private async Task<byte[]?> ReadTorrentBytesAsync(DownloadRow row, CancellationToken ct)
    {
        using var response = await ClientFor(row)
            .GetAsync(row.Url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        var advertised = response.Content.Headers.ContentLength ?? -1;
        if (advertised > TorrentPreview.MaxTorrentBytes) return null;
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > TorrentPreview.MaxTorrentBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    // Reuse a restored job rather than Submit a duplicate. Returns false if the
    // restored GID is missing/unusable, so the caller falls back to a new job.
    // Never reuses when the row was explicitly re-enqueued as fresh
    // (RowMenu "Redownload", fresh probe, ForceOverwrite): a deliberate
    // re-download must re-fetch, never adopt the stale completed job.
    private async Task<bool> TryReuseRestoredJobAsync(
        DownloadRow row,
        IReadOnlyList<TorrentFileInfo>? selectedFiles,
        long expectedPayloadSize,
        int generation,
        CancellationToken token)
    {
        var gid = row.Aria2Gid;
        if (string.IsNullOrWhiteSpace(gid)) return false;
        if (row.NeedsFreshProbe) return false;
        Aria2Engine engine;
        try { engine = await SharedAria2Engine.GetAsync(Gannet.Core.Engine.Aria2EngineRole.Torrent, token).ConfigureAwait(false); }
        catch { return false; }

        JsonNode? statusNode;
        try { statusNode = await engine.TellStatusAsync(gid).ConfigureAwait(false); }
        catch { return false; }

        var status = statusNode?["status"]?.ToString();
        if (string.IsNullOrWhiteSpace(status)) return false;

        if (string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase))
        {
            var verify = BitTorrentDownloader.VerifyPayloadSelection(row.TargetPath, expectedPayloadSize, selectedFiles);
            ApplyTorrentPayloadFinal(row, verify, countQuota: false);
            return true;
        }

        if (!string.Equals(status, "paused", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(status, "active", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(status, "waiting", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (row.RecoveryIntent == TorrentRecoveryIntent.UserPaused)
        {
            if (row.RunGeneration != generation) return true;
            row.SetTerminated(DownloadState.Paused);
            _persist();
            return true;
        }

        if (string.Equals(status, "paused", StringComparison.OrdinalIgnoreCase))
        {
            if (row.RecoveryIntent == TorrentRecoveryIntent.Waiting)
            {
                row.SetTerminated(DownloadState.Queued);
                _persist();
                return true;
            }
            await engine.UnpauseAsync(gid).ConfigureAwait(false);
        }

        row.SetTerminated(row.RecoveryIntent == TorrentRecoveryIntent.Waiting ? DownloadState.Queued : DownloadState.Running);
        _persist();
        long lastDownloaded = 0, lastTotal = 0;
        while (true)
        {
            if (row.RunGeneration != generation) return true;
            var probe = await engine.TellStatusAsync(gid).ConfigureAwait(false);
            var current = probe?["status"]?.ToString();
            var d = long.TryParse(probe?["completedLength"]?.ToString(), out var downloaded) ? downloaded : lastDownloaded;
            var t = long.TryParse(probe?["totalLength"]?.ToString(), out var total) ? total : lastTotal;
            if (t > 0) row.NoteProgress(d, t);
            TryApplyTorrentSeedingFromPoll(row, probe, expectedPayloadSize, selectedFiles);

            if (string.Equals(current, "complete", StringComparison.OrdinalIgnoreCase))
            {
                var verify = BitTorrentDownloader.VerifyPayloadSelection(row.TargetPath, expectedPayloadSize, selectedFiles);
                ApplyTorrentPayloadFinal(row, verify, countQuota: false);
                return true;
            }
            if (string.Equals(current, "error", StringComparison.OrdinalIgnoreCase)
                || string.Equals(current, "removed", StringComparison.OrdinalIgnoreCase))
            {
                // TASK 0.53 (Feature F12 / B6): a bt-stop-timeout stop marks
                // the row Stalled, not Error.
                if (TryMarkStalled(row, current, probe)) return true;
                var detail = DescribeAria2JobError(probe);
                row.SetTerminated(DownloadState.Error,
                    $"Torrent job ended with status '{current}' (GID {gid}){detail}.");
                _persist();
                return true;
            }
            if (token.IsCancellationRequested)
            {
                await engine.PauseAsync(gid).ConfigureAwait(false);
                if (row.RunGeneration != generation) return true;
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                _persist();
                return true;
            }
            lastDownloaded = d;
            lastTotal = t > 0 ? t : lastTotal;
            await Task.Delay(700).ConfigureAwait(false);
        }
    }

    private async Task RunSharedTorrentJobAsync(
        DownloadRow row,
        IReadOnlyList<TorrentFileInfo>? selectedFiles,
        IEnumerable<int>? selectedIndices,
        long expectedPayloadSize,
        int generation,
        CancellationToken token,
        bool allowOverwrite = false)
    {
        // TASK 0.45 (Feature F4 / A4): defense in depth. A v2-only (btmh-only)
        // magnet reaching the engine submission seam is refused BEFORE any
        // engine interaction - exact spec message; audit line for forensics.
        // Magnet-less .torrent rows are guarded below against pure v2 cached
        // descriptors the resolver may have missed.
        if (Gannet.Core.Engine.BitTorrentV2Detector.IsV2OnlyMagnet(row.Url))
        {
            row.SetTerminated(DownloadState.Error, Gannet.Core.Engine.BitTorrentV2Detector.NotSupportedMessage);
            try { DownloadStore.Audit($"bit-v2-refused: {row.Url} (v2-only magnet)"); } catch { }
            _persist();
            return;
        }
        if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(row.TargetPath, out var destErrorEngine))
        {
            row.SetTerminated(DownloadState.Error, destErrorEngine ?? "Refusing torrent engine job: destination is outside the authorized downloads folder.");
            _persist();
            return;
        }
        var directory = Path.GetDirectoryName(row.TargetPath);
        var fileName = Path.GetFileName(row.TargetPath);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            row.SetTerminated(DownloadState.Error, "Invalid target path for torrent job.");
            _persist();
            return;
        }

        var removeUnselected = row.TorrentRemoveUnselectedFiles;
        if (removeUnselected)
        {
            // Revalidate the destructive option at the LAST safe moment
            // before any aria2 job is reused or created. Fail-closed: any
            // doubt, or any pre-existing unselected target, refuses the
            // destructive job outright.
            var all = row.TorrentAllFiles
                ?.Select(f => new Gannet.Core.Engine.TorrentFileInfo { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
                .ToList()
                ?? Array.Empty<Gannet.Core.Engine.TorrentFileInfo>().ToList();
            var jobDir = Path.GetDirectoryName(row.TargetPath) ?? row.TargetPath;
            // Multi-file torrents always land under the (sanitized) info-dict
            // name. If the root folder was never persisted (legacy rows), fail
            // closed: the destructive option is refused outright.
            if (all.Count > 1 && string.IsNullOrWhiteSpace(row.TorrentRootFolder))
            {
                row.SetTerminated(DownloadState.Error,
                    "Refusing the destructive option: this torrent's root folder was not persisted; cannot safely verify target paths.");
                _persist();
                return;
            }
            var effectiveRoot = all.Count > 1
                ? Path.Combine(jobDir, row.TorrentRootFolder)
                : jobDir;
            var selectedIndicesForGuard = row.TorrentFileSelection ?? selectedIndices ?? Array.Empty<int>().ToArray();
            var guard = Gannet.Core.Engine.TorrentUnselectedFileGuard.Evaluate(
                effectiveRoot, all, selectedIndicesForGuard);
            if (!guard.Ok)
            {
                row.SetTerminated(DownloadState.Error,
                    guard.Diagnostic ?? "Refusing the destructive unselected-file option for this torrent.");
                _persist();
                return;
            }
        }

        // Reuse a restored engine job instead of submitting a duplicate.
        if (!row.EngineRestartReattach &&
            await TryReuseRestoredJobAsync(row, selectedFiles, expectedPayloadSize, generation, token))
        {
            return;
        }

        // TASK 0.42 (Feature F1 / A1): the engine-restart orchestrator re-creates
        // jobs itself; the startup-recovery gate must not block it when stale
        // sibling rows (gid cleared pre-swap) are absent from the new engine.
        if (!row.EngineRestartReattach)
        {
            var recovery = await TorrentRecoveryService.ReconcileAsync(Rows.ToList(), token, excludeRow: row, torrents: _settings().Torrents);
            // TASK 0.65 (v2.0.2): same scoped gate as the UI add seam. A false
            // Completed caused by per-row quarantine of legacy/unverifiable
            // rows is NOT an engine failure and must never block a NEW job.
            if (!recovery.Completed && !recovery.EngineAvailable)
            {
                row.SetTerminated(DownloadState.Error, "Startup recovery is incomplete: " + recovery.Summary);
                _persist();
                return;
            }
        }
        row.EngineRestartReattach = false;

        // D-034: the duplicate guard is evaluated BEFORE the filesystem preflight —
        // the deep member-name/file-system check must not mask an identical
        // infohash already in the store; the diagnostic names the twin row and
        // its status, per the AT-06 bar.
        var duplicate = PreflightTorrentDuplicate(row);
        if (duplicate is not null)
        {
            row.SetTerminated(DownloadState.Error, duplicate);
            _persist();
            return;
        }
        var preflight = TorrentPreflight.CheckFileSystem(row.TargetPath, selectedFiles, expectedPayloadSize,
            _settings().Torrents.FreeSpaceReserveBytes);
        if (preflight is not null)
        {
            row.SetTerminated(DownloadState.Error, preflight);
            _persist();
            return;
        }

        // TASK 0.43 (Feature F2 / A2): the option map is built from the row's
        // captured New-torrents snapshot (merged over the current settings for
        // Live and Engine-restart scopes), never from the raw globals alone,
        // so previously-added jobs keep the values they started with.
        var jobTorrents = BuildJobTorrentSettings(row, _settings().Torrents);
        var isMagnet = row.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);
        // TASK 0.48 (Feature F7 / B5): the file-allocation resolution is
        // target-path aware (volume format of the row's directory) and gated
        // by the one-time capability probe (falloc only when probed/confirmed).
        var targetDir = Path.GetDirectoryName(row.TargetPath);
        var built = TorrentOptionBuilder.Build(
            jobTorrents,
            row.TorrentIsPrivate,
            inspector: null,
            targetDirectory: string.IsNullOrWhiteSpace(targetDir) ? null : targetDir,
            capabilities: Aria2EngineCapabilityCache.Current,
            // TASK 0.51 (Feature F10 / B2): per-torrent overrides for this row.
            overrides: row.TorrentOverrides);
        if (built.ValidationErrors.Count > 0)
        {
            row.SetTerminated(DownloadState.Error, string.Join("; ", built.ValidationErrors));
            _persist();
            return;
        }
        var map = new Dictionary<string, string>(built.Options, StringComparer.Ordinal);
        if (isMagnet) map.Remove("follow-torrent");

        // Per-torrent operator-added trackers (row menu "Add trackers…").
        // Merged into bt-tracker so aria2 announces to magnet/URL trackers +
        // the global fallback list (if any) + what the operator asked for,
        // deduplicated case-insensitively. Private rows never get this merge.
        if (row.TorrentTrackers is { Count: > 0 } operatorTrackers && !row.TorrentIsPrivate)
        {
            var merged = Gannet.Core.Engine.TorrentTrackers.Merge(
                map.TryGetValue("bt-tracker", out var bt) ? TorrentOptionBuilder.ParseTrackers(bt) : null,
                operatorTrackers);
            if (merged.Count > 0) map["bt-tracker"] = string.Join(",", merged);
        }
        map["dir"] = directory;
        map["summary-interval"] = "1";
        map["console-log-level"] = "warn";
        map["auto-file-renaming"] = "false";
        map["allow-overwrite"] = allowOverwrite ? "true" : "false";
        map["max-tries"] = "5";
        // D-001: do NOT leave an uploaded-metadata sidecar next to the
        // payload. aria2 normally saves the uploaded torrent to
        // "<upload-sha1>.torrent" in the payload destination on every
        // addTorrent call (rpc-save-upload-metadata default true). The
        // durable sibling descriptor written by TorrentDescriptorStore and
        // the profile metadata cache are the restore source; the sidecar is
        // not needed and bypasses the destination-containment story.
        map["rpc-save-upload-metadata"] = "false";
        if (removeUnselected)
        {
            // Per-torrent opt-in ONLY on this payload job. Never in global
            // defaults, never in presets, never on metadata probe jobs.
            map["bt-remove-unselected-file"] = "true";
        }

        if (selectedIndices is not null)
        {
            var list = selectedIndices.Where(i => i > 0).Distinct().OrderBy(i => i).ToList();
            if (list.Count > 0)
            {
                map["select-file"] = string.Join(",", list);
                if (list.Count == 1) map["index-out"] = $"{list[0]}={fileName}";
            }
        }
        else if (row.TorrentPayloadIndex is > 0)
        {
            map["select-file"] = row.TorrentPayloadIndex.Value.ToString();
            map["index-out"] = $"{row.TorrentPayloadIndex.Value}={fileName}";
        }

        // TASK 0.60 (Feature F19 / C4): Seed-Existing-Files adoption.
        // Enforced after every merge: check-integrity=true ALWAYS (even
        // with ReverifyExistingData=Off or SeedGoal=NoSeed globally),
        // bt-seed-unverified can never reach the engine, and a job whose
        // effective goal is NoSeed (and the row carries no explicit
        // override) promotes to seed-ratio=0.0 / UntilStopped so the
        // verified payload actively seeds.
        if (row.SeedExistingFiles)
        {
            Gannet.Core.Engine.TorrentSeedExistingService.BuildSeedExistingOptions(
                map, jobTorrents.SeedGoal, row.TorrentOverrides);
        }

        try
        {
            Aria2Engine engine;
            try
            {
                engine = await SharedAria2Engine.GetAsync(Gannet.Core.Engine.Aria2EngineRole.Torrent, token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                row.SetTerminated(DownloadState.Error, "Could not start the shared torrent engine: " + ex.Message);
                _persist();
                return;
            }

            try { await TorrentEngineCoordinator.EnsureListenerAsync(token).ConfigureAwait(false); }
            catch (Exception ex)
            {
                row.SetTerminated(DownloadState.Error, "Could not establish torrent lifecycle notifications: " + ex.Message);
                _persist();
                return;
            }

            string gid;
            byte[]? descriptorBytes = null;
            try
            {
                // A payload that is already fully on disk (e.g. a restored
                // seeding row) re-attaches as a seed-add. aria2 cannot resume
                // without its control file, and an unguided re-add is refused
                // (errorCode 13). check-integrity re-verifies the pieces so
                // seeding continues without re-downloading a single byte.
                var payloadComplete = row.PayloadCompleteAtUtc is not null
                    && BitTorrentDownloader.VerifyPayloadSelection(
                        row.TargetPath, expectedPayloadSize, selectedFiles).Completed;
                // TASK 0.42 (Feature F1 / A1): verification on resume. aria2 does
                // not re-hash pieces after a restore, so Gannet decides: complete
                // payloads (seed re-attach) always verify; partial data verifies
                // per the CAPTURED ReverifyExistingData mode (the row's option
                // snapshot, not the live global) and is FORCED after an unclean
                // exit even when the captured mode is Off.
                var reverifyMode = jobTorrents.ReverifyExistingData;
                var reverifyLatch = ForceVerifyOnNextResume;
                if (payloadComplete
                    || Gannet.Core.Engine.ReverifyDecision.ShouldVerify(reverifyMode, File.Exists(row.TargetPath), reverifyLatch))
                {
                    map["check-integrity"] = "true";
                }
                if (isMagnet)
                {
                    // A bare magnet addUri splits into a metadata-only job that
                    // completes with only the metadata, then aria2 spawns the
                    // payload as a SEPARATE gid (followedBy). Submitting the
                    // magnet directly would bind the row to the metadata job
                    // while the real payload ran untracked. Instead the row
                    // submits the cached probe bytes (spec: Start adds a new
                    // job from the cached .torrent bytes); nothing from the
                    // probe is reused but those bytes.
                    var cached = TryReadMagnetMetadata(row.TorrentInfoHash, row.JournalPath, _settings().Torrents);
                    if (cached is null)
                    {
                        var probe = await MagnetMetadataProbe.ScanWithEngineAsync(engine, row.Url, token, settings: _settings().Torrents).ConfigureAwait(false);
                        if (!probe.Available || probe.Preview is null)
                        {
                            row.SetTerminated(DownloadState.Error, probe.Error ?? "Magnet metadata unavailable.");
                            _persist();
                            return;
                        }
                        cached = TryReadMagnetMetadata(row.TorrentInfoHash, row.JournalPath, _settings().Torrents);
                        if (cached is null)
                        {
                            row.SetTerminated(DownloadState.Error, "Magnet metadata cache unavailable after probe.");
                            _persist();
                            return;
                        }
                    }
                    if (RefuseIfV2Only(cached, row)) return;
                    descriptorBytes = cached;
                    gid = await engine.AddTorrentAsync(cached, row.Url, map).ConfigureAwait(false);
                    TryDeleteCachedMetadata(jobTorrents, row.TorrentInfoHash);
                }
                else
                {
                    // D-001: the durable sibling descriptor (verified against
                    // the row's infohash) is preferred over the network source.
                    // If the user still has the .torrent handy the sibling is
                    // byte-identical anyway; fallback is the URL.
                    var bytes = TryReadMagnetMetadata(row.TorrentInfoHash, row.JournalPath, _settings().Torrents)
                                ?? await ReadTorrentBytesAsync(row, token).ConfigureAwait(false);
                    if (bytes is null || bytes.Length == 0)
                    {
                        row.SetTerminated(DownloadState.Error, "Torrent descriptor was empty.");
                        _persist();
                        return;
                    }
                    if (bytes.Length > TorrentPreview.MaxTorrentBytes)
                    {
                        row.SetTerminated(DownloadState.Error, $"Torrent descriptor is too large ({bytes.Length:N0} bytes).");
                        _persist();
                        return;
                    }
                    if (RefuseIfV2Only(bytes, row)) return;
                    descriptorBytes = bytes;
                    gid = await engine.AddTorrentAsync(bytes, row.Url, map).ConfigureAwait(false);
                    TryDeleteCachedMetadata(jobTorrents, row.TorrentInfoHash);
                }
            }
            catch (Exception ex)
            {
                row.SetTerminated(DownloadState.Error, "aria2 rejected torrent job: " + ex.Message);
                _persist();
                return;
            }

            // TASK 0.76 / R-76-02: a row must never show Running without a
            // real engine GID. If add returned no GID, fail closed instead of
            // advancing optimistically (0.72 Observer contract: no running
            // state without tellStatus confirmation).
            if (string.IsNullOrWhiteSpace(gid))
            {
                row.SetTerminated(DownloadState.Error, "engine did not return a GID (no confirmed active download)");
                _persist();
                return;
            }
            row.Aria2Gid = gid;
            // TASK 0.43 (Feature F2 / A2): stamp the job's New-torrents option
            // snapshot. Because the map was built from jobTorrents (merged),
            // re-stamping it now records exactly what THIS job got. Legacy rows
            // without a snapshot keep "no capture" until their next submission.
            try
            {
                var jobSnapshot = Gannet.Core.Engine.TorrentJobOptionsSnapshot.From(jobTorrents);
                // TASK 0.60 (Feature F19 / C4): seed-existing-files adoption rows
                // carry the flag in the per-job snapshot too.
                jobSnapshot.SeedExistingFiles = row.SeedExistingFiles;
                row.TorrentJobOptionsSnapshotJson = System.Text.Json.JsonSerializer.Serialize(jobSnapshot);
            }
            catch { }
            // TASK 0.42 (Feature F1 / A1): the unclean-exit latch stays set for
            // the rest of this session - every torrent submission re-created
            // after an unclean exit verifies its payload, per the spec's
            // "whatever the setting says". It is process-local and cleared by a
            // clean shutdown.
            // TASK 0.60 (Feature F19 / C4): deterministic audit line at
            // submission for seed-existing-files adoption jobs.
            if (row.SeedExistingFiles)
            {
                try { DownloadStore.Audit($"seed-existing-start: id={row.CycleId} infohash={row.TorrentInfoHash} dir={Path.GetDirectoryName(row.TargetPath) ?? row.TargetPath} checkIntegrity=true btSeedUnverified=never"); } catch { /* best effort */ }
            }

            // D-007: persist the descriptor next to the journal so a restart can
            // re-attach a seed job without the (volatile) temp metadata cache.
            try { TorrentDescriptorStore.Write(row.JournalPath, descriptorBytes); } catch { }
            TorrentEngineCoordinator.Register(row, selectedFiles, expectedPayloadSize);
            _persist();

            // TASK 0.42 (Feature F1 / A1): a previously-paused row gets a fresh
            // job that must NOT run. Pause the job explicitly and settle the row
            // back to Paused; the poll loop is never entered.
            if (row.EngineRestartReattachPaused)
            {
                row.EngineRestartReattachPaused = false;
                row.RecoveryIntent = TorrentRecoveryIntent.UserPaused;
                try { await engine.PauseAsync(gid).ConfigureAwait(false); } catch { }
                if (row.RunGeneration != generation) return;
                row.SetTerminated(DownloadState.Paused);
                _persist();
                return;
            }

            long lastDownloaded = 0, lastTotal = 0;
            while (true)
            {
                if (row.RunGeneration != generation) return;
                var statusNode = await engine.TellStatusAsync(gid).ConfigureAwait(false);
                var status = statusNode?["status"]?.ToString();
                var downloaded = long.TryParse(statusNode?["completedLength"]?.ToString(), out var d) ? d : lastDownloaded;
                var total = long.TryParse(statusNode?["totalLength"]?.ToString(), out var t) ? t : lastTotal;
                // TASK 0.84 (F25): capture the REAL observed connection count from the
                // existing TellStatus poll (no new RPC) for the watchdog's pressure signal.
                row.NoteObservedConnections(
                    long.TryParse(statusNode?["connections"]?.ToString(), out var obsConns) ? obsConns : null);
                // Live swarm/seeding readouts from this same poll. Unknown keys
                // stay at their previous value, never invented as zero.
                if (row.IsTorrentRow)
                {
                    row.NoteTorrentSwarm(
                        long.TryParse(statusNode?["uploadSpeed"]?.ToString(), out var ulSpeed) ? ulSpeed : row.TorrentUploadSpeedBytes,
                        long.TryParse(statusNode?["downloadSpeed"]?.ToString(), out var dlSpeed) ? dlSpeed : row.TorrentDownloadSpeedBytes,
                        long.TryParse(statusNode?["uploadLength"]?.ToString(), out var uploaded) ? uploaded : row.TorrentUploadedBytes,
                        int.TryParse(statusNode?["numSeeders"]?.ToString(), out var seeders) ? seeders : row.TorrentSeeders,
                        int.TryParse(statusNode?["connections"]?.ToString(), out var conns) ? conns : row.TorrentConnections);
                    TorrentSwarmTelemetryChanged?.Invoke(row);
                }
                // TASK 0.84 (E-84-07): publish the observed aggregate to the watchdog
                // from this REAL engine poll completion (background thread), never
                // from a UI timer. No new timer/RPC; idempotent hook failures ignored.
                try
                {
                    EnginePollHook?.Invoke(Rows
                        .Where(r => r.State == DownloadState.Running && r.Aria2Gid is not null
                                    && r.ObservedConnections is not null)
                        .Select(r => r.ObservedConnections!.Value).ToList());
                }
                catch { /* a watchdog hook must never fault the download poll loop */ }
                // TASK 0.85 (E-84-07 pattern): publish Observer NARROW keys only.
                // numSeeders / connections / uploadSpeed / downloadSpeed are all in
                // ObserverPollScheduler.NarrowKeys — no getPeers, no bitfield, no new RPC.
                try
                {
                    if (BalancePollHook is not null)
                    {
                        var narrow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var key in new[] { "numSeeders", "connections", "uploadSpeed", "downloadSpeed", "status" })
                            if (statusNode?[key] is { } node) narrow[key] = node.ToString();
                        BalancePollHook(new BalancePollObservation(narrow, ActiveRuns,
                            SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null));
                    }
                }
                catch { /* a balance hook must never fault the download poll loop */ }
                // TASK 0.86 (F12): publish this torrent's Observer narrow keys for the
                // read-only health scorer. No bitfield/getPeers, no new RPC.
                try
                {
                    if (HealthPollHook is not null && !string.IsNullOrEmpty(gid))
                    {
                        var narrow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var key in new[] { "numSeeders", "connections", "seeder", "status",
                                                    "downloadSpeed", "uploadSpeed", "completedLength", "totalLength" })
                            if (statusNode?[key] is { } node) narrow[key] = node.ToString();
                        var obs = new HealthPollObservation(gid, narrow,
                            SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null);
                        HealthPollHook(new[] { obs });
                    }
                }
                catch { /* a health hook must never fault the download poll loop */ }
                // TASK 0.88 (F2): forward the SAME narrow-key observation to the
                // swarm-recovery host. No new RPC, no bitfield/getPeers, no loop.
                try
                {
                    if (SwarmPollHook is not null && !string.IsNullOrEmpty(gid))
                    {
                        var narrow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var key in new[] { "numSeeders", "connections", "seeder", "status",
                                                    "downloadSpeed", "uploadSpeed", "completedLength", "totalLength" })
                            if (statusNode?[key] is { } node) narrow[key] = node.ToString();
                        SwarmPollHook(new[] { new HealthPollObservation(gid, narrow,
                            SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null) });
                    }
                }
                catch { /* a swarm hook must never fault the download poll loop */ }
                // TASK 0.83 (F18): publish narrow-key + metadata observation for the
                // rules driver from this same TellStatusAsync poll. No new RPC.
                try
                {
                    if (RulesPollHook is not null && !string.IsNullOrEmpty(gid))
                    {
                        var narrow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var key in new[]
                        {
                            "status", "downloadSpeed", "uploadSpeed", "completedLength",
                            "totalLength", "uploadLength", "numSeeders", "connections", "seeder", "errorCode"
                        })
                            if (statusNode?[key] is { } node) narrow[key] = node.ToString();
                        var (isPrivate, hasMetadata) = SwarmPrivacyHook?.Invoke(gid) ?? (false, false);
                        RulesPollHook(new[]
                        {
                            new RulesPollObservation(
                                gid,
                                narrow,
                                isPrivate,
                                hasMetadata,
                                // F18: use the row's real queue lane and only claim a hold
                                // reason when the engine reports an actively running job.
                                LaneId: row.Queue,
                                ActiveCount: ActiveRuns,
                                EngineRunning: SharedAria2Engine.TryGet(Aria2EngineRole.Torrent) is not null,
                                HoldReason: string.Equals(status, "active", StringComparison.OrdinalIgnoreCase)
                                    ? TorrentHoldReason.None
                                    : null)
                        });
                    }
                }
                catch { /* a rules hook must never fault the download poll loop */ }
                if (total > 0) row.NoteProgress(downloaded, total);
                TryApplyTorrentSeedingFromPoll(row, statusNode, expectedPayloadSize, selectedFiles);

                if (string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase))
                {
                    var verify = BitTorrentDownloader.VerifyPayloadSelection(row.TargetPath, expectedPayloadSize, selectedFiles);
                    // Quota for torrents is credited exactly once by the outbox
                    // QuotaRegister action (ApplyTorrentPayloadFinal enqueues the
                    // intent); a direct credit here would double-count every
                    // poll-finalized torrent.
                    ApplyTorrentPayloadFinal(row, verify, countQuota: false);
                    return;
                }

                if (string.Equals(status, "error", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "removed", StringComparison.OrdinalIgnoreCase))
                {
                    // TASK 0.53 (Feature F12 / B6): bt-stop-timeout stop = Stalled.
                    if (TryMarkStalled(row, status, statusNode)) return;
                    var detail = DescribeAria2JobError(statusNode);
                    row.SetTerminated(DownloadState.Error,
                        $"Torrent job ended with status '{status}' (GID {gid}){detail}.");
                    _persist();
                    return;
                }

                if (token.IsCancellationRequested)
                {
                    await engine.PauseAsync(gid).ConfigureAwait(false);
                    if (row.RunGeneration != generation) return;
                    row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                    _persist();
                    return;
                }

                lastDownloaded = downloaded;
                lastTotal = total > 0 ? total : lastTotal;
                await Task.Delay(700).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Paused);
            _persist();
        }
        catch (Exception ex)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
            _persist();
        }
    }

    private async Task RunTorrentRowAsync(DownloadRow row)
    {
        if (!Gannet.Core.Engine.DestinationGuard.ValidateDestination(row.TargetPath, out var destErrorTorrent))
        {
            row.SetTerminated(DownloadState.Error, destErrorTorrent ?? "Refusing torrent job: destination is outside the authorized downloads folder.");
            _persist();
            return;
        }
        if (row.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            await RunMagnetRowAsync(row);
            return;
        }

        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        // A restored row whose payload is already complete AND whose seeding
        // facts are live must re-attach as a seed-add with those facts
        // preserved; only a genuinely fresh torrent job starts clear.
        var reattach = row.PayloadCompleteAtUtc is not null && row.SeedingActive;
        if (!reattach) ResetTorrentLifecycleFacts(row);
        row.SetTerminated(DownloadState.Running);
        if (reattach) row.SetTorrentSeeding(); // keep honest Seeding display; facts preserved
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        _persist();

        try
        {
            // Learn the selected payload's declared length up front. The row
            // does not carry it, so this re-fetches the 56 KB descriptor and
            // parses the info dictionary. Failing closed here is deliberate:
            // without the declared length there is nothing trustworthy to
            // verify the finished file against.
            var index = row.TorrentPayloadIndex is > 0 ? row.TorrentPayloadIndex.Value : 1;
            var preview = await TorrentPreview.FetchAsync(ClientFor(row), row.Url,
                TorrentPreview.MaxTorrentBytes, token);
            if (row.RunGeneration != generation) return;
            if (!preview.Available)
            {
                row.SetTerminated(DownloadState.Error,
                    $"Could not read the torrent descriptor to verify the payload: {preview.Error}");
                _persist();
                return;
            }
            row.TorrentInfoHash = preview.InfoHashHex;
            TryRestoreOverridesFromInfoHash(row);
            var selected = preview.Files.FirstOrDefault(f => f.Index == index)
                ?? (preview.Files.Count > 0 ? preview.Files[0] : null);
            if (selected is null)
            {
                row.SetTerminated(DownloadState.Error, "The torrent descriptor lists no files to download.");
                _persist();
                return;
            }
            var expectedPayloadSize = selected.Length;

            // Preflight on an occupied target. A foreign file sitting at the
            // payload path is NEVER truncated or overwritten: only .aria2
            // resume state or a hash-verified complete payload may keep the
            // path; everything else steps aside to the next free sibling.
            //
            // TASK 0.60 (Feature F19 / C4): Seed-Existing-Files adoption rows
            // never short-circuit to Completed and never step the payload
            // aside: aria2 must hash-verify the in-place file in place and
            // (re)seed it. The .aria2 control-file rule is unchanged;
            // anything else on disk is the user's payload to adopt.
            var forceOverwrite = false;
            var forceSeedExisting = row.SeedExistingFiles;
            if (File.Exists(row.TargetPath) && !File.Exists(row.TargetPath + ".aria2") && !forceSeedExisting)
            {
                if (row.ForceOverwrite)
                {
                    // The operator explicitly chose to replace this file; let
                    // aria2 overwrite it (not a silent action).
                    forceOverwrite = true;
                    row.ForceOverwrite = false;
                }
                else
                {
                    long? actualSize = null;
                    try { actualSize = new FileInfo(row.TargetPath).Length; } catch { }
                    var verifiable = preview.Files.Count == 1 && preview.PieceLength > 0
                        && preview.Pieces is { Length: > 0 };
                    var decision = TorrentPayloadGuard.DecideTarget(
                        targetExists: true, controlExists: false,
                        actualSize, expectedPayloadSize, verifiable);
                    if (decision == TorrentTargetDecision.VerifyCompleteCandidate)
                    {
                        if (TorrentPayloadGuard.VerifySingleFile(row.TargetPath, preview.Pieces!,
                                preview.PieceLength, expectedPayloadSize))
                        {
                            // Already downloaded and complete: adopt it as-is.
                            row.NoteProgress(expectedPayloadSize, expectedPayloadSize);
                            row.SetTerminated(DownloadState.Completed);
                            RegisterQuotaBytes(row);
                            _persist();
                            return;
                        }
                        decision = TorrentTargetDecision.StepAside;
                    }
                    if (decision == TorrentTargetDecision.StepAside)
                    {
                        // Foreign bytes (or verifiably not the payload):
                        // keep them, move our artefact to a fresh free name.
                        row.TargetPath = NextFreeSibling(row.TargetPath);
                        _persist();
                    }
                }
            }

            row.NoteProgress(0, expectedPayloadSize);
            _persist();

            var dir = Path.GetDirectoryName(row.TargetPath);
            var fileName = Path.GetFileName(row.TargetPath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName))
            {
                row.SetTerminated(DownloadState.Error, "Invalid target path for torrent row.");
                _persist();
                return;
            }
            var duplicate = PreflightTorrentDuplicate(row);
            if (duplicate is not null)
            {
                row.SetTerminated(DownloadState.Error, duplicate);
                _persist();
                return;
            }
            var preflight = TorrentPreflight.CheckFileSystem(row.TargetPath, new[] { selected! }, expectedPayloadSize, _settings().Torrents.FreeSpaceReserveBytes);
            if (preflight is not null)
            {
                row.SetTerminated(DownloadState.Error, preflight);
                _persist();
                return;
            }

            // Hand the selected payload to the shared application-owned
            // engine. It downloads through the same aria2 process as magnets.
            await RunSharedTorrentJobAsync(row, new[] { selected! }, new[] { index }, expectedPayloadSize, generation, token, forceOverwrite);
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Paused);
        }
        catch (Exception ex)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            _persist();
        }
    }

    internal string StreamWorkDirectoryFor(DownloadRow row)
    {
        // The per-row journal name is the stable identity across restarts.
        var stamp = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(row.JournalPath));
        if (string.IsNullOrWhiteSpace(stamp))
        {
            stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Url + "|" + row.TargetPath)))
                .ToLowerInvariant();
        }
        return Path.Combine(StreamWorkRoot, "stream-" + stamp);
    }

    // A stream work directory belongs to one row and is never shared. Callers
    // remove it when the row is removed or explicitly cancelled; a pause keeps
    // it so the next Resume can skip completed segments.
    internal void DiscardStreamWork(DownloadRow row)
    {
        if (row.StreamType is not ("hls" or "dash")) return;
        StreamWorkStore.DeleteDirectory(StreamWorkDirectoryFor(row));
    }

    private static bool IsYouTubeWatchUrl(string url) => Gannet.Core.Engine.StreamingUrlHelper.IsYouTubeWatchUrl(url);

    private static bool IsStreamingPlatformUrl(string url) => Gannet.Core.Engine.StreamingUrlHelper.IsStreamingPlatformUrl(url);

    private static string NormalizeStreamingUrl(string url, out bool isNetflix) => Gannet.Core.Engine.StreamingUrlHelper.NormalizeStreamingUrl(url, out isNetflix);


    // TASK 0.53 (Feature F12 / B6): the stall timeout the row's job was
    // actually submitted with (TorrentJobOptionsSnapshot) wins over the
    // current global setting - the job can never be judged against a
    // different contract than the one aria2 received.
    private int StallTimeoutFor(DownloadRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.TorrentJobOptionsSnapshotJson))
        {
            try
            {
                var snapshot = System.Text.Json.JsonSerializer
                    .Deserialize<Gannet.Core.Engine.TorrentJobOptionsSnapshot>(row.TorrentJobOptionsSnapshotJson);
                if (snapshot is not null) return Math.Max(0, snapshot.StallTimeoutSeconds);
            }
            catch { /* fall through to globals */ }
        }
        return Math.Max(0, _settings()?.Torrents?.StallTimeoutSeconds ?? 0);
    }

    // The single place where an aria2 error/removed stop of a torrent row
    // decides between Stalled and Error. Every stop is classified through
    // the pure Core classifier; a Stalled transition writes the
    // deterministic audit line and the row carries a user-facing diagnostic.
    private bool TryMarkStalled(DownloadRow row, string? status, JsonNode? statusNode)
    {
        var isTorrent = string.Equals(row.StreamType, "torrent", StringComparison.OrdinalIgnoreCase);
        var timeoutSec = StallTimeoutFor(row);
        var isPayloadComplete = row.PayloadCompleteAtUtc.HasValue;
        var errorCode = statusNode?["errorCode"]?.ToString();
        var errorMessage = statusNode?["errorMessage"]?.ToString();
        if (!Gannet.Core.Engine.TorrentStallClassifier.IsStallTimeoutStop(
                isTorrent, timeoutSec, isPayloadComplete, status, errorCode, errorMessage))
        {
            return false;
        }
        var diagnostic = Gannet.Core.Engine.TorrentStallClassifier.FormatStalledDiagnostic(timeoutSec);
        row.SetTerminated(DownloadState.Stalled, diagnostic);
        try { DownloadStore.Audit($"torrent-stalled: id={row.CycleId} infohash={row.TorrentInfoHash} timeoutSec={timeoutSec}"); }
        catch { /* best-effort */ }
        _persist();
        return true;
    }

    // D-033: the engine job's own error detail (errorCode/errorMessage from
    // aria2) is the only trustworthy reason a job ended in 'error' - status
    // alone is a shrug. Persist it verbatim (with the GID) into the row's
    // error so the failure is actionable, not just observable.
    private static string DescribeAria2JobError(JsonNode? statusNode)
    {
        try
        {
            var code = statusNode?["errorCode"]?.ToString();
            var message = statusNode?["errorMessage"]?.ToString();
            if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(message)) return "";
            var codePart = string.IsNullOrWhiteSpace(code) ? "errorCode ?" : $"errorCode {code}";
            var msgPart = string.IsNullOrWhiteSpace(message) ? "" : $": {message.Trim()}";
            return $" ({codePart}{msgPart})";
        }
        catch
        {
            return "";
        }
    }

    private string? PreflightTorrentDuplicate(DownloadRow row)
    {
        var key = row.TorrentInfoHash;
        if (string.IsNullOrEmpty(key)) return null;
        var duplicate = Rows.FirstOrDefault(r => !ReferenceEquals(r, row)
                                               && string.Equals(r.TorrentInfoHash, key, StringComparison.OrdinalIgnoreCase)
                                               // D-034: an identical infohash in ANY terminal state — including Error —
                                               // is still the same torrent; the diagnostic names the existing row and
                                               // its status instead of re-submitting a job over it. Only Cancelled rows
                                               // are treated as re-addable.
                                               && r.State is not (DownloadState.Cancelled));
        return duplicate is null ? null
            : $"Duplicate torrent: the same infohash is already in the list as '{duplicate.FileNameText}' ({duplicate.State}).";
    }

    private static bool IsYouTubeUrl(string url) => IsYouTubeWatchUrl(url);

    // Caption rows carry the player's timedtext URL (or a googlevideo timedtext
    // manifest) instead of a media file. That URL returns an empty body when
    // fetched directly, so these rows are fetched through yt-dlp. A plain
    // <track> URL on a YouTube page is an ordinary file and is left alone.
    internal static string ResolveAria2cPath()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var path = Path.Combine(appDir, "aria2c.exe");
        if (File.Exists(path)) return path;
        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Gannet", "app", "aria2c.exe");
        if (File.Exists(localApp)) return localApp;
        var repo = FindRepoPublishTool("aria2c.exe");
        if (repo is not null) return repo;
        return path;
    }

    private static bool IsYouTubeCaptionUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (host.EndsWith("youtube.com") || host == "youtu.be" || host == "video.google.com")
            return path.Contains("timedtext");
        if (host.EndsWith("googlevideo.com"))
            return path.Contains("timedtext");
        return false;
    }

    private static string ResolveYtDlpPath()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var path = Path.Combine(appDir, "yt-dlp.exe");
        if (File.Exists(path)) return path;
        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Gannet", "app", "yt-dlp.exe");
        if (File.Exists(localApp)) return localApp;
        var repo = FindRepoPublishTool("yt-dlp.exe");
        if (repo is not null) return repo;
        return path;
    }

    private static string ResolveFfmpegDir()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        if (File.Exists(Path.Combine(appDir, "ffmpeg.exe"))) return appDir;
        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Gannet", "app");
        if (File.Exists(Path.Combine(localApp, "ffmpeg.exe"))) return localApp;
        var repo = FindRepoPublishTool("ffmpeg.exe");
        if (repo is not null) return Path.GetDirectoryName(repo)!;
        return appDir;
    }

    private static string? FindRepoPublishTool(string fileName)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "publish_out", fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    // yt-dlp 2026.10+ deprecates YouTube extraction without a JavaScript
    // runtime, which can leave a video with zero downloadable formats ("Error:
    // Requested format is not available"). deno is its default runtime; when
    // only Node.js is installed, opt it in explicitly.
    private static string? ResolveJsRuntimeArg()
    {
        if (FindOnPath("deno.exe") is not null) return null;
        return FindOnPath("node.exe") is null ? null : "node";
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return null;
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Skip malformed PATH entries.
            }
        }
        return null;
    }

    // The connector's caption row carries the timedtext URL, which is only
    // usable through yt-dlp's signed/HLS path; the bare URL returns an empty
    // body. The language is in the URL query, and the watch page is the referrer.
    private static string CaptionLanguage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "";
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var key = pair[..eq];
            if (key is not ("lang" or "tlang")) continue;
            var value = Uri.UnescapeDataString(pair[(eq + 1)..]);
            if (value.Length is > 0 and <= 32
                && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')) return value;
        }
        return "";
    }

    // yt-dlp cannot read the HttpClient's CookieContainer, so hand it the
    // browser cookies in Netscape format for this run only, then delete them.
    internal static string? WriteNetscapeCookieFile(IReadOnlyList<BrowserCookie> cookies)
    {
        if (cookies.Count == 0) return null;
        string? path = null;
        try
        {
            var dir = ProfileRoot.UnderRoot("tmp");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"gannet-cookies-{Guid.NewGuid():N}.txt");
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            writer.WriteLine("# Netscape HTTP Cookie File");
            foreach (var cookie in cookies)
            {
                if (string.IsNullOrWhiteSpace(cookie.Name) || string.IsNullOrWhiteSpace(cookie.Domain)) continue;
                var domain = Clean(cookie.Domain);
                var includeSubdomains = domain.StartsWith('.') ? "TRUE" : "FALSE";
                var secure = cookie.Secure ? "TRUE" : "FALSE";
                var expiry = cookie.ExpirationDate is > 0 and < 4102444800
                    ? ((long)cookie.ExpirationDate.Value).ToString()
                    : "0";
                var prefix = cookie.HttpOnly ? "#HttpOnly_" : "";
                var cookiePath = string.IsNullOrEmpty(cookie.Path) ? "/" : Clean(cookie.Path);
                writer.WriteLine($"{prefix}{domain}\t{includeSubdomains}\t{cookiePath}\t{secure}\t{expiry}\t{Clean(cookie.Name)}\t{Clean(cookie.Value)}");
            }
            return path;
        }
        catch
        {
            if (path is not null)
            {
                try { File.Delete(path); } catch { }
            }
            return null;
        }

        static string Clean(string value) =>
            value.Replace("\t", " ").Replace("\r", "").Replace("\n", "");
    }

    internal static void SweepStaleCookieTempFiles()
    {
        foreach (var dir in new[] { ProfileRoot.UnderRoot("tmp"), Path.GetTempPath() })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "gannet-cookies-*.txt"))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }
    }

    private async Task RunYouTubeRowAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        _persist();

        string? cookieFile = null;
        try
        {
            var ytDlpPath = ResolveYtDlpPath();

            if (!File.Exists(ytDlpPath))
            {
                throw new FileNotFoundException("yt-dlp.exe is required for YouTube streaming downloads.");
            }

            var ffmpegDir = ResolveFfmpegDir();

            var targetQual = row.DashVideoId?.ToLowerInvariant();
            var isAudioOnly = row.Category == "Music" || targetQual == "audio"
                || row.FileNameText.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
                || row.FileNameText.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase);

            var targetFile = row.TargetPath;
            var targetDir = Path.GetDirectoryName(targetFile) ?? "";
            if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

            var baseName = Path.GetFileNameWithoutExtension(targetFile);
            foreach (var ch in Path.GetInvalidFileNameChars())
            {
                baseName = baseName.Replace(ch, '_');
            }
            var ext = isAudioOnly ? ".m4a" : ".mp4";
            var tempTarget = Path.Combine(targetDir, baseName + ext);

            var effectiveUrl = NormalizeStreamingUrl(row.Url, out var isNetflix);
            if (!isNetflix && !string.IsNullOrWhiteSpace(row.Referrer))
            {
                effectiveUrl = NormalizeStreamingUrl(row.Referrer, out isNetflix);
            }

            if (isNetflix || (!string.IsNullOrEmpty(row.Url) && row.Url.Contains("netflix.com", StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(row.Referrer) && row.Referrer.Contains("netflix.com", StringComparison.OrdinalIgnoreCase)))
            {
                row.SetTerminated(DownloadState.Error, "Netflix content is protected by Widevine DRM and cannot be downloaded.");
                return;
            }

            var downloadUrl = IsYouTubeUrl(row.Url) ? row.Url : (IsYouTubeUrl(row.Referrer) ? row.Referrer : effectiveUrl);
            cookieFile = isNetflix ? null : WriteNetscapeCookieFile(row.BrowserCookies);

            var jsRuntimeArg = ResolveJsRuntimeArg();

            async Task<(int ExitCode, string Error)> RunAttemptAsync(bool useCookies, string? urlOverride = null, string? formatOverride = null)
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ytDlpPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8
                };

                psi.ArgumentList.Add("--no-playlist");
                if (isNetflix)
                {
                    psi.ArgumentList.Add("--playlist-items");
                    psi.ArgumentList.Add("1");
                }
                psi.ArgumentList.Add("--newline");
                psi.ArgumentList.Add("--ffmpeg-location");
                psi.ArgumentList.Add(ffmpegDir);
                if (jsRuntimeArg is not null)
                {
                    psi.ArgumentList.Add("--js-runtimes");
                    psi.ArgumentList.Add(jsRuntimeArg);
                }

                if (isAudioOnly)
                {
                    psi.ArgumentList.Add("-f");
                    psi.ArgumentList.Add("ba/b");
                    psi.ArgumentList.Add("-x");
                    psi.ArgumentList.Add("--audio-format");
                    psi.ArgumentList.Add("m4a");
                }
                else
                {
                    var targetHeight = 1080;
                    if (int.TryParse(targetQual, out var h) && h > 0)
                    {
                        targetHeight = h;
                    }
                    psi.ArgumentList.Add("-S");
                    psi.ArgumentList.Add($"res:{targetHeight},ext:mp4:m4a");
                    psi.ArgumentList.Add("-f");
                    psi.ArgumentList.Add(formatOverride ?? "bv*+ba/b/best/0");
                    psi.ArgumentList.Add("--merge-output-format");
                    psi.ArgumentList.Add("mp4");
                }

                if (!string.IsNullOrWhiteSpace(row.Referrer))
                {
                    psi.ArgumentList.Add("--referer");
                    psi.ArgumentList.Add(row.Referrer);
                }
                if (!string.IsNullOrWhiteSpace(row.UserAgent))
                {
                    psi.ArgumentList.Add("--user-agent");
                    psi.ArgumentList.Add(row.UserAgent.Trim());
                }
                if (useCookies && cookieFile is not null)
                {
                    psi.ArgumentList.Add("--cookies");
                    psi.ArgumentList.Add(cookieFile);
                }
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add(tempTarget);
                psi.ArgumentList.Add(urlOverride ?? downloadUrl);

                using var process = new System.Diagnostics.Process { StartInfo = psi };
                var errorBuilder = new System.Text.StringBuilder();
                // yt-dlp streams one job's files sequentially (video, then
                // audio) and restarts its per-file counter each time, so raw
                // per-file reports would overwrite Size/Transferred and drag
                // the percentage backward right before completion. Finished
                // streams are folded into a carried accumulator instead, and
                // the active stream is labelled for the dialog.
                var carriedBytes = 0L;
                var streamBytes = 0L;
                var streamIndex = 0;
                var expectedStreams = isAudioOnly ? 1 : 2;
                row.NotePhase(null);
                process.OutputDataReceived += (_, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;
                    var data = e.Data;
                    if (data.Contains("Downloading 1 format(s):", StringComparison.OrdinalIgnoreCase))
                    {
                        var idx = data.IndexOf("Downloading 1 format(s):", StringComparison.OrdinalIgnoreCase);
                        var fmt = data.Substring(idx + "Downloading 1 format(s):".Length).Trim();
                        var count = fmt.Split('+').Length;
                        if (count > 0) expectedStreams = count;
                    }
                    if (data.Contains("[Merger]") || data.Contains("[ExtractAudio]"))
                    {
                        row.NotePhase("Merging streams...");
                    }
                    if (data.StartsWith("[download] Destination: ", StringComparison.Ordinal)
                        || data.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
                    {
                        carriedBytes += streamBytes;
                        streamBytes = 0;
                        streamIndex++;
                        row.NotePhase(isAudioOnly
                            ? "Downloading audio"
                            : streamIndex == 1 ? (expectedStreams > 1 ? "Downloading video (1/2)" : "Downloading video")
                            : streamIndex == 2 ? "Downloading audio (2/2)"
                            : $"Downloading stream {streamIndex}/{expectedStreams}");
                    }
                    var match = System.Text.RegularExpressions.Regex.Match(data, @"\[download\]\s+(\d+\.?\d*)%\s+of\s+~?\s*(\d+\.?\d*)\s*([KMG]iB)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        if (double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var pct) &&
                            double.TryParse(match.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var szVal))
                        {
                            var unit = match.Groups[3].Value.ToLowerInvariant();
                            long mult = unit.StartsWith("g") ? (1L << 30) : unit.StartsWith("m") ? (1L << 20) : (1L << 10);
                            var streamTotal = (long)(szVal * mult);
                            var done = Math.Min((long)(streamTotal * (pct / 100.0)), streamTotal);
                            if (done > streamBytes) streamBytes = done;

                            // When downloading video in a multi-stream job, stream 1 is only the video.
                            // Anticipate the subsequent audio stream (~7% of video, min 15 MB) so stream 1
                            // doesn't falsely report 100% total progress before audio has even begun.
                            var totalEstimate = carriedBytes + streamTotal;
                            if (streamIndex <= 1 && expectedStreams >= 2 && carriedBytes == 0)
                            {
                                var audioReserve = Math.Max((long)(streamTotal * 0.07), 15L * 1024 * 1024);
                                totalEstimate += audioReserve;
                            }

                            row.NoteProgress(carriedBytes + streamBytes, totalEstimate, estimate: true);
                        }
                    }
                };
                process.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                    {
                        lock (errorBuilder)
                        {
                            errorBuilder.AppendLine(e.Data);
                        }
                    }
                };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                using var reg = token.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(true); } catch { }
                });

                await process.WaitForExitAsync(token);
                string err;
                lock (errorBuilder)
                {
                    err = errorBuilder.ToString().Trim();
                }
                return (process.ExitCode, err);
            }

            var attempt = await RunAttemptAsync(cookieFile is not null);

            if (row.RunGeneration != generation) return;

            if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                return;
            }

            // YouTube rotates account cookies server-side; a stale captured set
            // can gate the format list ("Requested format is not available").
            // Streaming platforms (such as Netflix) also fail when player-session cookies
            // route requests into DRM-only player views instead of public media representation pages.
            // Retry once anonymously, with normalized title URL and fallback format if needed.
            if (attempt.ExitCode != 0
                && (attempt.Error.Contains("cookies are no longer valid", StringComparison.OrdinalIgnoreCase)
                    || attempt.Error.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase)
                    || attempt.Error.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase)
                    || isNetflix))
            {
                var fallbackUrl = isNetflix ? NormalizeStreamingUrl(downloadUrl, out _) : downloadUrl;
                attempt = await RunAttemptAsync(useCookies: false, urlOverride: fallbackUrl, formatOverride: "best/0/b");
                if (row.RunGeneration != generation) return;
                if (token.IsCancellationRequested)
                {
                    row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                    return;
                }
            }

            if (attempt.ExitCode != 0)
            {
                var errMsg = !string.IsNullOrWhiteSpace(attempt.Error)
                    ? attempt.Error.Split('\n').Where(s => !string.IsNullOrWhiteSpace(s)).LastOrDefault()?.Trim()
                    : $"Exit code {attempt.ExitCode}";
                var cleanErr = IsYouTubeUrl(downloadUrl)
                    ? YouTubeErrorTranslator.Translate(attempt.Error, errMsg ?? "Streaming download failed")
                    : (errMsg ?? "Streaming download failed");
                if (cleanErr.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase))
                {
                    if (isNetflix
                        || (!string.IsNullOrEmpty(row.Url) && row.Url.Contains("netflix.com", StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(row.Referrer) && row.Referrer.Contains("netflix.com", StringComparison.OrdinalIgnoreCase)))
                    {
                        cleanErr = "Netflix content is protected by Widevine DRM and cannot be downloaded.";
                    }
                }
                row.SetTerminated(DownloadState.Error, cleanErr);
                return;
            }

            if (File.Exists(tempTarget))
            {
                row.TargetPath = tempTarget;
                var len = new FileInfo(tempTarget).Length;
                row.NoteProgress(len, len);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            else
            {
                var found = Directory.GetFiles(targetDir, Path.GetFileNameWithoutExtension(targetFile) + ".*")
                    .FirstOrDefault(f => !f.EndsWith(".part") && !f.EndsWith(".ytdl"));
                if (found == null)
                {
                    var recent = Directory.GetFiles(targetDir, "*.mp4")
                        .Concat(Directory.GetFiles(targetDir, "*.mkv"))
                        .Where(f => !f.EndsWith(".part") && !f.EndsWith(".ytdl"))
                        .Select(f => new FileInfo(f))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (recent != null && (DateTime.UtcNow - recent.LastWriteTimeUtc).TotalMinutes < 2)
                    {
                        found = recent.FullName;
                    }
                }
                if (found != null && File.Exists(found))
                {
                    row.TargetPath = found;
                    var len = new FileInfo(found).Length;
                    row.NoteProgress(len, len);
                    row.SetTerminated(DownloadState.Completed);
                    RegisterQuotaBytes(row);
                }
                else
                {
                    row.SetTerminated(DownloadState.Error, "Output file not found");
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            if (cookieFile is not null)
            {
                try { File.Delete(cookieFile); } catch { }
            }
            _persist();
        }
    }

    // YouTube caption rows point at the player's timedtext URL. Fetching that
    // URL directly returns an empty body, so let yt-dlp resolve the track and
    // write the VTT, then move it into the row's planned target.
    private async Task RunYouTubeSubtitleRowAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        _persist();

        string? cookieFile = null;
        string? tempDir = null;
        try
        {
            var ytDlpPath = ResolveYtDlpPath();
            if (!File.Exists(ytDlpPath))
            {
                throw new FileNotFoundException("yt-dlp.exe is required for YouTube subtitle downloads.");
            }

            var videoUrl = IsYouTubeUrl(row.Url) ? row.Url
                : IsYouTubeUrl(row.Referrer) ? row.Referrer : "";
            if (string.IsNullOrWhiteSpace(videoUrl))
            {
                throw new InvalidOperationException("No YouTube page URL was captured for this subtitle row.");
            }
            var language = CaptionLanguage(row.Url);
            if (language.Length == 0) language = CaptionLanguage(row.Referrer);
            if (language.Length == 0) language = "en";

            EnsureTargetExtension(row, ".vtt");
            var targetDir = Path.GetDirectoryName(row.TargetPath) ?? "";
            if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
            tempDir = Path.Combine(Path.GetTempPath(), "gannet-yt-sub-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            cookieFile = WriteNetscapeCookieFile(row.BrowserCookies);

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ytDlpPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("--no-playlist");
            psi.ArgumentList.Add("--newline");
            psi.ArgumentList.Add("--skip-download");
            psi.ArgumentList.Add("--write-subs");
            psi.ArgumentList.Add("--write-auto-subs");
            psi.ArgumentList.Add("--sub-langs");
            psi.ArgumentList.Add(language);
            psi.ArgumentList.Add("--sub-format");
            psi.ArgumentList.Add("vtt");
            var jsRuntimeArg = ResolveJsRuntimeArg();
            if (jsRuntimeArg is not null)
            {
                psi.ArgumentList.Add("--js-runtimes");
                psi.ArgumentList.Add(jsRuntimeArg);
            }
            if (!string.IsNullOrWhiteSpace(row.Referrer))
            {
                psi.ArgumentList.Add("--referer");
                psi.ArgumentList.Add(row.Referrer);
            }
            if (!string.IsNullOrWhiteSpace(row.UserAgent))
            {
                psi.ArgumentList.Add("--user-agent");
                psi.ArgumentList.Add(row.UserAgent.Trim());
            }
            if (cookieFile is not null)
            {
                psi.ArgumentList.Add("--cookies");
                psi.ArgumentList.Add(cookieFile);
            }
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(Path.Combine(tempDir, "sub.%(ext)s"));
            psi.ArgumentList.Add(videoUrl);

            using var process = new System.Diagnostics.Process { StartInfo = psi };
            var errorBuilder = new StringBuilder();
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (errorBuilder) errorBuilder.AppendLine(e.Data);
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var reg = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            });

            await process.WaitForExitAsync(token);
            if (row.RunGeneration != generation) return;
            if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                return;
            }
            if (process.ExitCode != 0)
            {
                string err;
                lock (errorBuilder) err = errorBuilder.ToString().Trim();
                var errMsg = !string.IsNullOrWhiteSpace(err)
                    ? err.Split('\n').LastOrDefault()?.Trim()
                    : $"Exit code {process.ExitCode}";
                row.SetTerminated(DownloadState.Error, YouTubeErrorTranslator.Translate(err, errMsg ?? "YouTube subtitle download failed"));
                return;
            }

            var produced = Directory.GetFiles(tempDir, "*.vtt")
                .OrderByDescending(path => new FileInfo(path).Length)
                .FirstOrDefault();
            if (produced is null)
            {
                row.SetTerminated(DownloadState.Error, $"No {language} subtitle track was returned.");
                return;
            }

            var part = row.TargetPath + ".part";
            try
            {
                File.Copy(produced, part, true);
                var length = new FileInfo(part).Length;
                if (length == 0)
                {
                    try { File.Delete(part); } catch { }
                    row.SetTerminated(DownloadState.Error, "YouTube returned an empty subtitle file.");
                    return;
                }
                var finalization = await CompletedFileFinalizer.FinalizeCompletedFileAsync(
                    Path.GetDirectoryName(row.TargetPath)!, part, row.TargetPath, length,
                    sourceUrl: new Uri(videoUrl), collisionPolicy: DestinationCollisionPolicy.Overwrite,
                    ct: token);
                if (!finalization.Succeeded)
                {
                    row.SetTerminated(DownloadState.Error,
                        finalization.Reason ?? finalization.ErrorCode ?? "Subtitle finalization failed.");
                    return;
                }
                row.TargetPath = finalization.FinalFilePath!;
                row.NoteProgress(length, length);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            catch
            {
                try { File.Delete(part); } catch { }
                throw;
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            if (tempDir is not null)
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
            if (cookieFile is not null)
            {
                try { File.Delete(cookieFile); } catch { }
            }
            _persist();
        }
    }

    private static readonly HttpClient BrowserBridgeHttp = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        MaxConnectionsPerServer = int.MaxValue
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private async Task RunStreamingDownloadAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        var isBrowserStream = string.Equals(row.StreamType, "browser-stream", StringComparison.OrdinalIgnoreCase);
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        var stagedPath = StagingPath(row);
        var overwriteDestination = row.AllowOverwrite || row.OverwriteOnPublish;
        row.OverwriteOnPublish = false;
        _persist();

        try
        {
            var dir = Path.GetDirectoryName(row.TargetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var client = isBrowserStream ? BrowserBridgeHttp : ClientFor(row);
            using var request = new HttpRequestMessage(HttpMethod.Get, row.Url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? (row.TotalSize > 0 ? row.TotalSize : 0);
            row.NoteProgress(0, totalBytes);

            await using var contentStream = await response.Content.ReadAsStreamAsync(token);
            long totalRead = 0;
            await using (var fileStream = FileAccessRetry.Open(stagedPath, FileMode.Create,
                FileAccess.Write, FileShare.ReadWrite, 64 << 10, FileOptions.Asynchronous, token))
            {
                var buffer = new byte[64 << 10];
                int read;
                while ((read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                    contentStream, buffer.AsMemory(0, buffer.Length), token)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), token);
                    totalRead += read;
                    row.NoteProgress(totalRead, totalBytes > 0 ? totalBytes : totalRead);
                }
                await fileStream.FlushAsync(token);
            }

            if (row.RunGeneration != generation) return;

            if (totalRead > 0)
            {
                if (!DownloadResponseValidator.ValidateDownloadedFile(stagedPath, row.FileNameText, row.Category, out var validationError))
                {
                    try { File.Delete(stagedPath); } catch { }
                    row.SetTerminated(DownloadState.Error, validationError ?? "Downloaded file failed response validation.");
                    if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                    return;
                }

                IntegrityExpectation? expectation = string.IsNullOrWhiteSpace(row.ExpectedSha256)
                    ? null
                    : new IntegrityExpectation(HashAlgorithmKind.Sha256, row.ExpectedSha256.Trim());
                var sourceUrl = !string.IsNullOrWhiteSpace(row.SourceUrl) ? row.SourceUrl : row.Url;
                var finalization = await CompletedFileFinalizer.FinalizeCompletedFileAsync(
                    Path.GetDirectoryName(row.TargetPath)!, stagedPath, row.TargetPath, totalRead,
                    expectation, new Uri(sourceUrl),
                    overwriteDestination ? DestinationCollisionPolicy.Overwrite : DestinationCollisionPolicy.AutoRename,
                    token);
                if (row.RunGeneration != generation) return;
                if (!finalization.Succeeded)
                {
                    row.SetTerminated(DownloadState.Error,
                        finalization.Reason ?? finalization.ErrorCode ?? "Streaming download finalization failed.");
                    if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                    return;
                }

                row.TargetPath = finalization.FinalFilePath!;
                row.NoteProgress(totalRead, totalRead);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                if (isBrowserStream) BrowserStreamServer.Current?.CompleteAndCleanupByDownloadUrl(row.Url);
            }
            else
            {
                try { File.Delete(stagedPath); } catch { }
                row.SetTerminated(DownloadState.Error, "Empty response");
                if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
            if (isBrowserStream && !row.IsPauseRequested)
            {
                try { File.Delete(stagedPath); } catch { }
                BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                if (isBrowserStream && !row.IsPauseRequested)
                {
                    try { File.Delete(stagedPath); } catch { }
                    BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                }
                return;
            }
            row.SetTerminated(DownloadState.Error, ex.Message);
            if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
        }
        finally
        {
            _persist();
        }
    }

    private async Task RunMegaDownloadAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        var stagedPath = StagingPath(row);
        var overwriteDestination = row.AllowOverwrite || row.OverwriteOnPublish;
        row.OverwriteOnPublish = false;
        _persist();

        try
        {
            if (!Uri.TryCreate(row.Url, UriKind.Absolute, out var uri)
                || !MegaClient.TryParseMegaUrl(uri, out var link))
            {
                throw new InvalidOperationException("URL is not a valid MEGA file or folder link.");
            }

            var dir = Path.GetDirectoryName(row.TargetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var stagedDir = Path.GetDirectoryName(stagedPath);
            if (!string.IsNullOrEmpty(stagedDir)) Directory.CreateDirectory(stagedDir);

            var client = ClientFor(row);
            long totalRead = 0;

            if (row.StreamType == "mega-zip" || (link.IsFolder && !link.HasSingleNode))
            {
                var folder = await MegaClient.ResolveFolderAsync(client, link, token).ConfigureAwait(false);
                if (folder.Files.Count == 0)
                    throw new InvalidDataException("MEGA folder does not contain any downloadable files.");

                var expectedTotal = folder.Files.Sum(f => Math.Max(f.Size, 0L));
                row.NoteProgress(0, expectedTotal);

                long completedBytes = 0;
                await using (var fileStream = FileAccessRetry.Open(stagedPath, FileMode.Create,
                    FileAccess.Write, FileShare.ReadWrite, 64 << 10, FileOptions.Asynchronous, token))
                using (var zip = new ZipArchive(fileStream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var file in folder.Files)
                    {
                        token.ThrowIfCancellationRequested();
                        var entryName = string.Join('/', file.RelativePath
                            .Replace('\\', '/')
                            .Split('/', StringSplitOptions.RemoveEmptyEntries)
                            .Where(seg => seg is not ("." or "..")));
                        if (string.IsNullOrWhiteSpace(entryName)) entryName = file.FileName;

                        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
                        var gUrl = await MegaClient.GetFolderNodeDownloadUrlAsync(client, link.RootId, file.NodeId, token)
                            .ConfigureAwait(false);

                        await using var entryStream = entry.Open();
                        await MegaClient.DownloadAndDecryptStreamAsync(
                            client,
                            file with { DownloadUrl = gUrl },
                            entryStream,
                            0L,
                            (done, _) => row.NoteProgress(completedBytes + done, Math.Max(expectedTotal, completedBytes + done)),
                            token).ConfigureAwait(false);

                        completedBytes += Math.Max(file.Size, 0L);
                    }
                    await fileStream.FlushAsync(token).ConfigureAwait(false);
                }

                totalRead = new FileInfo(stagedPath).Length;
            }
            else
            {
                var resolved = await MegaClient.ResolveFileAsync(client, link, token).ConfigureAwait(false);
                long resumeOffset = 0;
                if (File.Exists(stagedPath))
                {
                    var len = new FileInfo(stagedPath).Length;
                    if (len > 0 && (resolved.Size <= 0 || len < resolved.Size))
                        resumeOffset = len;
                }

                row.NoteProgress(resumeOffset, resolved.Size > 0 ? resolved.Size : 0);

                var mode = resumeOffset > 0 ? FileMode.Open : FileMode.Create;
                await using (var fileStream = FileAccessRetry.Open(stagedPath, mode,
                    FileAccess.Write, FileShare.ReadWrite, 64 << 10, FileOptions.Asynchronous, token))
                {
                    if (resumeOffset > 0) fileStream.Seek(resumeOffset, SeekOrigin.Begin);
                    totalRead = await MegaClient.DownloadAndDecryptStreamAsync(
                        client,
                        resolved,
                        fileStream,
                        resumeOffset,
                        (done, total) => row.NoteProgress(done, total),
                        token).ConfigureAwait(false);
                }
            }

            if (row.RunGeneration != generation) return;

            if (totalRead > 0)
            {
                if (!DownloadResponseValidator.ValidateDownloadedFile(stagedPath, row.FileNameText, row.Category, out var validationError))
                {
                    try { File.Delete(stagedPath); } catch { }
                    row.SetTerminated(DownloadState.Error, validationError ?? "Downloaded MEGA file failed validation.");
                    return;
                }

                var finalization = await CompletedFileFinalizer.FinalizeCompletedFileAsync(
                    Path.GetDirectoryName(row.TargetPath)!, stagedPath, row.TargetPath, totalRead,
                    null, uri,
                    overwriteDestination ? DestinationCollisionPolicy.Overwrite : DestinationCollisionPolicy.AutoRename,
                    token).ConfigureAwait(false);
                if (row.RunGeneration != generation) return;
                if (!finalization.Succeeded)
                {
                    row.SetTerminated(DownloadState.Error,
                        finalization.Reason ?? finalization.ErrorCode ?? "MEGA download finalization failed.");
                    return;
                }

                row.TargetPath = finalization.FinalFilePath!;
                row.NoteProgress(totalRead, totalRead);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            else
            {
                try { File.Delete(stagedPath); } catch { }
                row.SetTerminated(DownloadState.Error, "Empty MEGA download.");
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
            if (!row.IsPauseRequested)
            {
                try { File.Delete(stagedPath); } catch { }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            _persist();
        }
    }

    private void EnsureTargetExtension(DownloadRow row, string extension)
    {
        var current = Path.GetExtension(row.TargetPath);
        var directory = Path.GetDirectoryName(row.TargetPath) ?? "";

        // If a media stream was misclassified into Code & Data, redirect it to Videos or Audio.
        if (row.StreamType is "hls" or "dash" or "youtube" or "ytdl" or "music" &&
            (directory.EndsWith("Code & Data", StringComparison.OrdinalIgnoreCase) || row.Category == "Code & Data"))
        {
            var isAudio = string.Equals(row.DashVideoId, "audio", StringComparison.OrdinalIgnoreCase)
                || row.StreamType == "music"
                || extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".aac", StringComparison.OrdinalIgnoreCase);

            row.Category = isAudio
                ? Gannet.Core.Organization.DownloadOrganizer.Audio
                : Gannet.Core.Organization.DownloadOrganizer.Videos;
            var settings = _settings();
            var root = string.IsNullOrWhiteSpace(settings.OrganizationRoot)
                ? Gannet.Core.Organization.DownloadOrganizer.DefaultRoot()
                : settings.OrganizationRoot;
            directory = Gannet.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
                root, row.Category, settings.OrganizationFolderNames, out _);
        }

        if (string.Equals(current, extension, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.GetDirectoryName(row.TargetPath), directory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var stem = Path.GetFileNameWithoutExtension(row.TargetPath);
        if (stem.Length == 0) stem = "video";
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        row.TargetPath = Path.Combine(directory, stem + extension);
        UniquifyTargetForFreshRun(row);
    }

    // A capture URL with no extension (Drive's /download) gets a placeholder
    // such as "download" or "download.bin" from ExtractFileName. Once the probe
    // sees Content-Disposition, replace only that placeholder; a real name
    // supplied by the capture always wins.
    private void ApplyProbeFileName(DownloadRow row, string? probeFileName)
    {
        if (string.IsNullOrWhiteSpace(probeFileName)) return;
        var currentName = Path.GetFileName(row.TargetPath);
        if (string.IsNullOrWhiteSpace(currentName)) return;
        var extension = Path.GetExtension(currentName);
        var stem = Path.GetFileNameWithoutExtension(currentName);
        var genericExtension = extension.Length == 0
            || extension.Equals(".bin", StringComparison.OrdinalIgnoreCase);
        var genericStem = stem.Equals("download", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("uc", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("file", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(stem,
                @"^(?:download|uc|file) \(\d+\)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!genericExtension || !genericStem) return;

        var directory = Path.GetDirectoryName(row.TargetPath);
        if (string.IsNullOrEmpty(directory)) return;
        var safeName = Path.GetFileName(probeFileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName)
            || safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        row.TargetPath = MakeTargetPathNamed(safeName, directory,
            Rows.Where(r => r != row).Select(r => r.TargetPath));
    }

    // Resume path: rebuild from a saved crash journal, no probe needed.
    public static DownloadJournalData? TryReadJournal(string journalPath)
    {
        try
        {
            return JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journalPath));
        }
        catch
        {
            return null;
        }
    }

    public async Task StartRunAsync(DownloadRow row, DownloadJournalData? probeData)
    {
        if (row.StreamType is "mega" or "mega-zip" || MegaClient.IsMegaFileUrl(row.Url))
        {
            UniquifyTargetForFreshRun(row);
            await RunMegaDownloadAsync(row);
            return;
        }
        if (row.StreamType is "hls" or "dash" or "torrent")
        {
            await RunStreamRowAsync(row);
            return;
        }
        var data = probeData ?? TryReadJournal(row.JournalPath);
        if (data is null)
        {
            row.SetTerminated(DownloadState.Error, "no journal data to resume");
            _persist();
            return;
        }
        var dataUri = new Uri(data.Url);
        var isFtpData = FtpProtocol.IsFtp(dataUri);
        FtpProxySettings? ftpProxy = null;
        if (isFtpData)
        {
            try
            {
                ftpProxy = ResolveFtpProxy(_settings(), data.Url, row.ProxyProfileName);
            }
            catch (InvalidOperationException ex)
            {
                row.SetTerminated(DownloadState.Error, ex.Message);
                _persist();
                return;
            }
        }
        if (!File.Exists(row.JournalPath))
        {
            var dir = Path.GetDirectoryName(row.JournalPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = row.JournalPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data));
            File.Move(tmp, row.JournalPath, overwrite: true);
        }

        // Generation guard: a stale run (superseded by a newer Resume) must not
        // overwrite the fresh run's state on its way out. All mutators here run on
        // the UI thread (SynchronizationContext captured), so no lock is needed.
        var generation = ++row.RunGeneration;
        row.SetTerminated(DownloadState.Running);
        row.TouchLastAttempt();
        _persist();
        var isBrowserStream = string.Equals(row.StreamType, "browser-stream", StringComparison.OrdinalIgnoreCase);
        var options = new SegmentedDownloaderOptions
        {
            ConnectionCount = EffectiveConnections(row),
            RateLimiter = ResolveLimiter(_settings()),
            RateLimiters = RowLimiters(row),
            ReadInactivityTimeoutOverride = isBrowserStream ? TimeSpan.FromMinutes(5) : null
        };
        var downloader = isFtpData
            ? new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(dataUri,
                    FtpProtocol.CredentialsFor(dataUri, row.AuthUser, row.AuthPass), ftpProxy),
                data, row.JournalPath, options)
            : (row.MetalinkMirrors is { Count: > 1 } mirrors
                ? new SegmentedDownloader(
                    new MultiMirrorFileRangeSource(ClientFor(row), mirrors, data.TotalSize),
                    data, row.JournalPath, options)
                : new SegmentedDownloader(ClientFor(row), data, row.JournalPath, options));
        if (probeData is null && downloader.TotalDownloaded > row.Downloaded)
        {
            row.NoteProgress(downloader.TotalDownloaded, data.TotalSize);
        }
        downloader.Progress += p => row.NoteProgress(p.DownloadedBytes, p.TotalBytes);
        row.ActiveDownloader = downloader;
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        var stagedPath = StagingPath(row);
        var overwriteDestination = row.AllowOverwrite || row.OverwriteOnPublish;
        row.OverwriteOnPublish = false;

        try
        {
            var result = await downloader.RunAsync(stagedPath, token);
            if (row.RunGeneration != generation) return;
            if (result.Completed)
            {
                if (!DownloadResponseValidator.ValidateDownloadedFile(stagedPath, row.FileNameText, row.Category, out var validationError))
                {
                    try { File.Delete(stagedPath); } catch { }
                    row.SetTerminated(DownloadState.Error, validationError ?? "Downloaded file failed response validation.");
                    if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                    return;
                }

                IntegrityExpectation? expectation = string.IsNullOrWhiteSpace(row.ExpectedSha256)
                    ? null
                    : new IntegrityExpectation(HashAlgorithmKind.Sha256, row.ExpectedSha256.Trim());
                var collisionPolicy = overwriteDestination
                    ? DestinationCollisionPolicy.Overwrite
                    : DestinationCollisionPolicy.AutoRename;
                var finalization = await CompletedFileFinalizer.FinalizeCompletedFileAsync(
                    Path.GetDirectoryName(row.TargetPath)!,
                    stagedPath,
                    row.TargetPath,
                    data.TotalSize,
                    expectation,
                    dataUri,
                    collisionPolicy,
                    token);
                if (!finalization.Succeeded)
                {
                    row.SetTerminated(DownloadState.Error,
                        finalization.Reason ?? finalization.ErrorCode ?? "Download finalization failed.");
                    if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                    return;
                }

                row.TargetPath = finalization.FinalFilePath!;
                row.NoteProgress(data.TotalSize, data.TotalSize);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                if (isBrowserStream) BrowserStreamServer.Current?.CompleteAndCleanupByDownloadUrl(row.Url);
            }
            else if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                if (isBrowserStream && !row.IsPauseRequested)
                {
                    BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                }
            }
            else
            {
                row.SetTerminated(DownloadState.Error, result.Error ?? "incomplete");
                if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
            }
        }
        catch (OperationCanceledException)
        {
            if (row.RunGeneration != generation) return;
            row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
            if (isBrowserStream && !row.IsPauseRequested)
            {
                BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or HlsDrmException or DashDrmException))
        {
            if (row.RunGeneration != generation) return;
            if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
                if (isBrowserStream && !row.IsPauseRequested)
                {
                    BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
                }
                return;
            }
            row.SetTerminated(DownloadState.Error, ex.Message);
            if (isBrowserStream) BrowserStreamServer.Current?.CancelByDownloadUrl(row.Url);
        }
        finally
        {
            // A superseded run must not clear the newer run's downloader.
            if (ReferenceEquals(row.ActiveDownloader, downloader)) row.ActiveDownloader = null;
            _persist();
        }
    }

    // Live per-segment snapshot for the Connections dialog (empty when the row
    // has no active engine instance: queued, finished or failed rows).
    public IReadOnlyList<ConnectionSnapshot> SnapshotConnections(DownloadRow row)
        => row.ActiveDownloader?.SnapshotConnections() ?? Array.Empty<ConnectionSnapshot>();

    // Effective connection count for a fresh run: the row's own value, or the
    // global per-URL resolution when the row is pinned to "Use Global Settings".
    private int EffectiveConnections(DownloadRow row) =>
        row.ConnectionsUseGlobal
            ? _settings().ResolveConnectionsForUrl(row.Url, null)
            : Math.Clamp(row.Connections, 1, 32);

    // Shared aggregate cap: one instance covers all concurrent rows; a raised
    // setting takes effect on the next run (a lowered one applies immediately
    // through SetLimit because the instance is reused).
    private RateLimiter? ResolveLimiter(AppSettings settings)
    {
        var kb = Math.Max(settings.SpeedLimitKbPerSec, 0);
        if (kb <= 0) return null;
        _limiter ??= new RateLimiter(kb * 1024L);
        _limiter.SetLimit(kb * 1024L);
        return _limiter;
    }

    // Per-download cap for this row, held in a stable list instance per row
    // so live speed limit updates affect running segmented jobs immediately;
    // the global aggregate cap (if any) still applies on top of it.
    // Null = the row stays Unlimited.
    private IReadOnlyList<RateLimiter>? RowLimiters(DownloadRow row) => SyncRowLimiterList(row);

    private IReadOnlyList<RateLimiter>? SyncRowLimiterList(DownloadRow row)
    {
        lock (_gate) return SyncRowLimiterListLocked(row);
    }

    private IReadOnlyList<RateLimiter>? SyncRowLimiterListLocked(DownloadRow row)
    {
        if (!_rowLimiterLists.TryGetValue(row, out var list))
        {
            list = new List<RateLimiter>(1);
            _rowLimiterLists[row] = list;
        }
        var kb = row.SpeedLimitKbPerSec;
        if (kb is > 0)
        {
            var bytesPerSec = (long)kb.Value * 1024L;
            if (list.Count == 0) list.Add(new RateLimiter(bytesPerSec));
            else list[0].SetLimit(bytesPerSec);
            return list;
        }
        foreach (var limiter in list) limiter.SetLimit(0);
        return null;
    }

    public bool SupportsLiveSpeedLimit(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        // Live per-row limiting is wired for the segmented HTTP engine (RowLimiters list).
        // Torrent (aria2), stream (HLS/Dash/browser-stream), YouTube, and MEGA rows apply limits on the next run only.
        return !row.IsTorrentRow
            && !MegaClient.IsMegaFileUrl(row.Url)
            && !string.Equals(row.StreamType, "hls", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "dash", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "browser-stream", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "youtube", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "ytdl", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "mega", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(row.StreamType, "mega-zip", StringComparison.OrdinalIgnoreCase);
    }

    public void SetRowSpeedLimit(DownloadRow row, int? kbPerSec)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.SpeedLimitKbPerSec = kbPerSec is > 0 ? kbPerSec : null;
        lock (_gate)
        {
            _ = SyncRowLimiterListLocked(row);
            if (!Rows.Contains(row)) _rowLimiterLists.Remove(row);
        }
    }

    public void SetRowUploadLimit(DownloadRow row, int? kbPerSec)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.StreamType != "torrent") return;
        row.TorrentOverrides ??= new TorrentPerTorrentOverrides();
        row.TorrentOverrides.UploadLimitBytes = kbPerSec is > 0 ? (long)kbPerSec.Value * 1024L : null;
        _persist();
        _ = ApplyPerTorrentLivePushAsync(row);
    }

    // TASK 0.38 (AT-11 / D-044): push the Live apply-scope torrent settings
    // into the running engine so a settings save takes effect immediately.
    // Called by MainWindow after every settings save. Never starts the
    // engine just to apply options: with no engine running, settings are
    // still persisted and are read fresh at every addTorrent. Engine-wide
    // globals go through aria2.changeGlobalOption (process-wide, HTTP +
    // BitTorrent); the Live per-gid knobs are additionally sent to each
    // running torrent job (aria2.changeOption) so they bite now, not on
    // the next added torrent. Failures per row are tolerated (the job may
    // have finished between enumeration and call); a total global-apply
    // failure falls back to one-key-at-a-time applies so a single rejected
    // value cannot wedge the whole set. Returns a one-line audit summary.
    internal async Task<string> ApplyLiveTorrentSettingsAsync(Gannet.Core.Engine.TorrentSettings torrents)
    {
        ArgumentNullException.ThrowIfNull(torrents);

        var engine = SharedAria2Engine.TryGet();
        if (engine is null)
        {
            const string skip = "live apply skipped: aria2 engine is not running yet (settings are read fresh at the next torrent job)";
            DownloadStore.Audit("live-apply: " + skip);
            return skip;
        }

        var notes = new List<string>();

        var global = Gannet.Core.Engine.TorrentLiveOptions.BuildGlobalOptionMap(torrents);
        try
        {
            await engine.ChangeGlobalOptionAsync(global).ConfigureAwait(false);
            notes.Add($"globals applied: {string.Join(",", global.Keys)}");
        }
        catch (Exception)
        {
            // One key at a time so a single rejected value cannot reject the set.
            var applied = new List<string>();
            foreach (var (key, value) in global)
            {
                try
                {
                    await engine.ChangeGlobalOptionAsync(
                        new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value })
                        .ConfigureAwait(false);
                    applied.Add(key);
                }
                catch (Exception inner)
                {
                    notes.Add($"global '{key}' refused: {inner.Message}");
                }
            }
            notes.Add(applied.Count > 0
                ? $"globals applied singly: {string.Join(",", applied)}"
                : "no globals applied");
        }

        var liveRows = Rows
            .Where(r => r.Aria2Gid.Length > 0 &&
                        r.State is DownloadState.Running or DownloadState.Queued
                            or DownloadState.Paused or DownloadState.Seeding)
            .ToList();
        var globalPerGid = Gannet.Core.Engine.TorrentLiveOptions.BuildPerGidOptionMap(torrents);
        var appliedRows = 0;
        foreach (var row in liveRows)
        {
            // TASK 0.51 (Feature F10 / B2): a row carrying per-torrent Live
            // overrides keeps them across Live saves - the row's overrides
            // win over the globals exactly like they do at submit time.
            var perGid = new Dictionary<string, string>(globalPerGid, StringComparer.Ordinal);
            if (row.TorrentOverrides is { } rowOverrides)
            {
                if (rowOverrides.UploadLimitBytes is { } up)
                    perGid["max-upload-limit"] = Math.Max(0, up).ToString();
                if (rowOverrides.DownloadLimitBytes is { } down)
                    perGid["max-download-limit"] = Math.Max(0, down).ToString();
                if (rowOverrides.MaxPeers is { } maxPeers)
                    perGid["bt-max-peers"] = Math.Max(1, maxPeers).ToString();
            }
            try
            {
                await engine.ChangeOptionAsync(row.Aria2Gid, perGid).ConfigureAwait(false);
                appliedRows++;
            }
            catch (Exception)
            {
                // Job already finished or was removed - not an error.
            }
        }
        notes.Add($"per-gid live options pushed to {appliedRows}/{liveRows.Count} active torrent job(s)");

        var summary = string.Join("; ", notes);
        DownloadStore.Audit("live-apply: " + summary);
        return summary;
    }

    private readonly SemaphoreSlim _engineRestartGate = new(1, 1);

    // TASK 0.42 (Feature F1 / A1): deterministic, single-flight engine-restart
    // orchestrator. Stops ONLY this instance's managed child aria2c, spawns a
    // fresh one with the (updated) startup arguments derived from the current
    // settings, re-attaches exactly the rows that were active beforehand
    // (fresh GIDs, resumed from progress), and leaves every row that was
    // already Paused/Queued/Completed/Error untouched. Never kills external
    // or orphan aria2c processes.
    internal async Task<string> RestartTorrentEngineAsync(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (!await _engineRestartGate.WaitAsync(0).ConfigureAwait(false))
        {
            return "engine-restart skipped: a restart is already in progress";
        }
        try
        {
            var oldPid = SharedAria2Engine.TryGet()?.ProcessId;
            // 1. Detach every torrent row from its engine job. The aria2 session
            //    file cannot serialize uploaded torrent payload jobs (verified:
            //    the session is always 0 B for addTorrent jobs), so after the
            //    swap the GIDs are worthless everywhere. Clear them all so the
            //    stale values can never poison adoption/reconciliation, and so
            //    the re-attach below knows exactly which rows to re-create.
            var torrentRows = Rows
                .Where(r => r.StreamType == "torrent" && !string.IsNullOrWhiteSpace(r.Aria2Gid))
                .ToList();
            foreach (var row in torrentRows)
            {
                row.Aria2Gid = string.Empty;
            }
            // 2. Snapshot the rows that are active RIGHT NOW and ask them to
            //    settle to Paused with a USER-INITIATED pause. A synthetic pause
            //    would be auto-resumed by the idle scheduler racing the engine
            //    swap (observed 2026-11-15: the scheduler spawned the replacement
            //    engine with stale boot-time startup settings before the
            //    orchestrator's own settings were recorded); a user-initiated
            //    pause is deliberately excluded from the scheduler, and this
            //    orchestrator resumes exactly these rows below.
            // Previously-paused rows (user-paused, engine job orphaned): they
            // are re-created after the swap and settled straight back to Paused
            // with fresh GIDs, preserving the user's pause intent. Snapshot
            // BEFORE the pause loop so the just-paused affected rows are not
            // double-counted here.
            var pausedOrphans = Rows
                .Where(r => r.StreamType == "torrent" && r.State == DownloadState.Paused)
                .ToList();
            var affected = Rows
                .Where(r => r.State is DownloadState.Running or DownloadState.Seeding)
                .ToList();
            foreach (var row in affected)
            {
                try
                {
                    Pause(row, userInitiated: true);
                }
                catch { }
            }
            // Every stale gid has been detached, so anything left referencing a
            // gid must be re-created; nothing can leak a dead identifier forward.
            _persist();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var stillActive = affected.Count(r => r.State is DownloadState.Running or DownloadState.Seeding);
                if (stillActive == 0) break;
                await Task.Delay(150).ConfigureAwait(false);
            }
            _persist();

            // 3. Record the settings the replacement engine must start with
            // BEFORE the swap, so anything else that snapshots startup args in
            // between picks up the new values too.
            try { DownloadStore.Audit($"engine-restart: recording startup settings disk-cache={_settings().Torrents.DiskCacheMegabytes}M"); } catch { }
            SharedAria2Engine.RecordStartupSettings(_settings().Torrents);

            // 4. Stop ONLY our managed child (saves session, kills our pid)
            //    and spawn the replacement in one step, emitting the spec's
            //    deterministic role-tagged audit line.
            try
            {
                await SharedAria2Engine.RestartTorrentEngineAsync(reason).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var fail = $"engine-restart: role=torrent oldPid={oldPid?.ToString() ?? "none"} newPid=none resumed=0 reason={reason} spawn-failed={ex.Message}";
                DownloadStore.Audit(fail);
                return fail;
            }

            var newPid = SharedAria2Engine.TryGet()?.ProcessId;

            // 5. Re-apply the Live-scope globals on the NEW engine so they are
            // not silently lost across the swap (this fires the same live-apply
            // path as a settings Save).
            try { await ApplyLiveTorrentSettingsAsync(_settings().Torrents).ConfigureAwait(false); }
            catch { }

            // 6. Re-create the PREVIOUSLY-PAUSED rows first, settled straight
            // back to Paused. This also populates the new engine with jobs for
            // them, which opens the startup-recovery gate for the previously
            // active rows re-submitted below.
            var reattached = 0;
            foreach (var row in pausedOrphans)
            {
                try
                {
                    ReattachEngineRestartPausedRow(row);
                    reattached++;
                }
                catch { }
            }

            // 7. Resume exactly the rows that were active before the swap.
            // Their gids were detached pre-swap, so the submission path
            // re-creates fresh jobs and re-enters the normal resume flow.
            var resumed = 0;
            foreach (var row in affected)
            {
                try
                {
                    if (row.State is not DownloadState.Paused) continue;
                    row.EngineRestartReattach = true;
                    Resume(row);
                    resumed++;
                }
                catch { }
            }
            _persist();

            var summary = $"engine-restart: oldPid={oldPid?.ToString() ?? "none"} newPid={newPid?.ToString() ?? "none"} resumed={resumed} reattached={reattached} reason={reason}";
            DownloadStore.Audit(summary);
            return summary;
        }
        finally
        {
            _engineRestartGate.Release();
        }
    }

    // TASK 0.42 (Feature F1 / A1): re-enqueue a previously-paused torrent row
    // whose engine job was orphaned by an in-place engine restart. Re-uses the
    // pump; the submission path settles the row straight back to Paused
    // (DownloadManager.Reattach pause branch) without entering the run path.
    // Deliberately does NOT clear ManualPause / IsPauseRequested / RecoveryIntent
    // (unlike Resume) so the user's pause intent is preserved verbatim.
    internal void ReattachEngineRestartPausedRow(DownloadRow row)
    {
        if (row.State != DownloadState.Paused) return;
        if (row.StreamType != "torrent") return;
        row.EngineRestartReattach = true;
        row.EngineRestartReattachPaused = true;
        lock (_gate)
        {
            if (_queue.Contains(row)) return;
            _queue.Insert(0, row);
        }
        row.SetTerminated(DownloadState.Queued);
        _persist();
        Pump();
    }

    // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): build the
    // option-map settings for ONE row as clone(current) overlaid with the
    // row's captured New-torrents snapshot (when any). Live and Engine-restart
    // scoped values stay current; only New-torrents values are frozen at
    // capture time, which is exactly the "existing jobs retain theirs"
    // contract. Legacy rows without a snapshot behave as before (current
    // globals) until their next submission stamps one.
    // TASK 0.51 (Feature F10 / B2): when a torrent row is created or its
    // infohash becomes known, revive the per-torrent overrides saved under
    // that infohash in the profile store (AT-15 "re-adding offers to
    // restore" — Gannet restores automatically and logs it). Never overrides
    // overrides the row already carries.
    private static void TryRestoreOverridesFromInfoHash(DownloadRow row)
    {
        if (row.TorrentOverrides is { } existing && existing.HasAnySetSlot()) return;
        try
        {
            var key = Gannet.Core.Engine.TorrentInfoHash.Normalize(row.TorrentInfoHash);
            if (key is null) return;
            var map = Gannet.Core.Engine.TorrentOverridesStore.Load();
            if (map.TryGetValue(key, out var saved) && saved.HasAnySetSlot())
            {
                row.TorrentOverrides = saved;
                DownloadStore.Audit($"overrides-restored: infohash={key} ts={DateTimeOffset.UtcNow:O}");
            }
        }
        catch { /* best-effort */ }
    }

    private static Gannet.Core.Engine.TorrentSettings BuildJobTorrentSettings(
        DownloadRow row, Gannet.Core.Engine.TorrentSettings current)
    {
        var merged = current.Clone();
        if (!string.IsNullOrWhiteSpace(row.TorrentJobOptionsSnapshotJson))
        {
            try
            {
                var snapshot = System.Text.Json.JsonSerializer
                    .Deserialize<Gannet.Core.Engine.TorrentJobOptionsSnapshot>(row.TorrentJobOptionsSnapshotJson);
                snapshot?.ApplyTo(merged);
            }
            catch
            {
                // Corrupt/legacy snapshot: keep the merged (current) values —
                // an honest option map beats an exception here.
            }
        }
        return merged;
    }

    // TASK 0.43 (Feature F2 / A2): the number of torrent rows that are
    // currently active (Running or Seeding) — i.e. the rows that keep their
    // own New-torrents option values until the user opts into "Apply to
    // running torrents".
    internal int CountRunningTorrentsKeepingValue() =>
        Rows.Count(r => r.StreamType == "torrent"
            && (r.State == DownloadState.Running || r.State == DownloadState.Seeding));

    // TASK 0.43 (Feature F2 / A2, AT-11 New-torrents scope): re-attach the
    // currently-running torrent rows with the updated New-torrents settings.
    // Unlike the engine restart (F1), the SharedAria2Engine process is NOT
    // stopped or restarted - the pid stays identical. Each row is:
    //   1. re-stamped with the new snapshot (updated New-torrents settings),
    //   2. retired from its live poll loop (RunGeneration bump - old loop
    //      returns silently, so no transient error/cancel noise is persisted),
    //   3. removed from the running engine (aria2.remove) keeping .aria2,
    //   4. re-submitted through the normal Resume -> Pump -> submission path
    //      (fresh GID, same piece progress, new option map).
    // Private-torrent tracker guards and per-row TorrentTrackers merges are
    // re-applied inside the normal submission pipeline. Returns a summary for
    // the audit log.
    internal async Task<string> ReconnectRunningTorrentsAsync(
        Gannet.Core.Engine.TorrentSettings updatedSettings,
        IReadOnlyList<string>? changedKeys)
    {
        ArgumentNullException.ThrowIfNull(updatedSettings);
        if (!await _engineRestartGate.WaitAsync(0).ConfigureAwait(false))
        {
            return "apply-running-torrents: a swap/restart is already in progress";
        }
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is null)
            {
                return "apply-running-torrents: engine not running; nothing to reconnect";
            }
            var enginePid = engine.ProcessId;
            var affected = Rows
                .Where(r => r.StreamType == "torrent"
                    && (r.State == DownloadState.Running || r.State == DownloadState.Seeding))
                .ToList();
            var reconnected = 0;
            var removed = 0;
            foreach (var row in affected)
            {
                try
                {
                    // 1. Stamp the new snapshot (updated New-torrents globals).
                    row.TorrentJobOptionsSnapshotJson = System.Text.Json.JsonSerializer
                        .Serialize(Gannet.Core.Engine.TorrentJobOptionsSnapshot.From(updatedSettings));
                    // 2. Retire the live poll loop so its next TellStatus sees a
                    //    stale generation and exits without touching the row.
                    ++row.RunGeneration;
                    // 3. Detach the job. The .aria2 control file persists, piece
                    //    continuity will be re-established by the new job.
                    var oldGid = row.Aria2Gid;
                    row.Aria2Gid = string.Empty;
                    if (!string.IsNullOrWhiteSpace(oldGid))
                    {
                        try { await DetachTorrentJobForRestartAsync(engine, oldGid).ConfigureAwait(false); removed++; }
                        catch { /* job may already be gone; the row reattaches regardless */ }
                    }
                    // 4. Re-submit through the normal resume path with a fresh
                    //    gid; the built option map comes from the new snapshot.
                    row.EngineRestartReattach = true;
                    reconnected++;
                }
                catch { }
            }
            _persist();
            foreach (var row in affected)
            {
                try
                {
                    if (row.State is not (DownloadState.Running or DownloadState.Seeding)) continue;
                    // Settle into Paused (the old run state was retired above),
                    // then Resume through the normal path: fresh gid, new option
                    // map from the re-stamped snapshot, .aria2 piece continuity.
                    row.SetTerminated(DownloadState.Paused);
                    Resume(row);
                }
                catch { }
            }
            _persist();
            var keys = changedKeys is { Count: > 0 } ? string.Join(",", changedKeys) : "unspecified";
            var summary = $"apply-running-torrents: reconnected={reconnected} enginePid={enginePid} keys={keys}";
            DownloadStore.Audit(summary);
            return summary;
        }
        finally
        {
            _engineRestartGate.Release();
        }
    }

    // TASK 0.52 (Feature F11 / B3): pushes the effective overall limit pair
    // (only max-overall-download-limit / max-overall-upload-limit) via
    // aria2.changeGlobalOption. Never touches per-torrent keys. Returns
    // true when the engine accepted the options.
    internal async Task<bool> PushGlobalOverallLimitsAsync(long downloadBytes, long uploadBytes, string mode)
    {
        var engine = SharedAria2Engine.TryGet();
        if (engine is null)
        {
            DownloadStore.Audit($"speed-schedule: no-engine mode={mode} dl={downloadBytes} ul={uploadBytes}");
            return false;
        }
        var payload = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["max-overall-download-limit"] = Math.Max(0, downloadBytes).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["max-overall-upload-limit"] = Math.Max(0, uploadBytes).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        try
        {
            await engine.ChangeGlobalOptionAsync(payload).ConfigureAwait(false);
            DownloadStore.Audit($"speed-schedule: pushed mode={mode} dl={downloadBytes} ul={uploadBytes}");
            return true;
        }
        catch (Exception ex)
        {
            DownloadStore.Audit($"speed-schedule: refused mode={mode} dl={downloadBytes} ul={uploadBytes} error={ex.Message}");
            return false;
        }
    }

    // TASK 0.51 (Feature F10 / B2): pushes the row's *live* per-torrent
    // override caps (upload/download/max peers) into the running GID via
    // aria2.changeOption without touching the GID or its payload progress.
    // Slots that are not explicitly set fall back to the current globals
    // (the "Reset to global" semantics).
    internal async Task<string> ApplyPerTorrentLivePushAsync(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.StreamType != "torrent" || string.IsNullOrWhiteSpace(row.Aria2Gid))
            return "per-torrent-live: row is not a live torrent job";
        var globals = _settings().Torrents;
        var per = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["max-upload-limit"] = Math.Max(0,
                row.TorrentOverrides?.UploadLimitBytes ?? globals.PerTorrentUploadLimitBytes).ToString(),
            ["max-download-limit"] = Math.Max(0,
                row.TorrentOverrides?.DownloadLimitBytes ?? globals.PerTorrentDownloadLimitBytes).ToString(),
            ["bt-max-peers"] = Math.Max(1,
                row.TorrentOverrides?.MaxPeers ?? globals.MaxPeersPerTorrent).ToString()
        };
        var engine = SharedAria2Engine.TryGet();
        if (engine is null) return "per-torrent-live: engine not running; row will pick them up on next start";
        try
        {
            await engine.ChangeOptionAsync(row.Aria2Gid, per).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return $"per-torrent-live: refused ({ex.Message})";
        }
        var summary = $"per-torrent-live: pushed max-upload-limit={per["max-upload-limit"]} max-download-limit={per["max-download-limit"]} bt-max-peers={per["bt-max-peers"]} gid={row.Aria2Gid}";
        DownloadStore.Audit(summary);
        return summary;
    }

    // aria2.remove moves an active job to the stopped list, but the stopped
    // result still owns the info-hash. Re-adding the same torrent before the
    // result is cleared fails with errorCode 12 ("InfoHash ... is already
    // registered"). Detach must therefore do both steps and wait for the job
    // to leave the active/waiting set before the caller re-submits it.
    private static async Task DetachTorrentJobForRestartAsync(Aria2Engine engine, string gid)
    {
        if (string.IsNullOrWhiteSpace(gid)) return;
        try { await engine.RemoveAsync(gid).ConfigureAwait(false); } catch { }
        for (var attempt = 0; attempt < 20; attempt++)
        {
            string? status;
            try { status = (await engine.TellStatusAsync(gid).ConfigureAwait(false))?["status"]?.ToString(); }
            catch { return; } // already gone from the engine entirely
            if (string.Equals(status, "removed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "error", StringComparison.OrdinalIgnoreCase))
            {
                for (var clear = 0; clear < 10; clear++)
                {
                    try { await engine.RemoveDownloadResultAsync(gid).ConfigureAwait(false); return; }
                    catch { await Task.Delay(50).ConfigureAwait(false); }
                }
                return;
            }
            await Task.Delay(50).ConfigureAwait(false);
        }
        // The job never settled; clear a stopped result if one exists. A still
        // active job makes the re-add fail honestly instead of hanging here.
        try { await engine.RemoveDownloadResultAsync(gid).ConfigureAwait(false); } catch { }
    }

    // TASK 0.51 (Feature F10 / B2, AT-11 scoped restart): reconnects ONLY the
    // given torrent rows (Stop -> Resume on the same engine PID). Sibling
    // torrents are untouched. Used when one or more "Restarts torrent" scope
    // overrides change (seeding goal / trackers / file selection /
    // preview priority / delete-unselected). The row is paused, its .aria2
    // control file persists, and the re-submission runs through the normal
    // resume path so the new option map is built from the job snapshot +
    // the row's per-torrent overrides.
    internal async Task<string> RestartTorrentRowAsync(DownloadRow row, string reason)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(reason);
        if (!await _engineRestartGate.WaitAsync(0).ConfigureAwait(false))
            return "per-torrent-restart: a swap/restart is already in progress";
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is null) { DownloadStore.Audit($"per-torrent-restart: skipped no-engine row={row.FileNameText}"); return "per-torrent-restart: engine not running"; }
            var enginePid = engine.ProcessId;
            var oldGid = row.Aria2Gid;
            if (!string.IsNullOrWhiteSpace(oldGid))
            {
                ++row.RunGeneration;
                row.Aria2Gid = string.Empty;
                await DetachTorrentJobForRestartAsync(engine, oldGid).ConfigureAwait(false);
            }
            _persist();
            row.TorrentJobOptionsSnapshotJson = System.Text.Json.JsonSerializer
                .Serialize(Gannet.Core.Engine.TorrentJobOptionsSnapshot.From(_settings().Torrents));
            if (row.State is DownloadState.Running or DownloadState.Seeding)
            {
                row.SetTerminated(DownloadState.Paused);
                Resume(row);
            }
            _persist();
            var summary = $"per-torrent-restart: row={row.FileNameText} reason={reason} enginePid={enginePid} oldGid={oldGid}";
            DownloadStore.Audit(summary);
            return summary;
        }
        finally
        {
            _engineRestartGate.Release();
        }
    }

    // TASK 0.87 (F6 / AD-87-01): shipped engine apply for a Gate-approved
    // piece-priority change. Writes ONLY bt-prioritize-piece via the per-torrent
    // override value, persists, then reconnects the single row on the same
    // engine PID (RestartTorrentRowAsync). Never deletes payload. The Gate
    // decision was already made in PiecePriorityService; this is the attributed
    // write path, not a second Gate evaluation.
    // TASK 0.89 (F23 / AD-89-02): execute a Gate-approved VPN action. Pause and
    // resume act on all torrent rows (the Gate decision was already made in the
    // service). EngineRestart is a FULL aria2 process restart with a new PID —
    // the only shipped path that applies global engine options. Never deletes
    // payload.
    // TASK 0.91 (F13 / AD-91-06): persist a user's pre-download selection via
    // the existing DownloadRow.Dash*Id fields. DashTextId is reused for both
    // DASH and HLS text tracks. No pipeline/engine mutation.
    // TASK 0.91 (AD-91-05): clear the picker hold and start the deferred row.
    internal void ReleaseVariantHoldRow(string downloadId)
    {
        var row = Rows.FirstOrDefault(r => string.Equals(r.FileNameText, downloadId, StringComparison.Ordinal)
            || string.Equals(r.Url, downloadId, StringComparison.Ordinal)
            || string.Equals(r.Aria2Gid, downloadId, StringComparison.Ordinal));
        if (row is null) return;
        row.IsHeld = false;
        row.IsDeferred = false;
        _persist();
        // Resume handles both Paused (held) and Queued (deferred) rows, clears
        // the deferred flag and pumps the lane (DownloadManager.cs:4416+).
        Resume(row);
        DownloadStore.Audit($"picker: hold released id={downloadId} state={row.State}");
    }

    internal void ApplyVariantSelectionToRow(
        string downloadId, Gannet.Core.VariantPicker.VariantSelection selection)
    {
        var row = Rows.FirstOrDefault(r => string.Equals(r.FileNameText, downloadId, StringComparison.Ordinal)
            || string.Equals(r.Aria2Gid, downloadId, StringComparison.Ordinal)
            || string.Equals(r.Url, downloadId, StringComparison.Ordinal));
        if (row is null) return;
        ApplyVariantFields(row, selection);
        DownloadStore.Audit($"picker: selection gid={row.Aria2Gid} video={selection.VideoId} audio={selection.AudioId} text={selection.TextId} source={selection.Source}");
    }

    private void ApplyVariantFields(DownloadRow row, Gannet.Core.VariantPicker.VariantSelection selection)
    {
        if (!string.IsNullOrWhiteSpace(selection.VideoId)) row.DashVideoId = selection.VideoId;
        row.DashAudioId = selection.AudioId ?? "";
        row.DashTextId = selection.TextId ?? "";
        _persist();
    }

    // TASK 0.91 (F13): switch the variant of a stream row that is already
    // running. aria2 and the shipped stream downloaders cannot swap tracks in a
    // live stream, so an explicit switch cancels the current attempt, discards
    // its partial stream work (bytes from two renditions are never mixed) and
    // restarts the row with the new Dash*Id values. Completed rows are refused.
    internal async System.Threading.Tasks.Task<string> SwitchStreamVariantAsync(
        DownloadRow row, Gannet.Core.VariantPicker.VariantSelection selection)
    {
        if (row.StreamType is not ("dash" or "hls"))
            return "switch: row is not a DASH/HLS stream";
        if (row.State == DownloadState.Completed)
            return "switch: completed download cannot be switched";
        ApplyVariantFields(row, selection);
        if (row.State is DownloadState.Running or DownloadState.Probing)
        {
            Cancel(row);
            for (var i = 0; i < 50 && row.State is DownloadState.Running or DownloadState.Probing; i++)
                await System.Threading.Tasks.Task.Delay(100).ConfigureAwait(false);
        }
        DiscardStreamWork(row);
        row.IsHeld = false;
        Resume(row);
        DownloadStore.Audit($"picker: switch-restart row={row.FileNameText} video={row.DashVideoId} audio={row.DashAudioId} text={row.DashTextId}");
        return $"switch: restarting {row.FileNameText} with the selected variant";
    }

    // TASK 0.90 (F24 / AD-90-04): run the real scanner with ProcessStartInfo
    // ArgumentList (no shell, no cmd.exe). Timeout kills the process and yields
    // Unknown — never clean.
    internal async System.Threading.Tasks.Task<Gannet.Core.Scanner.ScanObservation> RunScannerProcessAsync(
        Gannet.Core.Scanner.ScanRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (string.IsNullOrWhiteSpace(request.ExecutablePath))
                return new Gannet.Core.Scanner.ScanObservation(request.TorrentId, request.FilePath,
                    Gannet.Core.Scanner.ScanResult.Error, -1, Array.Empty<string>(), now);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = request.ExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (request.Arguments is not null)
                foreach (var arg in request.Arguments) psi.ArgumentList.Add(arg);
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null)
                return new Gannet.Core.Scanner.ScanObservation(request.TorrentId, request.FilePath,
                    Gannet.Core.Scanner.ScanResult.Error, -1, Array.Empty<string>(), now);
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            var timeoutMs = ScannerTimeoutProvider?.Invoke() ?? 300000;
            if (timeoutMs <= 0) timeoutMs = 300000;
            using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMilliseconds(timeoutMs)))
            {
                try { await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(true); } catch { }
                    return Gannet.Core.Scanner.ScannerEvaluator.Timeout(request.TorrentId, request.FilePath, now);
                }
            }
            var stdout = await outTask.ConfigureAwait(false);
            var stderr = await errTask.ConfigureAwait(false);
            var observation = Gannet.Core.Scanner.ScannerEvaluator.FromProcess(
                request.TorrentId, request.FilePath, proc.ExitCode, stdout + "\n" + stderr, now);
            DownloadStore.Audit($"scanner: gid={request.TorrentId} exit={proc.ExitCode} result={observation.Result}");
            return observation;
        }
        catch (Exception ex)
        {
            DownloadStore.Audit($"scanner: process-failed {ex.GetType().Name}");
            return new Gannet.Core.Scanner.ScanObservation(request.TorrentId, request.FilePath,
                Gannet.Core.Scanner.ScanResult.Error, -1, Array.Empty<string>(), now);
        }
    }

    private readonly Dictionary<string, string> _scannerOriginalPaths =
        new(StringComparer.OrdinalIgnoreCase);

    // TASK 0.90 (F24 / G1): quarantine is a MOVE into the configured directory;
    // restore moves the file back. Nothing is ever deleted.
    internal async System.Threading.Tasks.Task<Gannet.Core.Scanner.FileActionResult> ApplyScannerFileActionAsync(
        Gannet.Core.Scanner.FileActionResult result)
    {
        await System.Threading.Tasks.Task.CompletedTask.ConfigureAwait(false);
        try
        {
            if (result.Action == Gannet.Core.Scanner.FileAction.Quarantine)
            {
                var dir = ScannerQuarantineDirectory;
                if (string.IsNullOrWhiteSpace(dir)) return result;
                System.IO.Directory.CreateDirectory(dir);
                var name = $"{DateTimeOffset.UtcNow:yyyyMMddHHmmss}_{System.IO.Path.GetFileName(result.SourcePath)}";
                var dest = System.IO.Path.Combine(dir, name);
                if (System.IO.File.Exists(result.SourcePath))
                {
                    System.IO.File.Move(result.SourcePath, dest); // MOVE, never delete
                    _scannerOriginalPaths[result.TorrentId] = result.SourcePath;
                    DownloadStore.Audit($"scanner: quarantine MOVE gid={result.TorrentId} dest={dest}");
                    return result with { DestinationPath = dest };
                }
            }
            else if (result.Action == Gannet.Core.Scanner.FileAction.Restore)
            {
                if (_scannerOriginalPaths.TryGetValue(result.TorrentId, out var original)
                    && System.IO.File.Exists(result.SourcePath))
                {
                    System.IO.File.Move(result.SourcePath, original); // MOVE back
                    _scannerOriginalPaths.Remove(result.TorrentId);
                    DownloadStore.Audit($"scanner: restore MOVE gid={result.TorrentId} dest={original}");
                    return result with { DestinationPath = original };
                }
            }
        }
        catch (Exception ex)
        {
            DownloadStore.Audit($"scanner: file-action-failed {ex.GetType().Name} — no delete performed");
        }
        return result;
    }

    internal async System.Threading.Tasks.Task<string> ApplyVpnGuardActionAsync(
        Gannet.Core.VpnGuard.VpnAction action, int oldPid, int newPid)
    {
        if (action == Gannet.Core.VpnGuard.VpnAction.EngineRestart)
        {
            var result = await RestartTorrentEngineAsync("vpn-guard: global interface binding").ConfigureAwait(false);
            DownloadStore.Audit($"vpn-guard: engine-restart oldPid={oldPid} reported={newPid} result={result}");
            return result;
        }
        var affected = 0;
        foreach (var row in Rows.ToList())
        {
            try
            {
                if (action == Gannet.Core.VpnGuard.VpnAction.PauseAll
                    && row.State is DownloadState.Running or DownloadState.Queued) { Pause(row, userInitiated: false); affected++; }
                else if (action == Gannet.Core.VpnGuard.VpnAction.ResumeAll
                    && row.State is DownloadState.Paused) { Resume(row); affected++; }
            }
            catch { /* one row must not fault the guard */ }
        }
        var summary = $"vpn-guard: {action} rows={affected}";
        DownloadStore.Audit(summary);
        return summary;
    }

    internal (long? FileSize, bool IsPrivate) GetPiecePriorityInfo(string gid)
    {
        var row = Rows.FirstOrDefault(r => string.Equals(r.Aria2Gid, gid, StringComparison.Ordinal));
        if (row is null || row.StreamType != "torrent") return (null, false);
        return (row.TotalSize > 0 ? row.TotalSize : null, row.TorrentIsPrivate);
    }

    // TASK 0.88 (F2): metadata-derived privacy. A torrent row exists only once
    // the .torrent/magnet metadata has been parsed; absent row/metadata => no
    // metadata => Unknown (fail-safe private in the F2 domain).
    internal (bool IsPrivate, bool HasMetadata) GetSwarmPrivacy(string gid)
    {
        var row = Rows.FirstOrDefault(r => string.Equals(r.Aria2Gid, gid, StringComparison.Ordinal));
        if (row is null) return (false, false);
        return (row.TorrentIsPrivate, true);
    }

    // TASK 0.88 (F2 / AD-88-02): additive tracker substitution. Replaces
    // Gannet's fallback announce list on this single row via the existing
    // AdditionalTrackers override, persists, and reconnects through the shipped
    // RestartTorrentRowAsync (same engine PID, payload preserved). aria2 appends
    // these URIs to the torrent's embedded announce list — embedded URIs remain.
    internal async System.Threading.Tasks.Task<string> ApplySwarmTrackerRecoveryAsync(
        string gid, IReadOnlyList<string> trackers, string reason)
    {
        if (string.IsNullOrWhiteSpace(gid)) return "swarm-recovery: empty gid";
        var row = Rows.FirstOrDefault(r => string.Equals(r.Aria2Gid, gid, StringComparison.Ordinal));
        if (row is null) return "swarm-recovery: row not found";
        if (row.StreamType != "torrent") return "swarm-recovery: not a torrent job";
        if (row.TorrentIsPrivate) return "swarm-recovery: private torrent refused";

        row.TorrentOverrides ??= new Gannet.Core.Engine.TorrentPerTorrentOverrides();
        row.TorrentOverrides.AdditionalTrackers = trackers.ToList();
        _persist();
        DownloadStore.Audit($"swarm-recovery: gid={gid} trackers={trackers.Count} reason={reason} additive=true");
        return await RestartTorrentRowAsync(row, $"swarm-recovery: {reason}").ConfigureAwait(false);
    }

    private void SetPiecePriorityBadge(string gid, string text)
    {
        var app = System.Windows.Application.Current;
        if (app is not null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(() => SetPiecePriorityBadge(gid, text));
            return;
        }
        var row = Rows.FirstOrDefault(r => string.Equals(r.Aria2Gid, gid, StringComparison.Ordinal));
        if (row is not null) row.PieceModeBadgeText = text;
    }

    internal async System.Threading.Tasks.Task<string> ApplyPiecePriorityValueAsync(
        string gid, string value, string reason)
    {
        if (string.IsNullOrWhiteSpace(gid))
            return "piece-priority: empty gid";
        var row = Rows.FirstOrDefault(r => string.Equals(r.Aria2Gid, gid, StringComparison.Ordinal));
        if (row is null)
            return "piece-priority: row not found for gid";
        if (row.StreamType != "torrent")
            return "piece-priority: row is not a torrent job";

        row.TorrentOverrides ??= new Gannet.Core.Engine.TorrentPerTorrentOverrides();
        row.TorrentOverrides.PiecePriorityValue = string.IsNullOrWhiteSpace(value) ? null : value;
        _persist();
        DownloadStore.Audit($"piece-priority: gid={gid} value={value} reason={reason}");

        if (string.IsNullOrWhiteSpace(value))
            return "piece-priority: RarestFirst (no option written; next start uses aria2 default)";

        // Restart-scope: reconnect ONLY this row (AT-11), same engine PID,
        // .aria2 control file and payload preserved.
        return await RestartTorrentRowAsync(row, $"piece-priority: {reason}").ConfigureAwait(false);
    }

    public void Pause(DownloadRow row) => Pause(row, userInitiated: true);

    // userInitiated=false marks the pause as synthetic (quota limiter, or a
    // pause used to settle a row before an overwrite/delete). The scheduler
    // resumes synthetic pauses when the window rolls over; a user-initiated
    // pause stays out of the lane's reach for good.
    public void Pause(DownloadRow row, bool userInitiated)
    {
        if (row.State is not (DownloadState.Running or DownloadState.Seeding)) return;
        row.IsPauseRequested = true;
        row.ManualPause = userInitiated;
        if (userInitiated && row.StreamType == "torrent") row.RecoveryIntent = TorrentRecoveryIntent.UserPaused;
        row.Cts.Cancel();
    }

    public void Cancel(DownloadRow row)
    {
        if (row.State == DownloadState.Queued)
        {
            lock (_gate) _queue.Remove(row);
            row.ScheduledStartUtc = null;
            row.SetTerminated(DownloadState.Cancelled);
            DiscardStreamWork(row);
            _persist();
            return;
        }
        if (row.State == DownloadState.Paused)
        {
            lock (_gate) _queue.Remove(row);
            row.ScheduledStartUtc = null;
            row.SetTerminated(DownloadState.Cancelled);
            DiscardStreamWork(row);
            _persist();
            return;
        }
        if (row.State != DownloadState.Running && row.State != DownloadState.Probing) return;
        row.IsPauseRequested = false;
        row.Cts.Cancel();
    }

    // Scheduler support: rows eligible for automatic queue processing.
    // Paused only — Deliberately user-returned errors need a manual restart
    // (Resumed individually through Resume), mirroring the engine's rule
    // that failed queue processing ends in a restart decision, not a loop.
    public List<DownloadRow> PendingScheduleRows()
    {
        lock (_gate)
        {
            return [.. Rows.Where(r => r.State == DownloadState.Paused && !r.IsHeld && r.ScheduledStartUtc is null)];
        }
    }

    // Journal-resume qualification: a resumable run needs a journal that both
    // exists and parses; anything else fresh-probes (and a junk journal file is
    // removed so the fresh run rebuilds it cleanly instead of tripping over it).
    private static void PrepareResume(DownloadRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.Url)
            && Uri.TryCreate(row.Url, UriKind.Absolute, out var currentUri)
            && DownloadResolver.TryGitHubRawUri(currentUri, out var rawUri)
            && rawUri is not null)
        {
            var originalUrl = row.Url;
            // Backfill SourceUrl with the pre-conversion URL only when not already set.
            if (string.IsNullOrWhiteSpace(row.SourceUrl))
                row.SourceUrl = originalUrl;
            row.Url = rawUri.AbsoluteUri;
        }
        var path = row.JournalPath;
        var hasData = TryReadJournal(path) is not null;
        row.NeedsFreshProbe = !hasData;
        if (!hasData && File.Exists(path))
        {
            try { File.Delete(path); } catch { }
        }
    }

    public void EnqueueForSchedule()
    {
        foreach (var row in PendingScheduleRows())
        {
            PrepareResume(row);
            Enqueue(row, jumpFront: false);
        }
    }

    // Start one named queue: every paused/cancelled/errored row in the lane
    // re-enters the FIFO in list order. Already-queued rows keep their place.
    // Unlike ResumeQueue this does not jump each row to the front, so a
    // scheduler start preserves the visible file order. includeHeld is false
    // for automatic queue schedules; a manual Start Queue keeps it true.
    public List<DownloadRow> StartQueue(string queue, bool includeErrors = true, bool includeHeld = true)
    {
        var candidates = Rows
            .Where(r => string.Equals(r.Queue, queue, StringComparison.Ordinal)
                        && (includeHeld || !r.IsHeld)
                        && r.ScheduledStartUtc is null
                        && (r.State is DownloadState.Paused or DownloadState.Cancelled
                            || (includeErrors && r.State == DownloadState.Error)))
            .ToList();
        foreach (var row in candidates)
        {
            row.IsPauseRequested = false;
            PrepareResume(row);
            Enqueue(row, jumpFront: false);
        }
        // Return every row now owned by the running queue, including rows
        // that were already waiting/running and were started immediately.
        var tracked = new HashSet<DownloadRow>(candidates);
        foreach (var row in Rows)
        {
            if (string.Equals(row.Queue, queue, StringComparison.Ordinal)
                && row.ScheduledStartUtc is null
                && row.State is DownloadState.Running or DownloadState.Queued or DownloadState.Probing)
            {
                tracked.Add(row);
            }
        }
        // Deferred rows already sit in _queue and are counted as tracked, but
        // EnqueueDeferred intentionally never opened the limiter. Starting the
        // lane must pump them, otherwise a queue containing only deferred work
        // is marked active and then never runs.
        foreach (var row in Rows)
        {
            if (string.Equals(row.Queue, queue, StringComparison.OrdinalIgnoreCase) && row.IsDeferred && row.ScheduledStartUtc is null)
            {
                row.IsDeferred = false;
            }
        }
        Pump();
        return tracked.ToList();
    }

    // One automatic retry: the row must still be failed; the journal/queue
    // preparation is identical to a manual Resume, but the caller controls
    // the delay and attempt budget.
    public bool RetryRow(DownloadRow row)
    {
        if (row.State != DownloadState.Error) return false;
        row.IsPauseRequested = false;
        PrepareResume(row);
        Enqueue(row, jumpFront: false);
        return true;
    }

    // TASK 0.53 (Feature F12 / B6): Retry on a Stalled row. Runs through the
    // same Enqueue pipeline as a manual Resume, so the .aria2 partial file
    // and the row's captured job options / per-torrent overrides are honored.
    // Writes the deterministic audit line; RunGeneration increments at
    // submission time. The row never re-enters the auto-retry budget - a
    // Stalled row waits for the operator, matching the spec.
    public bool RetryStalledRow(DownloadRow row)
    {
        if (row.State != DownloadState.Stalled) return false;
        row.IsPauseRequested = false;
        row.ManualPause = false;
        if (row.StreamType == "torrent") row.RecoveryIntent = TorrentRecoveryIntent.Active;
        var timeoutSec = StallTimeoutFor(row);
        try { DownloadStore.Audit($"stall-retry: id={row.CycleId} infohash={row.TorrentInfoHash} timeoutSec={timeoutSec}"); }
        catch { /* best-effort */ }
        PrepareResume(row);
        Enqueue(row, jumpFront: true);
        return true;
    }

    // Quota day-roll / settings change: let the existing FIFO continue.
    public void PumpQueued() => Pump();

    private static void NoteReconnectAttempt(DownloadRow row, int n, int max, TimeSpan delay)
    {
        if (n <= 0)
        {
            row.ReconnectAttempt = 0;
            row.ReconnectMaxAttempts = 0;
            row.ReconnectNextRetryUtc = null;
            row.NotePhase(null);
        }
        else
        {
            row.ReconnectAttempt = n;
            row.ReconnectMaxAttempts = max;
            row.ReconnectNextRetryUtc = delay > TimeSpan.Zero ? DateTime.UtcNow + delay : null;
            row.NotePhase($"Reconnecting (attempt {n})...");
        }
    }

    // D-031 (TASK 0.36): re-register a row restored from the store as Queued into
    // the limiter's FIFO without pumping the limiter. Restored rows never
    // auto-start from this registration: deferred (Add Later) rows stay out of
    // Pump's reach exactly as they were persisted; an explicit lane start
    // (StartQueue) or row Resume clears the deferred marker and pumps normally.
    internal void RestoreQueuedRow(DownloadRow row)
    {
        lock (_gate)
        {
            if (!_queue.Contains(row)) _queue.Add(row);
        }
    }

    internal int QueuePositionOf(DownloadRow row)
    {
        if (row is null) return -1;
        lock (_gate)
        {
            if (row.State != DownloadState.Queued) return -1;
            var pos = 0;
            foreach (var item in _queue)
            {
                if (item.State != DownloadState.Queued) continue;
                pos++;
                if (ReferenceEquals(item, row)) return pos;
            }
            return -1;
        }
    }

    public void Resume(DownloadRow row)
    {
        // Deferred/queued row: "start now" — jump to the front of the lane
        // queue and open the limiter. An Enqueue early-return would swallow
        // this because the row already sits in _queue.
        if (row.State == DownloadState.Queued)
        {
            // An explicit resume is an explicit start: the deferred flag goes.
            var hadSchedule = row.ScheduledStartUtc is not null;
            row.ScheduledStartUtc = null;
            row.IsDeferred = false;
            lock (_gate)
            {
                if (_queue.Remove(row)) _queue.Insert(0, row);
                // Belt-and-braces: a Queued row restored by an older build is
                // not in the FIFO; an explicit resume must still start it.
                else if (!_queue.Contains(row)) _queue.Insert(0, row);
            }
            if (hadSchedule) _persist();
            Pump();
            return;
        }
        // TASK 0.53 (Feature F12 / B6): an explicit Resume on a Stalled row
        // is the Retry path (audited, jump-front), never a raw re-enqueue.
        if (row.State == DownloadState.Stalled)
        {
            RetryStalledRow(row);
            return;
        }
        if (row.State is not (DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error)) return;
        row.IsPauseRequested = false;
        // The user chose to resume, so this row is back under the scheduler's
        // reach; a manual-pause marker would keep the lane from draining.
        row.ManualPause = false;
        if (row.StreamType == "torrent") row.RecoveryIntent = TorrentRecoveryIntent.Active;
        // TASK 0.42 (Feature F1 / A1): an unclean engine exit (watchdog)
        // orphan-reattaches the row: the persisted gid is guaranteed dead, so
        // the stale-job adoption and the startup-recovery gate would only
        // reject the fresh submission with a misleading diagnostic. The
        // reattach flag lets the submission path re-create the job; the
        // unclean-exit latch still forces check-integrity=true on it.
        if (row.StreamType == "torrent" && ForceVerifyOnNextResume)
        {
            row.EngineRestartReattach = true;
        }
        PrepareResume(row);
        Enqueue(row, jumpFront: true);
    }

    // Named-queue lanes: a row's Queue string labels the lane it belongs to;
    // moving a row changes only the label (download state is untouched) and
    // every lane name a row ever used stays discoverable via KnownQueues.
    public void SetQueue(IEnumerable<DownloadRow> rows, string queue)
    {
        var key = QueueNames.NormalizeKey(queue);
        var moved = 0;
        foreach (var row in rows.ToList())
        {
            if (string.Equals(row.Queue, key, StringComparison.Ordinal)) continue;
            row.Queue = key;
            row.RaiseQueueChanged();
            moved++;
        }
        if (moved > 0) _persist();
    }

    // Queue-wide pause: running rows take the normal pause request (the run
    // loop converts them to Paused), queued rows leave the pump gate
    // immediately; scheduled rows keep their schedule across a queue pause
    // and finished lanes keep their terminal state untouched.
    public (int running, int queued) PauseQueue(string queue)
    {
        var parked = 0;
        var held = 0;
        foreach (var row in Rows.Where(r => r.Queue == queue).ToList())
        {
            if (row.State == DownloadState.Running)
            {
                Pause(row);
                parked++;
            }
            else if (row.State == DownloadState.Queued && row.ScheduledStartUtc is null)
            {
                lock (_gate) _queue.Remove(row);
                row.SetTerminated(DownloadState.Paused);
                held++;
            }
        }
        if (parked + held > 0) _persist();
        return (parked, held);
    }

    // Queue-wide resume: every paused (or cancelled/errored) row in the lane
    // re-enters the scheduler exactly like an individual Resume.
    public int ResumeQueue(string queue)
    {
        var resumed = 0;
        foreach (var row in Rows
            .Where(r => r.Queue == queue && r.State is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error && r.ScheduledStartUtc is null)
            .ToList())
        {
            Resume(row);
            resumed++;
        }
        return resumed;
    }

    public void RemoveAt(DownloadRow row, bool allowEmptyStore = false)
    {
        lock (_gate)
        {
            _queue.Remove(row);
            _rowLimiterLists.Remove(row);
        }
        if (row.State is DownloadState.Running or DownloadState.Probing)
        {
            // The active stream run still owns its work directory; ask it to
            // delete the directory when it settles instead of racing it now.
            row.DiscardStreamWorkOnFinish = true;
            if (row.State == DownloadState.Running)
            {
                row.SuppressPauseSound = true;
                Pause(row);
            }
            else
            {
                row.IsPauseRequested = false;
                row.Cts.Cancel();
            }
        }
        else
        {
            DiscardStreamWork(row);
        }
        Rows.Remove(row);
        if (allowEmptyStore && _persistAllowEmpty is not null) _persistAllowEmpty(true);
        else _persist();
    }

    // Redownload from scratch: drop the journal (and its byte state) so the
    // next run fresh-probes and rewrites the target file completely. Only
    // reaches a terminal row directly; a running row is cancelled first and
    // the queued/active machine must settle before a redownload re-enters.
    public void RedownloadRow(DownloadRow row)
    {
        if (row.State is DownloadState.Running or DownloadState.Probing)
        {
            row.IsPauseRequested = false;
            row.Cts.Cancel();
            return;
        }
        lock (_gate) _queue.Remove(row);
        try { if (File.Exists(row.JournalPath)) File.Delete(row.JournalPath); } catch { }
        DiscardStreamWork(row);
        row.DiscardStreamWorkOnFinish = false;
        row.ResetTiming();
        row.NeedsFreshProbe = true;
        row.ForceOverwrite = true;
        row.CycleId = Guid.NewGuid().ToString("N");
        Enqueue(row, jumpFront: true);
    }

    // Eager pre-transfer adoption: the File Info dialog started this row while
    // it was open and the operator confirmed the same URL/destination, so the
    // final dialog metadata is folded into the live row instead of re-adding it.
    public void AdoptEagerRow(DownloadRow row, string description, string category, string queue)
    {
        row.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (!string.IsNullOrWhiteSpace(category)) row.Category = category;
        row.Queue = QueueNames.NormalizeKey(queue);
        _persist();
    }

    // Task property edits: description from the Properties dialog; a URL edit
    // goes through RedownloadRow on the caller side (fresh probe from the new
    // address). Nothing engine-visible here beyond persistence.
    public void UpdateDescription(DownloadRow row, string? description)
    {
        row.Description = description;
        _persist();
    }

    public void SetCategory(DownloadRow row, string category)
    {
        var normalized = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
        row.Category = normalized;
        _persist();
    }

    public string RenameCompletedFile(DownloadRow row, string newFileName)
    {
        if (row.State != DownloadState.Completed
            || string.IsNullOrWhiteSpace(row.TargetPath)
            || !File.Exists(row.TargetPath))
        {
            throw new InvalidOperationException("Only completed downloads with an existing file on disk can be renamed.");
        }

        var oldPath = row.TargetPath;
        var dir = Path.GetDirectoryName(oldPath);
        if (string.IsNullOrEmpty(dir))
        {
            throw new InvalidOperationException("The file directory could not be determined.");
        }

        var validation = PropertiesDialog.ValidateRename(
            newFileName,
            row.FileNameText,
            name => File.Exists(Path.Combine(dir, name)));
        if (validation != PropertiesDialog.RenameError.None)
        {
            throw new InvalidOperationException(validation.ToString());
        }

        var trimmed = newFileName.Trim();
        if (string.Equals(trimmed, row.FileNameText, StringComparison.OrdinalIgnoreCase))
        {
            return row.TargetPath;
        }

        var newPath = Path.Combine(dir, trimmed);
        File.Move(oldPath, newPath);
        row.TargetPath = newPath;
        _persist();
        return newPath;
    }

    // Properties parity: description/login changes are persisted in place; an
    // address or target-path edit is applied before the caller restarts the row.
    // A changed target that already exists is made unique so a fresh rewrite
    // cannot clobber an unrelated file.
    public string UpdateProperties(DownloadRow row, string url, string? description,
        string targetPath, string? authUser, string? authPass, bool clearBrowserCapture)
    {
        var requested = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(requested);
        var fileName = Path.GetFileName(requested);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
            throw new ArgumentException("The save path must include a folder and file name.", nameof(targetPath));

        var applied = requested;
        if (!string.Equals(requested, row.TargetPath, StringComparison.OrdinalIgnoreCase))
        {
            applied = MakeTargetPathNamed(fileName, directory,
                Rows.Where(r => r != row).Select(r => r.TargetPath));
        }

        var effectiveUrl = NormalizeFtpUrl(url, ref authUser, ref authPass);
        row.Url = effectiveUrl.Trim();
        row.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        row.AuthUser = authUser?.Trim() ?? "";
        row.AuthPass = authPass ?? "";
        row.PreservedProtectedAuthPass = null;
        if (clearBrowserCapture)
        {
            row.BrowserCookies.Clear();
            row.Referrer = "";
            row.ParentUrl = "";
        }
        if (!string.Equals(applied, row.TargetPath, StringComparison.Ordinal))
            row.TargetPath = applied;
        _persist();
        return applied;
    }

    internal static string ExtractFileName(string urlText)
    {
        try
        {
            var path = new Uri(urlText).AbsolutePath;
            var name = Uri.UnescapeDataString(Path.GetFileName(path));
            return string.IsNullOrWhiteSpace(name) ? "download.bin" : name;
        }
        catch
        {
            return "download.bin";
        }
    }

    // FTP URLs may carry user:password@ in the authority. Move those
    // credentials into the row's auth fields and keep them out of the URL
    // that is persisted, logged, shown in Properties, and stored in history.
    private static string NormalizeFtpUrl(string urlText, ref string? authUser, ref string? authPass)
    {
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri)
            || !FtpProtocol.IsFtp(uri)
            || uri.UserInfo.Length == 0)
        {
            return urlText;
        }
        var (user, password) = FtpCredentials.SplitUserInfo(uri.UserInfo);
        if (string.IsNullOrWhiteSpace(authUser)) authUser = user;
        if (string.IsNullOrWhiteSpace(authPass)) authPass = password;
        return FtpProtocol.WithoutUserInfo(uri).ToString();
    }

    public static string MakeTargetPathNamed(string name, string directory, IEnumerable<string>? taken = null,
        bool forceUnique = false, bool allowExisting = false)
    {
        Directory.CreateDirectory(directory);
        bool Taken(string candidate) =>
            (taken?.Any(t => string.Equals(t, candidate, StringComparison.OrdinalIgnoreCase)) ?? false) ||
            (!allowExisting && (File.Exists(candidate) || Directory.Exists(candidate)));
        var candidate = Path.Combine(directory, name);
        if (!forceUnique && !Taken(candidate)) return candidate;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var n = 1;
        while (Taken(Path.Combine(directory, $"{stem} ({n}){ext}"))) n++;
        return Path.Combine(directory, $"{stem} ({n}){ext}");
    }
}




