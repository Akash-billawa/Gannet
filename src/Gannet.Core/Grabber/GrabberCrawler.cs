using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Gannet.Core.Engine;

namespace Gannet.Core.Grabber;

/// <summary>
/// UI-neutral Site Grabber crawler. It explores HTTP(S) pages breadth first,
/// honours the two independent level counters from the wizard (current site and
/// other sites), collects HTTP(S)/FTP file candidates, probes their size and
/// type, and maps each result to a relative local path. Payloads are never
/// written here: checked results are handed to the normal DownloadManager by
/// the Shell. An ftp:// start URL is a read-only directory listing: one listing
/// becomes one page plus its file entries, and directories are never followed.
/// </summary>
public sealed class GrabberCrawler
{
    public const string UserAgent = "Gannet-Grabber/0.1";

    private const int MaxHtmlBytes = 4 * 1024 * 1024;
    private const int MaxRobotsBytes = 512 * 1024;
    private const int MaxIssues = 200;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private static readonly HashSet<string> PageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".shtml", ".shtm", ".stm", ".xhtml", ".xht",
        ".php", ".php3", ".php4", ".php5", ".phtml",
        ".asp", ".aspx", ".axd", ".jsp", ".jspx", ".do", ".action",
        ".cgi", ".pl", ".cfm", ".cfml", ".md"
    };

    private readonly HttpClient? _client;
    private readonly Action<string>? _log;
    private readonly FtpProxySettings? _ftpProxy;

    /// <summary>
    /// Creates a crawler. Pass a client to reuse a proxy/auth configuration;
    /// otherwise each crawl creates its own client from the project credentials.
    /// FTP listings use <paramref name="ftpProxy"/> because they are raw FTP
    /// connections, not HttpClient requests.
    /// </summary>
    public GrabberCrawler(HttpClient? client = null, Action<string>? log = null,
        FtpProxySettings? ftpProxy = null)
    {
        _client = client;
        _log = log;
        _ftpProxy = ftpProxy;
    }

    /// <summary>Applies the documented "http is assumed" rule to a wizard input.</summary>
    public static string NormalizeStartUrl(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Start page is empty.", nameof(input));
        }

        var text = input.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https" or "ftp"))
        {
            throw new ArgumentException(
                "Start page must be an http, https or ftp URL.", nameof(input));
        }
        return uri.AbsoluteUri;
    }

    /// <summary>Builds the crawler's default client with the same protocol policy as downloads.</summary>
    public static HttpClient CreateClient(string? userName = null, string? password = null)
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler
        {
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            AutomaticDecompression = DecompressionMethods.None
        });
        if (!string.IsNullOrWhiteSpace(userName))
        {
            handler.Credentials = new NetworkCredential(userName, password ?? "");
        }

        var client = HttpProtocol.Configure(new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        });
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8");
        return client;
    }

    public async Task<GrabberCrawlResult> CrawlAsync(GrabberProject project,
        IProgress<GrabberProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var start = new Uri(NormalizeStartUrl(project.StartUrl));

        if (FtpProtocol.IsFtp(start))
        {
            return await FtpListingCrawl.RunAsync(this, project, start, progress, cancellationToken)
                .ConfigureAwait(false);
        }

        var owned = _client is null
            ? CreateClient(project.LoginUser, project.LoginPassword)
            : null;
        try
        {
            var state = new CrawlState(project, _client ?? owned!, start, progress, _log);
            return await state.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>Shared file-name mask test used by both crawl paths.</summary>
    internal static bool FileMaskMatches(string pattern, Uri start, string startFileName,
        string fileName, string url)
    {
        var expanded = ExpandStartPage(pattern, start, startFileName);
        return Wildcard.IsMatch(expanded, fileName) || Wildcard.IsMatch(expanded, url);
    }

    /// <summary>Project include/exclude masks for download candidates.</summary>
    internal static bool MatchesFileMasks(GrabberProject project, Uri start, string[] include,
        string[] exclude, string fileName, string url)
    {
        var startFileName = FileNameFor(start);
        if (include.Length > 0
            && !include.Any(pattern => FileMaskMatches(pattern, start, startFileName, fileName, url)))
        {
            return false;
        }
        return !exclude.Any(pattern => FileMaskMatches(pattern, start, startFileName, fileName, url));
    }

    /// <summary>Project include/exclude masks applied to the whole URL.</summary>
    internal static bool MatchesUrlMasks(string[] include, string[] exclude, string url)
    {
        if (include.Length > 0 && !include.Any(pattern => Wildcard.IsMatch(pattern, url))) return false;
        return !exclude.Any(pattern => Wildcard.IsMatch(pattern, url));
    }

    /// <summary>Project min/max file size range, null = unknown and always kept.</summary>
    /// <summary>File name of the last path segment of a URL.</summary>
    internal static string FileNameFor(Uri uri)
    {
        var path = uri.AbsolutePath;
        var name = path[(path.LastIndexOf('/') + 1)..];
        name = Uri.UnescapeDataString(name);
        return string.IsNullOrWhiteSpace(name) ? "index.html" : name;
    }

    internal static bool MatchesSizeRange(GrabberProject project, long? size)
    {
        if (size is null) return true;
        if (project.MinFileSize > 0 && size < project.MinFileSize) return false;
        if (project.MaxFileSize > 0 && size > project.MaxFileSize) return false;
        return true;
    }

    internal static string ExpandStartPage(string pattern, Uri start, string startFileName)
    {
        if (!pattern.Contains("<start page>", StringComparison.OrdinalIgnoreCase)) return pattern;
        var replacement = pattern.Contains('/') ? start.AbsoluteUri : startFileName;
        return pattern.Replace("<start page>", replacement, StringComparison.OrdinalIgnoreCase);
    }

    internal static string MakeUniquePath(string relative, HashSet<string> used)
    {
        if (used.Add(relative)) return relative;

        var directory = Path.GetDirectoryName(relative) ?? "";
        var fileName = Path.GetFileName(relative);
        var unique = GrabberPaths.MakeUniqueFileName(fileName, candidate =>
        {
            var path = directory.Length == 0 ? candidate : Path.Combine(directory, candidate);
            return used.Contains(path);
        });
        var full = directory.Length == 0 ? unique : Path.Combine(directory, unique);
        used.Add(full);
        return full;
    }

    /// <summary>Assigns collision-free local paths to every file and page.</summary>
    internal static void AssignLocalPaths(GrabberCrawlResult result, GrabberProject project)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in result.Files)
        {
            var relative = GrabberPaths.BuildRelativePath(file.Url, project.UseRelativeSubfolders,
                file.IsPage, file.IsPage ? null : file.FileName);
            file.LocalPath = MakeUniquePath(relative, used);
        }

        foreach (var page in result.Pages)
        {
            var match = result.Files.FirstOrDefault(file => file.IsPage && file.Url == page.Url);
            if (match is not null && match.LocalPath.Length > 0)
            {
                page.LocalPath = match.LocalPath;
                continue;
            }
            var relative = GrabberPaths.BuildRelativePath(page.Url, project.UseRelativeSubfolders, true);
            page.LocalPath = MakeUniquePath(relative, used);
        }
    }

    private sealed class CrawlState
    {
        private readonly GrabberProject _project;
        private readonly HttpClient _client;
        private readonly Uri _start;
        private readonly IProgress<GrabberProgress>? _progress;
        private readonly Action<string>? _log;
        private readonly GrabberCrawlResult _result = new();
        private readonly SemaphoreSlim _requestGate;
        private readonly Dictionary<string, HostGate> _hostGates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Task<RobotsRules?>> _robots = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _robotsLock = new();
        private readonly object _issueLock = new();
        private readonly HashSet<string> _issueUrls = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _queuedPages = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _fileUrls = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pendingKeys = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _nameSizeSeen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<GrabberFile> _pendingFiles = new();
        private readonly string[] _pageInclude;
        private readonly string[] _pageExclude;
        private readonly string[] _fileInclude;
        private readonly string[] _fileExclude;
        private readonly string[] _urlInclude;
        private readonly string[] _urlExclude;
        private readonly string _startHost;
        private readonly string _siteBase;
        private readonly bool _hideDuplicates;
        private readonly int _maxPages;
        private readonly int _maxFiles;
        private readonly int _currentLevels;
        private readonly int _otherLevels;
        private readonly int _requestDelayMs;

        private int _pagesAttempted;
        private bool _truncated;

        public CrawlState(GrabberProject project, HttpClient client, Uri start,
            IProgress<GrabberProgress>? progress, Action<string>? log)
        {
            _project = project;
            _client = client;
            _start = start;
            _progress = progress;
            _log = log;
            _startHost = start.Host;
            _siteBase = MainDomain(start.Host);
            _maxPages = Math.Max(1, project.MaxPages);
            _maxFiles = Math.Max(1, project.MaxFiles);
            _currentLevels = Math.Max(0, project.CurrentSiteLevels);
            _otherLevels = Math.Max(0, project.OtherSiteLevels);
            _requestDelayMs = Math.Clamp(project.RequestDelayMs, 0, 10_000);
            _hideDuplicates = project.HideDuplicates && !project.UseRelativeSubfolders;
            _requestGate = new SemaphoreSlim(Math.Clamp(project.MaxConcurrentRequests, 1, 16));
            _pageInclude = Expand(project.PageInclude);
            _pageExclude = Expand(project.PageExclude);
            _fileInclude = Expand(project.FileInclude);
            _fileExclude = Expand(project.FileExclude);
            _urlInclude = Expand(project.DownloadUrlInclude);
            _urlExclude = Expand(project.DownloadUrlExclude);
            _result.StartUrl = start.AbsoluteUri;
        }

        public async Task<GrabberCrawlResult> RunAsync(CancellationToken token)
        {
            var queue = new Queue<PageWork>();
            EnqueuePage(queue, new PageWork(_start, "", 0, 0, false));

            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                if (_pagesAttempted >= _maxPages)
                {
                    _truncated = true;
                    break;
                }

                var work = queue.Dequeue();
                _pagesAttempted++;
                await FetchPageAsync(work, queue, token).ConfigureAwait(false);
            }

            await ProbePendingFilesAsync(token).ConfigureAwait(false);
            AssignLocalPaths();
            _result.Truncated = _truncated;
            return _result;
        }

        private bool EnqueuePage(Queue<PageWork> queue, PageWork work)
        {
            var key = Key(work.Url);
            if (!_queuedPages.Add(key)) return false;
            _pendingKeys.Remove(key);
            _pendingFiles.RemoveAll(file => Key(new Uri(file.Url)) == key);
            queue.Enqueue(work with { Url = new Uri(key) });
            return true;
        }

        private async Task FetchPageAsync(PageWork work, Queue<PageWork> queue, CancellationToken token)
        {
            using var response = await SendAsync(HttpMethod.Get, work.Url, work.ParentUrl, token)
                .ConfigureAwait(false);
            if (response is null) return;

            if (!response.IsSuccessStatusCode)
            {
                AddIssue(work.Url, StatusText(response));
                return;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            var disposition = response.Content.Headers.ContentDisposition;
            var attachment = disposition is not null
                && disposition.DispositionType.Equals("attachment", StringComparison.OrdinalIgnoreCase);

            if (attachment
                || (!IsHtmlMediaType(mediaType)
                    && mediaType.Length > 0
                    && !IsTextMediaType(mediaType)))
            {
                AddFileFromResponse(response, work, "", isPage: false);
                Report(work.Url);
                return;
            }

            var html = await ReadHtmlBodyAsync(response, IsHtmlMediaType(mediaType), token)
                .ConfigureAwait(false);
            if (html is null)
            {
                AddFileFromResponse(response, work, "", isPage: false);
                Report(work.Url);
                return;
            }

            var links = HtmlLinkExtractor.Extract(html, work.Url);
            var pageUri = response.RequestMessage?.RequestUri ?? work.Url;
            var pageKey = Key(pageUri);
            // A redirect can land on a URL that was also queued or pending.
            _queuedPages.Add(pageKey);
            _pendingKeys.Remove(pageKey);
            _pendingFiles.RemoveAll(file => Key(new Uri(file.Url)) == pageKey);

            _result.Pages.Add(new GrabberPage
            {
                Url = pageKey,
                ParentUrl = work.ParentUrl,
                Depth = work.IsExternal ? work.ExternalDepth : work.CurrentDepth,
                IsExternal = work.IsExternal,
                Title = links.Title,
                LinkCount = links.Links.Count
            });

            var pageFileName = FileNameFor(pageUri);
            if (_project.ConvertLinksForOffline || MatchesFileFilters(pageFileName, pageKey))
            {
                TryAddFileCandidate(new GrabberFile
                {
                    Url = pageKey,
                    FileName = pageFileName,
                    Referrer = work.ParentUrl,
                    Size = response.Content.Headers.ContentLength,
                    ContentType = mediaType,
                    LastModified = response.Content.Headers.LastModified?.ToString("R") ?? "",
                    ETag = response.Headers.ETag?.Tag.Trim('"') ?? "",
                    IsPage = true
                }, isPage: true);
            }

            foreach (var link in links.Links)
            {
                token.ThrowIfCancellationRequested();
                if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var uri)) continue;

                if (uri.Scheme == "ftp")
                {
                    TryAddFileCandidate(new GrabberFile
                    {
                        Url = Key(uri),
                        FileName = FileNameFor(uri),
                        Referrer = pageKey,
                        Description = link.Text
                    }, isPage: false);
                    continue;
                }
                if (uri.Scheme is not ("http" or "https")) continue;

                if (IsPageLike(uri, link.IsDownload))
                {
                    if (TryBuildPageWork(uri, work, out var child))
                    {
                        EnqueuePage(queue, child);
                    }
                    else
                    {
                        AddPendingFile(uri, pageKey, link.Text);
                    }
                    continue;
                }

                AddPendingFile(uri, pageKey, link.Text);
            }

            Report(new Uri(pageKey));
        }

        private bool TryBuildPageWork(Uri uri, PageWork parent, out PageWork child)
        {
            child = default;
            if (uri.Scheme is not ("http" or "https")) return false;

            if (!IsCurrentSite(uri))
            {
                if (_otherLevels <= 0) return false;
                var externalDepth = parent.IsExternal ? parent.ExternalDepth + 1 : 0;
                if (externalDepth >= _otherLevels) return false;
                if (!MatchesPageFilters(uri)) return false;

                child = new PageWork(uri, parent.Url.AbsoluteUri, parent.CurrentDepth,
                    externalDepth, true);
                return true;
            }

            var depth = parent.CurrentDepth + 1;
            if (depth > _currentLevels) return false;
            if (_project.DontExploreParents && !IsUnderStartDirectory(uri)) return false;
            if (!MatchesPageFilters(uri)) return false;

            child = new PageWork(uri, parent.Url.AbsoluteUri, depth, parent.ExternalDepth, false);
            return true;
        }

        private static bool IsPageLike(Uri uri, bool isDownload)
        {
            if (isDownload) return false;
            if (uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal)) return true;
            var extension = Path.GetExtension(uri.AbsolutePath);
            if (extension.Length == 0) return true;
            return PageExtensions.Contains(extension);
        }

        private void AddPendingFile(Uri uri, string referrer, string description)
        {
            var key = Key(uri);
            if (_queuedPages.Contains(key) || _fileUrls.Contains(key) || !_pendingKeys.Add(key))
            {
                return;
            }

            _pendingFiles.Add(new GrabberFile
            {
                Url = key,
                FileName = FileNameFor(uri),
                Referrer = referrer,
                Description = description
            });
        }

        private async Task ProbePendingFilesAsync(CancellationToken token)
        {
            var pending = _pendingFiles.ToArray();
            var results = new GrabberFile?[pending.Length];
            var next = -1;
            var workers = Math.Min(Math.Clamp(_project.MaxConcurrentRequests, 1, 16), pending.Length);

            var tasks = new Task[workers];
            for (var index = 0; index < workers; index++)
            {
                tasks[index] = Task.Run(async () =>
                {
                    while (true)
                    {
                        var slot = Interlocked.Increment(ref next);
                        if (slot >= pending.Length) return;
                        results[slot] = await ProbeAsync(pending[slot], token).ConfigureAwait(false);
                    }
                }, token);
            }
            await Task.WhenAll(tasks).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            foreach (var file in results)
            {
                if (file is null) continue;
                if (TryAddFileCandidate(file, isPage: false))
                {
                    _progress?.Report(new GrabberProgress(_result.Pages.Count, _result.Files.Count, file.Url));
                }
            }
        }

        private async Task<GrabberFile?> ProbeAsync(GrabberFile candidate, CancellationToken token)
        {
            var uri = new Uri(candidate.Url);
            HttpResponseMessage? response = null;
            try
            {
                response = await SendAsync(HttpMethod.Head, uri, candidate.Referrer, token)
                    .ConfigureAwait(false);
                if (response is null) return null;

                if (response.StatusCode is HttpStatusCode.MethodNotAllowed
                    or HttpStatusCode.NotImplemented)
                {
                    response.Dispose();
                    response = await SendAsync(HttpMethod.Get, uri, candidate.Referrer, token, rangeEnd: 0)
                        .ConfigureAwait(false);
                    if (response is null) return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    AddIssue(uri, StatusText(response));
                    return null;
                }

                // A page-shaped link that the level filters skipped must not be
                // listed as a download.
                if (IsHtmlMediaType(response.Content.Headers.ContentType?.MediaType ?? ""))
                {
                    return null;
                }

                return FromResponse(response, candidate);
            }
            finally
            {
                response?.Dispose();
            }
        }

        private async Task<HttpResponseMessage?> SendAsync(HttpMethod method, Uri uri,
            string referrer, CancellationToken token, bool checkRobots = true, long? rangeEnd = null)
        {
            if (checkRobots && !await RobotsAllowedAsync(uri, token).ConfigureAwait(false))
            {
                AddIssue(uri, "Blocked by robots.txt");
                return null;
            }

            await _requestGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                await WaitHostTurnAsync(uri, token).ConfigureAwait(false);

                using var request = new HttpRequestMessage(method, uri);
                if (Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri)
                    && referrerUri.Scheme is "http" or "https")
                {
                    request.Headers.Referrer = referrerUri;
                }
                if (rangeEnd is not null)
                {
                    request.Headers.Range = new RangeHeaderValue(0, rangeEnd.Value);
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(RequestTimeout);
                return await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                AddIssue(uri, "Request timed out");
                return null;
            }
            catch (HttpRequestException ex)
            {
                AddIssue(uri, ex.Message);
                return null;
            }
            finally
            {
                _requestGate.Release();
            }
        }

        private async Task WaitHostTurnAsync(Uri uri, CancellationToken token)
        {
            if (_requestDelayMs <= 0) return;

            HostGate gate;
            lock (_hostGates)
            {
                var origin = uri.GetLeftPart(UriPartial.Authority);
                if (!_hostGates.TryGetValue(origin, out gate!))
                {
                    gate = new HostGate();
                    _hostGates[origin] = gate;
                }
            }

            await gate.Semaphore.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (gate.LastRequestUtc != DateTime.MinValue)
                {
                    var elapsed = (DateTime.UtcNow - gate.LastRequestUtc).TotalMilliseconds;
                    var wait = _requestDelayMs - elapsed;
                    if (wait > 0)
                    {
                        await Task.Delay((int)Math.Ceiling(wait), token).ConfigureAwait(false);
                    }
                }
                gate.LastRequestUtc = DateTime.UtcNow;
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }

        private async Task<bool> RobotsAllowedAsync(Uri uri, CancellationToken token)
        {
            if (!_project.RespectRobots) return true;

            var origin = uri.GetLeftPart(UriPartial.Authority);
            Task<RobotsRules?> task;
            lock (_robotsLock)
            {
                if (!_robots.TryGetValue(origin, out task!))
                {
                    task = FetchRobotsAsync(new Uri(origin + "/robots.txt"), token);
                    _robots[origin] = task;
                }
            }

            var rules = await task.WaitAsync(token).ConfigureAwait(false);
            return rules?.IsAllowed(uri.PathAndQuery) ?? true;
        }

        private async Task<RobotsRules?> FetchRobotsAsync(Uri uri, CancellationToken token)
        {
            try
            {
                using var response = await SendAsync(HttpMethod.Get, uri, "", token, checkRobots: false)
                    .ConfigureAwait(false);
                if (response is null) return null;
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    return RobotsRules.DisallowAll;
                }
                if (!response.IsSuccessStatusCode) return null;

                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                var bytes = await ReadAtMostAsync(stream, MaxRobotsBytes, token).ConfigureAwait(false);
                return RobotsRules.Parse(Encoding.UTF8.GetString(bytes), GrabberCrawler.UserAgent);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log?.Invoke($"robots.txt {uri}: {ex.Message}");
                return null;
            }
        }

        private async Task<string?> ReadHtmlBodyAsync(HttpResponseMessage response, bool knownHtml,
            CancellationToken token)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            if (knownHtml)
            {
                var bytes = await ReadAtMostAsync(stream, MaxHtmlBytes, token).ConfigureAwait(false);
                return Decode(bytes);
            }

            var probe = await ReadAtMostAsync(stream, 1024, token).ConfigureAwait(false);
            if (probe.Length == 0) return null;
            if (!LooksLikeHtml(Encoding.ASCII.GetString(probe))) return null;

            using var memory = new MemoryStream();
            memory.Write(probe);
            var rest = await ReadAtMostAsync(stream, MaxHtmlBytes - probe.Length, token)
                .ConfigureAwait(false);
            memory.Write(rest);
            return Decode(memory.ToArray());
        }

        private void AddFileFromResponse(HttpResponseMessage response, PageWork work,
            string description, bool isPage)
        {
            var finalUri = response.RequestMessage?.RequestUri ?? work.Url;
            var fileName = DispositionFileName(response) ?? FileNameFor(finalUri);
            TryAddFileCandidate(FromResponse(response, new GrabberFile
            {
                Url = Key(finalUri),
                FileName = fileName,
                Referrer = work.ParentUrl,
                Description = description
            }), isPage);
        }

        private static GrabberFile FromResponse(HttpResponseMessage response, GrabberFile source)
        {
            var finalUri = response.RequestMessage?.RequestUri ?? new Uri(source.Url);
            var size = response.Content.Headers.ContentRange?.Length
                ?? response.Content.Headers.ContentLength;
            return new GrabberFile
            {
                Url = Key(finalUri),
                FileName = DispositionFileName(response) ?? source.FileName,
                Referrer = source.Referrer,
                Description = source.Description,
                Size = size,
                ContentType = response.Content.Headers.ContentType?.MediaType ?? "",
                LastModified = response.Content.Headers.LastModified?.ToString("R") ?? "",
                ETag = response.Headers.ETag?.Tag.Trim('"') ?? "",
                IsChecked = source.IsChecked
            };
        }

        private bool TryAddFileCandidate(GrabberFile file, bool isPage)
        {
            var key = Key(new Uri(file.Url));
            if (!_fileUrls.Add(key)) return false;

            if (!isPage)
            {
                if (_project.SameSiteFilesOnly && !IsSameSiteFile(new Uri(key))) return false;
                if (!MatchesUrlFilters(key)) return false;
                if (!MatchesFileFilters(file.FileName, key)) return false;
                if (!MatchesSize(file.Size)) return false;

                if (_hideDuplicates && file.Size is { } size)
                {
                    var duplicateKey = file.FileName.ToLowerInvariant() + "|" + size;
                    if (!_nameSizeSeen.Add(duplicateKey)) return false;
                }
            }

            if (_result.Files.Count >= _maxFiles)
            {
                _truncated = true;
                return false;
            }

            file.Url = key;
            _result.Files.Add(file);
            return true;
        }

        private bool MatchesPageFilters(Uri uri)
        {
            var url = uri.AbsoluteUri;
            if (_pageInclude.Length > 0
                && !_pageInclude.Any(pattern => Wildcard.IsMatch(pattern, url)))
            {
                return false;
            }
            return !_pageExclude.Any(pattern => Wildcard.IsMatch(pattern, url));
        }

        private bool MatchesFileFilters(string fileName, string url) =>
            MatchesFileMasks(_project, _start, _fileInclude, _fileExclude, fileName, url);

        private bool MatchesUrlFilters(string url) =>
            MatchesUrlMasks(_urlInclude, _urlExclude, url);

        private bool MatchesSize(long? size) => MatchesSizeRange(_project, size);

        private bool IsCurrentSite(Uri uri)
        {
            if (uri.Scheme is not ("http" or "https")) return false;
            if (_project.ExploreSubdomains) return IsInSiteFamily(uri.Host);
            return uri.Host.Equals(_startHost, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsSameSiteFile(Uri uri)
        {
            if (_project.ExploreSubdomains) return IsInSiteFamily(uri.Host);
            return uri.Host.Equals(_startHost, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsInSiteFamily(string host)
        {
            var normalized = host.TrimEnd('.').ToLowerInvariant();
            return normalized.Equals(_siteBase, StringComparison.Ordinal)
                || normalized.EndsWith("." + _siteBase, StringComparison.Ordinal);
        }

        private bool IsUnderStartDirectory(Uri uri)
        {
            var startPath = _start.AbsolutePath;
            var slash = startPath.LastIndexOf('/');
            var prefix = slash >= 0 ? startPath[..(slash + 1)] : "/";
            return uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)
                || uri.AbsolutePath.Equals(prefix.TrimEnd('/'), StringComparison.Ordinal);
        }

        private void AssignLocalPaths() => GrabberCrawler.AssignLocalPaths(_result, _project);

        private void Report(Uri url) =>
            _progress?.Report(new GrabberProgress(_result.Pages.Count, _result.Files.Count,
                url.AbsoluteUri));

        private void AddIssue(Uri url, string message)
        {
            lock (_issueLock)
            {
                var key = Key(url);
                if (!_issueUrls.Add(key) || _result.Issues.Count >= MaxIssues) return;
                _result.Issues.Add(new GrabberIssue { Url = key, Message = message });
                _log?.Invoke($"{key}: {message}");
            }
        }

        private static string StatusText(HttpResponseMessage response)
        {
            var reason = response.ReasonPhrase ?? "";
            return $"{(int)response.StatusCode} {reason}".Trim();
        }

        private static bool IsHtmlMediaType(string mediaType) =>
            mediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

        private static bool IsTextMediaType(string mediaType) =>
            mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("application/javascript", StringComparison.OrdinalIgnoreCase);

        private static bool LooksLikeHtml(string text)
        {
            var head = text.Length > 2048 ? text[..2048] : text;
            var lower = head.ToLowerInvariant();
            return lower.Contains("<html", StringComparison.Ordinal)
                || lower.Contains("<!doctype html", StringComparison.Ordinal)
                || lower.Contains("<head", StringComparison.Ordinal)
                || lower.Contains("<body", StringComparison.Ordinal)
                || lower.Contains("<a href", StringComparison.Ordinal);
        }

        private static string Decode(byte[] bytes)
        {
            if (bytes.Length == 0) return "";
            return Encoding.UTF8.GetString(bytes);
        }

        private static async Task<byte[]> ReadAtMostAsync(Stream stream, int maxBytes,
            CancellationToken token)
        {
            if (maxBytes <= 0) return [];
            using var memory = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (memory.Length < maxBytes)
            {
                var want = (int)Math.Min(buffer.Length, maxBytes - memory.Length);
                var read = await stream.ReadAsync(buffer.AsMemory(0, want), token).ConfigureAwait(false);
                if (read == 0) break;
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }

        private static string? DispositionFileName(HttpResponseMessage response)
        {
            var disposition = response.Content.Headers.ContentDisposition;
            if (disposition is null) return null;
            var name = disposition.FileNameStar ?? disposition.FileName;
            if (string.IsNullOrWhiteSpace(name)) return null;
            return name.Trim().Trim('"');
        }

        private static string FileNameFor(Uri uri)
        {
            var path = uri.AbsolutePath;
            var name = path[(path.LastIndexOf('/') + 1)..];
            name = Uri.UnescapeDataString(name);
            return string.IsNullOrWhiteSpace(name) ? "index.html" : name;
        }

        private static string Key(Uri uri)
        {
            if (string.IsNullOrEmpty(uri.Fragment)) return uri.AbsoluteUri;
            return new UriBuilder(uri) { Fragment = "" }.Uri.AbsoluteUri;
        }

        private static string[] Expand(IEnumerable<string> masks) =>
            masks.SelectMany(mask => mask.Split(','))
                .Select(mask => mask.Trim())
                .Where(mask => mask.Length > 0)
                .ToArray();

        private static string MainDomain(string host)
        {
            var normalized = host.TrimEnd('.').ToLowerInvariant();
            return normalized.StartsWith("www.", StringComparison.Ordinal)
                ? normalized[4..]
                : normalized;
        }

        private readonly record struct PageWork(Uri Url, string ParentUrl, int CurrentDepth,
            int ExternalDepth, bool IsExternal);

        private sealed class HostGate
        {
            public SemaphoreSlim Semaphore { get; } = new(1, 1);
            public DateTime LastRequestUtc { get; set; } = DateTime.MinValue;
        }
    }

    /// <summary>Minimal robots.txt matcher: longest rule wins, Allow wins ties.</summary>
    private sealed class RobotsRules
    {
        private readonly List<(bool Allow, string Pattern)> _rules = new();
        private bool _disallowAll;

        public static RobotsRules DisallowAll { get; } = new() { _disallowAll = true };

        public static RobotsRules Parse(string text, string userAgent)
        {
            var rules = new RobotsRules();
            var groups = new List<(List<string> Agents, List<(bool Allow, string Pattern)> Rules)>();
            List<string>? agents = null;
            List<(bool Allow, string Pattern)>? current = null;
            var inRules = false;

            foreach (var rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var line = rawLine;
                var comment = line.IndexOf('#');
                if (comment >= 0) line = line[..comment];
                line = line.Trim();
                if (line.Length == 0) continue;

                var colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var key = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();

                if (key.Equals("user-agent", StringComparison.OrdinalIgnoreCase))
                {
                    if (inRules || agents is null)
                    {
                        agents = new List<string>();
                        current = new List<(bool, string)>();
                        groups.Add((agents, current));
                        inRules = false;
                    }
                    agents.Add(value);
                    continue;
                }

                if (key.Equals("allow", StringComparison.OrdinalIgnoreCase)
                    || key.Equals("disallow", StringComparison.OrdinalIgnoreCase))
                {
                    if (current is null) continue;
                    inRules = true;
                    if (value.Length == 0) continue;
                    current.Add((key.Equals("allow", StringComparison.OrdinalIgnoreCase), value));
                }
            }

            var ourToken = userAgent.ToLowerInvariant();
            var specific = groups.Where(group => group.Agents.Any(agent =>
                agent != "*" && ourToken.StartsWith(agent.ToLowerInvariant(),
                    StringComparison.Ordinal))).ToList();
            var matching = specific.Count > 0
                ? specific
                : groups.Where(group => group.Agents.Any(agent => agent == "*")).ToList();
            if (matching.Count == 0) return rules;
            foreach (var group in matching)
            {
                rules._rules.AddRange(group.Rules);
            }
            return rules;
        }

        public bool IsAllowed(string pathAndQuery)
        {
            if (_disallowAll) return false;

            var bestLength = -1;
            var allowed = true;
            foreach (var (allow, pattern) in _rules)
            {
                if (!Matches(pattern, pathAndQuery, out var length)) continue;
                if (length > bestLength || (length == bestLength && allow))
                {
                    bestLength = length;
                    allowed = allow;
                }
            }
            return bestLength < 0 || allowed;
        }

        private static bool Matches(string pattern, string path, out int length)
        {
            length = 0;
            if (pattern.Length == 0) return false;

            var anchored = pattern.EndsWith('$');
            if (anchored) pattern = pattern[..^1];

            var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + (anchored ? "$" : "");
            if (!Regex.IsMatch(path, regex, RegexOptions.CultureInvariant)) return false;
            length = pattern.Length;
            return true;
        }
    }

    /// <summary>
    /// One ftp:// start URL listing. Exactly one listing is requested (MLSD, or
    /// LIST when the server refuses MLSD); the directory becomes one page, its
    /// file entries become candidates, and directories are never followed.
    /// </summary>
    private sealed class FtpListingCrawl
    {
        private readonly GrabberProject _project;
        private readonly Uri _start;
        private readonly IProgress<GrabberProgress>? _progress;
        private readonly Action<string>? _log;
        private readonly FtpProxySettings? _ftpProxy;
        private readonly GrabberCrawlResult _result = new();
        private readonly string[] _fileInclude;
        private readonly string[] _fileExclude;
        private readonly string[] _urlInclude;
        private readonly string[] _urlExclude;

        private FtpListingCrawl(GrabberProject project, Uri start,
            IProgress<GrabberProgress>? progress, Action<string>? log,
            FtpProxySettings? ftpProxy)
        {
            _project = project;
            _start = start;
            _progress = progress;
            _log = log;
            _ftpProxy = ftpProxy;
            _fileInclude = Expand(project.FileInclude);
            _fileExclude = Expand(project.FileExclude);
            _urlInclude = Expand(project.DownloadUrlInclude);
            _urlExclude = Expand(project.DownloadUrlExclude);
        }

        public static async Task<GrabberCrawlResult> RunAsync(GrabberCrawler crawler,
            GrabberProject project, Uri start, IProgress<GrabberProgress>? progress,
            CancellationToken ct)
        {
            var crawl = new FtpListingCrawl(project, start, progress, crawler._log,
                crawler._ftpProxy);
            return await crawl.RunAsync(ct).ConfigureAwait(false);
        }

        private async Task<GrabberCrawlResult> RunAsync(CancellationToken ct)
        {
            _result.StartUrl = _start.AbsoluteUri;

            var directoryTitle = FileNameFor(_start);
            _result.Pages.Add(new GrabberPage
            {
                Url = _start.AbsoluteUri,
                Depth = 0,
                Title = directoryTitle,
                LinkCount = 0,
                LocalPath = directoryTitle
            });
            Report(_start);

            FtpListingResult listing;
            try
            {
                var credentials = FtpCredentials.Resolve(_start,
                    _project.LoginUser, _project.LoginPassword);
                listing = await FtpListingClient.ListAsync(_start, credentials, _ftpProxy, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is the caller's decision, not a crawl issue.
                throw;
            }
            catch (Exception ex) when (ex is FtpProtocolException or IOException or UriFormatException)
            {
                // An unreadable directory is an issue, never an empty success.
                AddIssue(_start, ex.Message);
                return Finish();
            }

            _result.ListingMode = listing.Mode == FtpListingMode.Mlsd ? "MLSD" : "LIST";
            _log?.Invoke($"{_start.AbsoluteUri}: listing answered by {_result.ListingMode}");
            foreach (var issue in listing.Issues) AddIssue(_start, issue);

            foreach (var entry in listing.Entries)
            {
                ct.ThrowIfCancellationRequested();
                // Read-only listing: directories are shown as pages but are
                // never requested, so there is no traversal at all.
                if (entry.IsDirectory)
                {
                    _result.Pages.Add(new GrabberPage
                    {
                        Url = BuildEntryUri(entry).AbsoluteUri,
                        ParentUrl = _start.AbsoluteUri,
                        Depth = 1,
                        Title = entry.Name,
                        LinkCount = 0,
                        IsExternal = false,
                        LocalPath = GrabberPaths.SanitizeSegment(entry.Name)
                    });
                    continue;
                }

                if (entry.IsSymbolicLink) continue;
                if (_result.Files.Count >= MaxFiles) { _result.Truncated = true; continue; }

                AddFile(entry);
            }

            if (listing.Entries.Count == 0 && listing.Issues.Count > 0)
            {
                // Every line was unreadable: report the directory as failed
                // rather than claiming an empty listing.
                AddIssue(_start, "The directory listing could not be parsed.");
            }

            return Finish();
        }

        private void AddFile(FtpListingEntry entry)
        {
            var url = BuildEntryUri(entry).AbsoluteUri;
            if (!MatchesUrlMasks(_urlInclude, _urlExclude, url)) return;
            if (!MatchesFileMasks(_project, _start, _fileInclude, _fileExclude, entry.Name, url))
            {
                return;
            }
            if (!MatchesSizeRange(_project, entry.Size)) return;

            _result.Files.Add(new GrabberFile
            {
                Url = url,
                FileName = entry.Name,
                Referrer = _start.AbsoluteUri,
                Description = entry.Name,
                Size = entry.Size,
                ContentType = GuessContentType(entry.Name),
                LastModified = entry.LastModifiedText,
                IsPage = false,
                IsChecked = true,
                LocalPath = GrabberPaths.BuildRelativePath(url,
                    _project.UseRelativeSubfolders, false, entry.Name)
            });
            Report(new Uri(url));
        }

        private Uri BuildEntryUri(FtpListingEntry entry)
        {
            var builder = new UriBuilder(_start) { Path = entry.Path, Query = "", Fragment = "" };
            return builder.Uri;
        }

        private GrabberCrawlResult Finish()
        {
            AssignLocalPaths(_result, _project);
            _result.CrawledAt = DateTime.UtcNow;
            return _result;
        }

        private const int MaxFiles = 5000;

        private static string GuessContentType(string fileName) =>
            Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                ".tif" or ".tiff" => "image/tiff",
                ".pdf" => "application/pdf",
                ".zip" => "application/zip",
                ".txt" => "text/plain",
                ".mp3" => "audio/mpeg",
                ".mp4" => "video/mp4",
                ".html" or ".htm" => "text/html",
                _ => ""
            };

        private void Report(Uri url) => _progress?.Report(
            new GrabberProgress(_result.Pages.Count, _result.Files.Count, url.AbsoluteUri));

        private void AddIssue(Uri url, string message)
        {
            _result.Issues.Add(new GrabberIssue { Url = url.AbsoluteUri, Message = message });
            _log?.Invoke($"{url.AbsoluteUri}: {message}");
        }

        private static string[] Expand(IEnumerable<string> masks) =>
            masks.SelectMany(mask => mask.Split(','))
                .Select(mask => mask.Trim())
                .Where(mask => mask.Length > 0)
                .ToArray();
    }

    private static class Wildcard
    {
        public static bool IsMatch(string pattern, string text)
        {
            if (pattern.Length == 0) return false;
            var regex = "^" + Regex.Escape(pattern)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + "$";
            return Regex.IsMatch(text, regex,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}
