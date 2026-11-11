using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReaDM.Core.Engine;
using ReaDM.Core.Models;

namespace ReaDM.Shell;

// Wires UI rows to real engine downloads: probe -> run -> pause/resume/cancel,
// with per-download crash journals under the configured temporary folder's journal subfolder and a
// downloads.json list persisted safely on every lifecycle change.
// Concurrency: new/resumed rows enter a FIFO queue; the pump starts journal
// runs while ActiveRuns < MaxConcurrentDownloads (fresh rows probe first while
// holding their slot). Manual smoke paths may bypass the gate deliberately.
public sealed class DownloadManager
{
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

    public DownloadManager(Func<AppSettings> settings, Action persist, Action<AppSettings>? saveSettings = null,
        Action<bool>? persistAllowEmpty = null)
    {
        _settings = settings;
        _persist = persist;
        _persistSettings = saveSettings;
        _persistAllowEmpty = persistAllowEmpty;
        Directory.CreateDirectory(JournalDir);
    }

    public HttpClient Http => _http;

    // Proxy profile set support: rows carry the profile name they were stamped
    // with; unknown/absent names fall back to the direct client. HTTP profiles
    // tunnel via CONNECT (or absolute-URI for plain http), SOCKS profiles use
    // the runtime's native socks scheme support in SocketsHttpHandler.
    private HttpClient ClientFor(DownloadRow row)
    {
        var settings = _settings();
        // "Use the Windows system proxy" (Options > Proxy/Socks) wins over every
        // profile: the runtime resolves PAC and WPAD exactly as the browsers do.
        if (settings.UseSystemProxy)
        {
            var systemKey = BuildClientCacheKey(row.AuthUser, row.AuthPass, row.Referrer,
                row.BrowserCookies, row.UserAgent);
            if (string.IsNullOrEmpty(systemKey)) return _http;
            return _profileClients.GetOrAdd("system|" + systemKey,
                _ => BuildClient(null, row.AuthUser, row.AuthPass, row.Referrer,
                    row.BrowserCookies, row.UserAgent, row.Url, useSystemProxy: true));
        }

        var name = ResolveProxyForScheme(settings, row.Url, row.ProxyProfileName);
        var referrer = row.Referrer;
        var cookies = row.BrowserCookies;
        var userAgent = row.UserAgent;
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(row.AuthUser)
            && string.IsNullOrWhiteSpace(referrer) && cookies.Count == 0
            && string.IsNullOrWhiteSpace(userAgent)) return _http;
        var profile = settings.ProxyProfiles.FirstOrDefault(p => p.Name == name);
        var key = BuildClientCacheKey(row.AuthUser, row.AuthPass, referrer, cookies, userAgent);
        if (string.IsNullOrWhiteSpace(name) || profile is null
            || profile.Port is <= 0 || string.IsNullOrWhiteSpace(profile.Address))
        {
            // No usable profile: build a credential/referrer/cookie-only client
            // when any of them is present.
            if (string.IsNullOrWhiteSpace(row.AuthUser) && string.IsNullOrWhiteSpace(referrer)
                && cookies.Count == 0 && string.IsNullOrWhiteSpace(userAgent)) return _http;
            return _profileClients.GetOrAdd("direct|" + key,
                _ => BuildClient(null, row.AuthUser, row.AuthPass, referrer, cookies, userAgent, row.Url));
        }
        // Credential/referrer/cookie changes rebuild the client: the key covers them.
        return _profileClients.GetOrAdd(name + "|" + key,
            _ => BuildClient(profile, row.AuthUser, row.AuthPass, referrer, cookies, userAgent, row.Url));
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
        string? userAgent = null, string? targetUrl = null, bool useSystemProxy = false)
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler());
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
        string? contentType = null, string? sourceUrl = null)
    {
        EnsureQuotaWindow(_settings());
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
        var stream = streamType?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl" or "torrent"
            ? streamType!.Trim().ToLowerInvariant() : "";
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
            var detected = ReaDM.Core.Organization.DownloadOrganizer.Categorize(
                fileName, contentType,
                isTorrentPayload: stream == "torrent",
                isTorrentDescriptor: isTorrentDescriptor);
            var wanted = categoryOverride?.Trim();
            if (!string.IsNullOrEmpty(wanted)
                && ReaDM.Core.Organization.DownloadOrganizer.Categories.Contains(wanted))
            {
                detected = wanted;
            }
            categoryName = detected;
            var root = string.IsNullOrWhiteSpace(settings.OrganizationRoot)
                ? ReaDM.Core.Organization.DownloadOrganizer.DefaultRoot()
                : settings.OrganizationRoot;
            if (string.IsNullOrEmpty(directory) || !settings.AllowCustomSaveLocations)
            {
                saveDir = ReaDM.Core.Organization.DownloadOrganizer.ResolveCategoryDirectory(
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
            var category = stream.Length > 0 && stream != "youtube" && stream != "torrent"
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
        var (resolvedUser, resolvedPass) = settings.ResolveLoginForUrl(effectiveUrl, authUser, authPass);
        var resumeTarget = stream == "torrent"
            && !forceUniqueName
            && File.Exists(Path.Combine(saveDir, fileName + ".aria2"))
            && File.Exists(Path.Combine(saveDir, fileName))
                ? Path.Combine(saveDir, fileName)
                : null;
        var row = new DownloadRow
        {
            Url = effectiveUrl,
            TargetPath = resumeTarget
                ?? MakeTargetPathNamed(fileName, saveDir, Rows.Select(r => r.TargetPath),
                    forceUniqueName, allowExistingTarget),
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
            BrowserCookies = browserCookies?.ToList() ?? new(),
            UserAgent = effectiveUserAgent,
            Queue = string.IsNullOrWhiteSpace(queue) ? "General" : queue.Trim(),
            StreamType = stream,
            DashVideoId = dashVideoId?.Trim() ?? "",
            DashAudioId = dashAudioId?.Trim() ?? "",
            DashTextId = dashTextId?.Trim() ?? "",
            AllowOverwrite = allowExistingTarget,
            TorrentPayloadIndex = payloadIndex,
            State = DownloadState.Probing
        };
        Rows.Add(row);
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
        string? contentType = null, string? sourceUrl = null)
    {
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl);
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
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(row.TargetPath)!);
            row.SetTerminated(DownloadState.Running);
            await System.Threading.Tasks.Task.Run(async () =>
            {
                const int bufferSize = 1024 * 1024;
                var total = source.Length;
                row.NoteProgress(0, Math.Max(total, 1));
                await using var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
                await using var output = new FileStream(row.TargetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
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
            row.NoteProgress(source.Length, Math.Max(source.Length, 1));
            row.SetTerminated(DownloadState.Completed);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(row.TargetPath)) File.Delete(row.TargetPath); } catch { }
            try { if (File.Exists(journal)) File.Delete(journal); } catch { }
            row.SetTerminated(DownloadState.Error, ex.Message);
        }
        finally
        {
            _persist();
        }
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
        string? contentType = null, string? sourceUrl = null)
    {
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl);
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
        string? contentType = null, string? sourceUrl = null)
    {
        var row = AddPendingRow(urlText, directory, connections, description, categoryOverride, fileNameOverride,
            authUser, authPass, queue, referrer, streamType, dashVideoId, dashAudioId, dashTextId,
            browserCookies, userAgent, forceUniqueName, allowExistingTarget, payloadIndex,
            contentType, sourceUrl);
        row.NeedsFreshProbe = true;
        row.IsHeld = true;
        row.SetTerminated(DownloadState.Paused);
        _persist();
        return Task.FromResult(row);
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

    public void EnqueueDeferred(DownloadRow row)
    {
        row.IsHeld = false;
        // "Add Later" parks the row in the lane queue without ever opening the
        // limiter, so it must also be immune to the periodic PumpQueued tick.
        row.IsDeferred = true;
        lock (_gate)
        {
            if (_queue.Contains(row)) return;
            _queue.Add(row);
        }
        row.SetTerminated(DownloadState.Queued);
        _persist();
    }

    public void Enqueue(DownloadRow row, bool jumpFront = false)
    {
        // Any explicit start path ends the unconfirmed-batch hold. Automatic
        // scheduling filters held rows out before it calls Enqueue. An explicit
        // enqueue is also an explicit start, so the deferred flag goes away.
        row.IsHeld = false;
        row.IsDeferred = false;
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
                var next = _queue.FindIndex(r => !r.IsDeferred);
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
            var file = new FileInfo(row.TargetPath);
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
            if (File.Exists(row.TargetPath)) File.Delete(row.TargetPath);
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
        if (row.StreamType is "hls" or "dash" or "torrent")
        {
            await RunStreamRowAsync(row);
            return;
        }
        var isYouTube = row.StreamType is "youtube" or "ytdl" || IsYouTubeWatchUrl(row.Url) || IsYouTubeWatchUrl(row.Referrer);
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
        if (isFtp && !string.IsNullOrWhiteSpace(row.ProxyProfileName))
        {
            // Refuse rather than silently bypassing a proxy the operator chose.
            row.SetTerminated(DownloadState.Error, "FTP through a proxy is not supported yet.");
            _persist();
            return;
        }
        DownloadJournalData probe;
        try
        {
            probe = await SegmentedDownloader.ProbeAsync(ClientFor(row), rowUri,
                isFtp ? FtpProtocol.CredentialsFor(rowUri, row.AuthUser, row.AuthPass) : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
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

                var textDownloader = new TextTrackDownloader(ClientFor(row), ResolveLimiter(_settings()));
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

                var textDownloader = new TextTrackDownloader(ClientFor(row), ResolveLimiter(_settings()));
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
                var dashPlan = await DashDownloader.PrepareAsync(ClientFor(row), new Uri(row.Url),
                    string.IsNullOrWhiteSpace(row.DashVideoId) ? null : row.DashVideoId,
                    string.IsNullOrWhiteSpace(row.DashAudioId) ? null : row.DashAudioId, token);
                if (row.RunGeneration != generation) return;
                EnsureTargetExtension(row, DashDownloader.ContainerExtension);
                row.NoteProgress(0, dashPlan.TotalBytes);
                row.SetTerminated(DownloadState.Running);
                _persist();

                var dashDownloader = new DashDownloader(ClientFor(row), row.Connections, ResolveLimiter(_settings()));
                var draft = await dashDownloader.RunAsync(dashPlan, row.TargetPath,
                    (done, total) => row.NoteProgress(done, total), work, token);
                if (row.RunGeneration != generation) return;
                row.NoteProgress(draft, draft);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
                return;
            }

            var plan = await HlsDownloader.PrepareAsync(ClientFor(row), new Uri(row.Url),
                string.IsNullOrWhiteSpace(row.DashAudioId) ? null : row.DashAudioId, token);
            if (row.RunGeneration != generation) return;
            EnsureTargetExtension(row, HlsDownloader.ContainerExtension(plan.Media, plan.Audio is not null,
                preferMp4: !_settings().MediaPanelAllowTs));
            row.NoteProgress(0, plan.TotalBytes);
            row.SetTerminated(DownloadState.Running);
            _persist();

            var downloader = new HlsDownloader(ClientFor(row), row.Connections, ResolveLimiter(_settings()));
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
    private async Task RunTorrentRowAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        _persist();

        var aria2cPath = ResolveAria2cPath();
        if (!File.Exists(aria2cPath))
        {
            row.SetTerminated(DownloadState.Error, "aria2c.exe is required for torrent downloads.");
            _persist();
            return;
        }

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
            var forceOverwrite = false;
            if (File.Exists(row.TargetPath) && !File.Exists(row.TargetPath + ".aria2"))
            {
                if (row.ForceOverwrite)
                {
                    // The operator explicitly chose to replace this file; let
                    // aria2 overwrite it (it is not a silent action).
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

            // The row's byte counters are initialised from the torrent's own
            // declared payload size - never from the descriptor's size. The
            // completion dialog and the list both read the row, so they now
            // agree with the progress window.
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

            var result = await BitTorrentDownloader.RunAsync(
                aria2cPath, row.Url, dir, fileName,
                (done, total) => row.NoteProgress(done, total), token,
                payloadIndex: index, expectedPayloadSize: expectedPayloadSize,
                allowOverwrite: forceOverwrite);
            if (row.RunGeneration != generation) return;
            if (result.Completed)
            {
                row.NoteProgress(result.WrittenBytes, result.WrittenBytes);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            else if (result.Error == "Cancelled.")
            {
                row.SetTerminated(DownloadState.Cancelled);
            }
            else if (result.ExitCode == 13 && File.Exists(row.TargetPath))
            {
                // The payload target exists and aria2 refused it (exit 13).
                // If another live row owns the same path, say so instead of
                // leaving the user with a bare exit code.
                var owner = Rows.FirstOrDefault(other => !ReferenceEquals(other, row)
                    && string.Equals(other.TargetPath, row.TargetPath, StringComparison.OrdinalIgnoreCase));
                var ownerClause = owner is null
                    ? ""
                    : $" Another entry in this list already targets that path ({owner.State}).";
                row.SetTerminated(DownloadState.Error, (result.Error ?? "aria2c failed") + ownerClause);
            }
            else
            {
                row.SetTerminated(DownloadState.Error, result.Error ?? "aria2c failed");
            }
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

    private static bool IsYouTubeWatchUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        if (host == "youtu.be") return true;
        if (host.EndsWith("youtube.com"))
        {
            var path = uri.AbsolutePath.ToLowerInvariant();
            return path.StartsWith("/watch") || path.StartsWith("/shorts") || path.StartsWith("/live");
        }
        return false;
    }

    private static bool IsYouTubeUrl(string url) => IsYouTubeWatchUrl(url);

    // Caption rows carry the player's timedtext URL (or a googlevideo timedtext
    // manifest) instead of a media file. That URL returns an empty body when
    // fetched directly, so these rows are fetched through yt-dlp. A plain
    // <track> URL on a YouTube page is an ordinary file and is left alone.
    private static string ResolveAria2cPath()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var path = Path.Combine(appDir, "aria2c.exe");
        if (File.Exists(path)) return path;
        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "ReaDM", "app", "aria2c.exe");
        if (File.Exists(localApp)) return localApp;
        if (File.Exists(@"C:\REA\ReaDM\publish_out\aria2c.exe")) return @"C:\REA\ReaDM\publish_out\aria2c.exe";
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
            "Programs", "ReaDM", "app", "yt-dlp.exe");
        if (File.Exists(localApp)) return localApp;
        if (File.Exists(@"C:\REA\ReaDM\publish_out\yt-dlp.exe")) return @"C:\REA\ReaDM\publish_out\yt-dlp.exe";
        return path;
    }

    private static string ResolveFfmpegDir()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        if (File.Exists(Path.Combine(appDir, "ffmpeg.exe"))) return appDir;
        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "ReaDM", "app");
        if (File.Exists(Path.Combine(localApp, "ffmpeg.exe"))) return localApp;
        if (File.Exists(@"C:\REA\ReaDM\publish_out\ffmpeg.exe")) return @"C:\REA\ReaDM\publish_out";
        return appDir;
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
    private static string? WriteNetscapeCookieFile(IReadOnlyList<BrowserCookie> cookies)
    {
        if (cookies.Count == 0) return null;
        var path = Path.Combine(Path.GetTempPath(), $"readm-cookies-{Guid.NewGuid():N}.txt");
        try
        {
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
            try { File.Delete(path); } catch { }
            return null;
        }

        static string Clean(string value) =>
            value.Replace("\t", " ").Replace("\r", "").Replace("\n", "");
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

            var downloadUrl = IsYouTubeUrl(row.Url) ? row.Url : (IsYouTubeUrl(row.Referrer) ? row.Referrer : row.Url);
            cookieFile = WriteNetscapeCookieFile(row.BrowserCookies);

            var jsRuntimeArg = ResolveJsRuntimeArg();

            async Task<(int ExitCode, string Error)> RunAttemptAsync(bool useCookies)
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
                    psi.ArgumentList.Add("bv*+ba/b");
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
                psi.ArgumentList.Add(downloadUrl);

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
                row.NotePhase(null);
                process.OutputDataReceived += (_, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data)) return;
                    var data = e.Data;
                    if (data.Contains("[Merger]") || data.Contains("[ExtractAudio]"))
                    {
                        row.NotePhase("Merging streams...");
                    }
                    if (data.StartsWith("[download] Destination: ", StringComparison.Ordinal))
                    {
                        carriedBytes += streamBytes;
                        streamBytes = 0;
                        streamIndex++;
                        row.NotePhase(isAudioOnly
                            ? "Downloading audio"
                            : streamIndex == 1 ? "Downloading video (1/2)"
                            : streamIndex == 2 ? "Downloading audio (2/2)"
                            : $"Downloading stream {streamIndex}");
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
                            row.NoteProgress(carriedBytes + streamBytes, carriedBytes + streamTotal, estimate: true);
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
            // Retry once anonymously before surfacing the failure.
            if (attempt.ExitCode != 0 && cookieFile is not null
                && (attempt.Error.Contains("cookies are no longer valid", StringComparison.OrdinalIgnoreCase)
                    || attempt.Error.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase)))
            {
                attempt = await RunAttemptAsync(useCookies: false);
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
                    ? attempt.Error.Split('\n').LastOrDefault()?.Trim()
                    : $"Exit code {attempt.ExitCode}";
                row.SetTerminated(DownloadState.Error, errMsg ?? "YouTube download failed");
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
            tempDir = Path.Combine(Path.GetTempPath(), "readm-yt-sub-" + Guid.NewGuid().ToString("N"));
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
                row.SetTerminated(DownloadState.Error, errMsg ?? "YouTube subtitle download failed");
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
            File.Copy(produced, part, true);
            File.Move(part, row.TargetPath, true);
            var length = new FileInfo(row.TargetPath).Length;
            if (length == 0)
            {
                try { File.Delete(row.TargetPath); } catch { }
                row.SetTerminated(DownloadState.Error, "YouTube returned an empty subtitle file.");
                return;
            }
            row.NoteProgress(length, length);
            row.SetTerminated(DownloadState.Completed);
            RegisterQuotaBytes(row);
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

    private async Task RunStreamingDownloadAsync(DownloadRow row)
    {
        var generation = ++row.RunGeneration;
        row.TouchLastAttempt();
        row.SetTerminated(DownloadState.Running);
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;
        _persist();

        try
        {
            var dir = Path.GetDirectoryName(row.TargetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using var request = new HttpRequestMessage(HttpMethod.Get, row.Url);
            using var response = await ClientFor(row).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? 0;
            row.NoteProgress(0, totalBytes);

            await using var contentStream = await response.Content.ReadAsStreamAsync(token);
            await using var fileStream = FileAccessRetry.Open(row.TargetPath, FileMode.Create,
                FileAccess.Write, FileShare.ReadWrite, 64 << 10, FileOptions.Asynchronous, token);

            var buffer = new byte[64 << 10];
            long totalRead = 0;
            int read;
            while ((read = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), token)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), token);
                totalRead += read;
                row.NoteProgress(totalRead, totalBytes > 0 ? totalBytes : totalRead);
            }

            if (row.RunGeneration != generation) return;

            if (totalRead > 0)
            {
                row.NoteProgress(totalRead, totalRead);
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            else
            {
                row.SetTerminated(DownloadState.Error, "Empty response");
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
            _persist();
        }
    }

    private void EnsureTargetExtension(DownloadRow row, string extension)
    {
        var current = Path.GetExtension(row.TargetPath);
        if (string.Equals(current, extension, StringComparison.OrdinalIgnoreCase)) return;
        var directory = Path.GetDirectoryName(row.TargetPath) ?? "";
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
        if (FtpProtocol.IsFtp(dataUri) && !string.IsNullOrWhiteSpace(row.ProxyProfileName))
        {
            row.SetTerminated(DownloadState.Error, "FTP through a proxy is not supported yet.");
            _persist();
            return;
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
        var options = new SegmentedDownloaderOptions
        {
            ConnectionCount = EffectiveConnections(row),
            RateLimiter = ResolveLimiter(_settings()),
            RateLimiters = RowLimiters(row)
        };
        var downloader = FtpProtocol.IsFtp(dataUri)
            ? new SegmentedDownloader(
                FtpProtocol.CreateRangeSource(dataUri,
                    FtpProtocol.CredentialsFor(dataUri, row.AuthUser, row.AuthPass)),
                data, row.JournalPath, options)
            : new SegmentedDownloader(ClientFor(row), data, row.JournalPath, options);
        downloader.Progress += p => row.NoteProgress(p.DownloadedBytes, p.TotalBytes);
        row.ActiveDownloader = downloader;
        row.Cts = new CancellationTokenSource();
        var token = row.Cts.Token;

        try
        {
            var result = await downloader.RunAsync(row.TargetPath, token);
            if (row.RunGeneration != generation) return;
            if (result.Completed)
            {
                row.SetTerminated(DownloadState.Completed);
                RegisterQuotaBytes(row);
            }
            else if (token.IsCancellationRequested)
            {
                row.SetTerminated(row.IsPauseRequested ? DownloadState.Paused : DownloadState.Cancelled);
            }
            else
            {
                row.SetTerminated(DownloadState.Error, result.Error ?? "incomplete");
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

    // Per-download cap for this row, created per run; the global aggregate cap
    // (if any) still applies on top of it. Null = the row stays Unlimited.
    private static IReadOnlyList<RateLimiter>? RowLimiters(DownloadRow row)
    {
        if (row.SpeedLimitKbPerSec is not > 0) return null;
        return new List<RateLimiter> { new RateLimiter((long)row.SpeedLimitKbPerSec.Value * 1024L) };
    }

    public void Pause(DownloadRow row) => Pause(row, userInitiated: true);

    // userInitiated=false marks the pause as synthetic (quota limiter, or a
    // pause used to settle a row before an overwrite/delete). The scheduler
    // resumes synthetic pauses when the window rolls over; a user-initiated
    // pause stays out of the lane's reach for good.
    public void Pause(DownloadRow row, bool userInitiated)
    {
        if (row.State != DownloadState.Running) return;
        row.IsPauseRequested = true;
        row.ManualPause = userInitiated;
        row.Cts.Cancel();
    }

    public void Cancel(DownloadRow row)
    {
        if (row.State == DownloadState.Queued)
        {
            lock (_gate) _queue.Remove(row);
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
            return [.. Rows.Where(r => r.State == DownloadState.Paused && !r.IsHeld)];
        }
    }

    // Journal-resume qualification: a resumable run needs a journal that both
    // exists and parses; anything else fresh-probes (and a junk journal file is
    // removed so the fresh run rebuilds it cleanly instead of tripping over it).
    private static void PrepareResume(DownloadRow row)
    {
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
            if (string.Equals(row.Queue, queue, StringComparison.OrdinalIgnoreCase) && row.IsDeferred)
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

    // Quota day-roll / settings change: let the existing FIFO continue.
    public void PumpQueued() => Pump();

    public void Resume(DownloadRow row)
    {
        // Deferred/queued row: "start now" — jump to the front of the lane
        // queue and open the limiter. An Enqueue early-return would swallow
        // this because the row already sits in _queue.
        if (row.State == DownloadState.Queued)
        {
            // An explicit resume is an explicit start: the deferred flag goes.
            row.IsDeferred = false;
            lock (_gate)
            {
                if (_queue.Remove(row)) _queue.Insert(0, row);
            }
            Pump();
            return;
        }
        if (row.State is not (DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error)) return;
        row.IsPauseRequested = false;
        // The user chose to resume, so this row is back under the scheduler's
        // reach; a manual-pause marker would keep the lane from draining.
        row.ManualPause = false;
        PrepareResume(row);
        Enqueue(row, jumpFront: true);
    }

    // Named-queue lanes: a row's Queue string labels the lane it belongs to;
    // moving a row changes only the label (download state is untouched) and
    // every lane name a row ever used stays discoverable via KnownQueues.
    public void SetQueue(IEnumerable<DownloadRow> rows, string queue)
    {
        var moved = 0;
        foreach (var row in rows.ToList())
        {
            if (string.Equals(row.Queue, queue, StringComparison.Ordinal)) continue;
            row.Queue = queue;
            row.RaiseQueueChanged();
            moved++;
        }
        if (moved > 0) _persist();
    }

    // Queue-wide pause: running rows take the normal pause request (the run
    // loop converts them to Paused), queued rows leave the pump gate
    // immediately; finished lanes keep their terminal state untouched.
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
            else if (row.State == DownloadState.Queued)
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
            .Where(r => r.Queue == queue && r.State is DownloadState.Paused or DownloadState.Cancelled or DownloadState.Error)
            .ToList())
        {
            Resume(row);
            resumed++;
        }
        return resumed;
    }

    public void RemoveAt(DownloadRow row, bool allowEmptyStore = false)
    {
        lock (_gate) _queue.Remove(row);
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
        Enqueue(row, jumpFront: true);
    }

    // Eager pre-transfer adoption: the File Info dialog started this row while
    // it was open and the operator confirmed the same URL/destination, so the
    // final dialog metadata is folded into the live row instead of re-adding it.
    public void AdoptEagerRow(DownloadRow row, string description, string category, string queue)
    {
        row.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (!string.IsNullOrWhiteSpace(category)) row.Category = category;
        row.Queue = string.IsNullOrWhiteSpace(queue) ? "General" : queue.Trim();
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

    private static string MakeTargetPathNamed(string name, string directory, IEnumerable<string>? taken = null,
        bool forceUnique = false, bool allowExisting = false)
    {
        Directory.CreateDirectory(directory);
        bool Taken(string candidate) =>
            (taken?.Any(t => string.Equals(t, candidate, StringComparison.OrdinalIgnoreCase)) ?? false) ||
            (!allowExisting && File.Exists(candidate));
        var candidate = Path.Combine(directory, name);
        if (!forceUnique && !Taken(candidate)) return candidate;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var n = 1;
        while (Taken(Path.Combine(directory, $"{stem} ({n}){ext}"))) n++;
        return Path.Combine(directory, $"{stem} ({n}){ext}");
    }
}
