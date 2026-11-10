using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace ReaDM.Core.Engine;

// Resolves a user-supplied URL into the resource that will actually be
// downloaded and opened by Download File Info.
//
// A browser landing page (thank-you, confirmation, download information) is
// a legitimate end state for a download manager — it is not the download.
// The resolver detects the HTML shape, fetches a bounded slice of the page,
// finds the intended download link inside it, verifies that candidate with a
// real probe, and returns the final resource metadata.
//
// Add URL, the floating basket, and the browser capture all funnel through
// this class, so both entry points resolve identical URLs to identical
// destinations. The resolver never executes scripts and never downloads an
// entire resource just to discover its filename and size.
public enum DownloadResolutionKind
{
    // A non-HTML resource. Download may proceed with the probed metadata.
    Direct,
    // An HTML landing page resolved to a verified downloadable candidate.
    LandingResolved,
    // Landing page contained multiple equally-plausible downloads and the
    // user must choose. Blocking until the user picks a candidate.
    Ambiguous,
    // 200 OK but the payload could not be classified as a download. Blocking.
    Unclassified,
    // The server asked for credentials. Blocking.
    AuthenticationRequired,
    // No resource could be verified. Blocking.
    Failed,
    // Cancelled by the caller.
    Cancelled
}

// A downloadable link found on an HTML landing page.
public sealed record DownloadCandidate(
    string Url,
    string AnchorText,
    bool HasDownloadAttribute,
    int Score,
    bool Verified,
    string? ContentType,
    long ContentLength);

// The complete answer to "what would this URL download?" — always carries
// the original URL alongside whatever was resolved so callers can show the
// user what they pasted and where it leads.
public sealed record DownloadResolution(
    string OriginalUrl,
    string FinalUrl,
    IReadOnlyList<string> RedirectChain,
    DownloadResolutionKind Kind,
    string? ContentType,
    string? FileName,
    long ContentLength, // exact bytes, or -1 when the server did not say
    bool AcceptRanges,
    IReadOnlyList<DownloadCandidate> Candidates,
    string Diagnostic,
    bool IsTorrent = false,          // the resolved descriptor IS a .torrent payload
    string? PayloadName = null,      // parsed payload (single or Multi-file) name
    long PayloadSize = -1,           // parsed payload total size
    int PayloadFileCount = 0,       // parsed payload file count
    // 1-based index of the chosen payload inside the descriptor; default 1
    int PayloadIndex = 1);

public sealed class DownloadResolver
{
    // Enough to contain every link on a real landing page. Larger pages are
    // truncated; download-bearing HTML does not survive past 1 MiB.
    private const int HtmlReadLimit = 1024 * 1024;

    // The final probe of a candidate must not take forever.
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HtmlTimeout = TimeSpan.FromSeconds(10);

    // How many of the best-scoring candidates are probed, best first.
    private const int MaxCandidatesToProbe = 4;

    // Two candidates scoring within this delta of each other on a landing
    // page means the page offers a genuine choice — the user must pick.
    private const int AmbiguityDelta = 10;

    // Schemes this resolver can meaningfully probe over HTTP.
    private static bool IsHttp(Uri uri) =>
        string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
        || string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase);

    public static bool IsLandingPageContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var mime = contentType.Split(';')[0].Trim();
        return mime.Equals("text/html", StringComparison.OrdinalIgnoreCase)
            || mime.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase);
    }

    // Resolve <paramref name="input"/> to whatever the user would actually
    // receive if they pressed Start Download.
    public static async Task<DownloadResolution> ResolveAsync(
        HttpClient client,
        Uri input,
        CancellationToken ct = default)
    {
        if (input is null) throw new ArgumentNullException(nameof(input));
        if (!input.IsAbsoluteUri)
            return Failed(input.ToString(), Array.Empty<string>(), "The URL is not absolute.");
        if (string.Equals(input.Scheme, "ftp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(input.Scheme, "sftp", StringComparison.OrdinalIgnoreCase))
        {
            // The FTP path has its own protocol client and probe semantics.
            // Hand back a pass-through result; the shell routes the transfer.
            return new DownloadResolution(
                input.ToString(), input.ToString(), new[] { input.ToString() },
                DownloadResolutionKind.Direct, null, null, -1, false,
                Array.Empty<DownloadCandidate>(),
                "FTP URL — probed by the FTP protocol client.");
        }
        if (!IsHttp(input))
            return Failed(input.ToString(), Array.Empty<string>(),
                $"Unsupported scheme '{input.Scheme}'. Only http, https and ftp are supported.");

        ct.ThrowIfCancellationRequested();
        var head = await ProbeAsync(client, input, ct).ConfigureAwait(false);
        if (head.Outcome == ProbeOutcome.AuthenticationRequired)
            return new DownloadResolution(input.ToString(), head.FinalUrl.ToString(), head.Chain,
                DownloadResolutionKind.AuthenticationRequired, null, null, -1, false,
                Array.Empty<DownloadCandidate>(),
                "The server asked for credentials (HTTP 401/403). Sign in through the auth fields and retry.");
        if (head.Outcome == ProbeOutcome.Failed)
            return Failed(input.ToString(), head.Chain,
                head.Diagnostic ?? "The server did not answer the probe.");

        var landingContentType = head.ContentType;
        if (!IsLandingPageContentType(landingContentType))
        {
            // A non-HTML response. If we could not learn even basic
            // characteristics, refuse to guess: an opaque 200 is not a file.
            if (landingContentType is null && head.ContentLength <= 0 && head.FileName is null)
                return new DownloadResolution(input.ToString(), head.FinalUrl.ToString(), head.Chain,
                    DownloadResolutionKind.Unclassified, null, null, -1, false,
                    Array.Empty<DownloadCandidate>(),
                    "The server returned no Content-Type, no Content-Length and no filename. The download cannot be verified.");

            var name = head.FileName ?? FileNameFromUrl(head.FinalUrl);
            var directLength = head.ContentLength >= 0 ? head.ContentLength : -1;
            var (isTorrent, payloadName, payloadSize, payloadCount, payloadIndex) =
                await WithTorrentMetadataAsync(client, head.FinalUrl, name, directLength, ct).ConfigureAwait(false);
            return new DownloadResolution(input.ToString(), head.FinalUrl.ToString(), head.Chain,
                DownloadResolutionKind.Direct,
                landingContentType, name,
                directLength, head.AcceptRanges,
                Array.Empty<DownloadCandidate>(), "Direct resource.",
                isTorrent, payloadName, payloadSize, payloadCount, payloadIndex);
        }

        return await ResolveLandingAsync(client, input, head, ct).ConfigureAwait(false);
    }

    private static async Task<DownloadResolution> ResolveLandingAsync(
        HttpClient client, Uri input, HeadResult head, CancellationToken ct)
    {
        var html = await ReadHtmlAsync(client, head.FinalUrl, ct).ConfigureAwait(false);
        if (html is null)
            return Failed(input.ToString(), head.Chain,
                "The landing page is HTML but could not be inspected (redirect target rejected, timed out, or oversized).");

        var candidates = FindCandidates(html, head.FinalUrl, input);
        if (candidates.Count == 0)
            return Failed(input.ToString(), head.Chain,
                "The landing page contains no downloadable link.");

        // Verify the best candidates, best first. Verified = a probe saw a
        // non-HTML response with a plausible length, or at least a clean HEAD.
        var verified = new List<(DownloadCandidate candidate, HeadResult probe)>(MaxCandidatesToProbe);
        foreach (var candidate in candidates.Take(MaxCandidatesToProbe))
        {
            ct.ThrowIfCancellationRequested();
            var probe = await ProbeAsync(client, new Uri(candidate.Url), ct).ConfigureAwait(false);
            if (probe.Outcome != ProbeOutcome.Ok || IsLandingPageContentType(probe.ContentType))
                continue;
            verified.Add((candidate with
            {
                Verified = true,
                ContentType = probe.ContentType,
                ContentLength = probe.ContentLength
            }, probe));
            if (verified.Count >= 2) break; // enough to detect a genuine tie
        }

        if (verified.Count == 0)
        {
            return Failed(input.ToString(), head.Chain,
                $"Found {candidates.Count} candidate link(s) on the landing page, but none could be verified as a downloadable file. Refusing to queue the HTML page silently.");
        }

        verified.Sort((a, b) => b.candidate.Score.CompareTo(a.candidate.Score));
        if (verified.Count >= 2 && Math.Abs(verified[0].candidate.Score - verified[1].candidate.Score) <= AmbiguityDelta)
        {
            return new DownloadResolution(input.ToString(), head.FinalUrl.ToString(), head.Chain,
                DownloadResolutionKind.Ambiguous,
                null, null, -1, false,
                verified.Select(v => v.candidate).ToList(),
                "The landing page offers multiple equally-plausible downloads. Select the intended one.");
        }

        var (winner, winProbe) = verified[0];
        var finalUrl = winProbe.FinalUrl;
        var fileName = winProbe.FileName is { Length: > 0 } cd ? cd : FileNameFromUrl(finalUrl);
        var length = winProbe.ContentLength;
        var resolvedLength = length >= 0 ? length : -1;
        var (isTorrent, payloadName, payloadSize, payloadCount, payloadIndex) =
            await WithTorrentMetadataAsync(client, finalUrl, fileName, resolvedLength, ct).ConfigureAwait(false);
        return new DownloadResolution(input.ToString(), finalUrl.ToString(), head.Chain,
            DownloadResolutionKind.LandingResolved,
            winProbe.ContentType,
            fileName,
            resolvedLength,
            winProbe.AcceptRanges,
            verified.Select(v => v.candidate).ToList(),
            $"Landing page resolved to {fileName ?? finalUrl.ToString()}.",
            isTorrent, payloadName, payloadSize, payloadCount, payloadIndex);
    }

    // -- probe helpers ------------------------------------------------------

    // A .torrent file is a small descriptor, not the deliverable payload.
    // Fetch it (bounded GET, same cap the Preview button uses) and surface
    // the payload name/size/file count alongside the descriptor download.
    private static async Task<(bool IsTorrent, string? PayloadName, long PayloadSize, int PayloadFileCount, int PayloadIndex)>
        WithTorrentMetadataAsync(HttpClient client, Uri finalUrl, string? fileName,
            long contentLength, CancellationToken ct)
    {
        var isDescriptor = (fileName?.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) ?? false)
            || finalUrl.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase);
        if (!isDescriptor) return (false, null, -1, 0, 1);
        var probeLength = contentLength > 0 ? contentLength : (long)TorrentPreview.MaxTorrentBytes;
        try
        {
            var preview = await TorrentPreview.FetchAsync(client, finalUrl.ToString(), probeLength, ct)
                .ConfigureAwait(false);
            if (!preview.Available) return (true, null, -1, 0, 1); // descriptor seen, payload unknown
            var index = preview.Files.Count > 0 ? preview.Files[0].Index : 1;
            return (true, preview.Name, preview.TotalSize, preview.Files.Count, index);
        }
        catch (Exception)
        {
            return (true, null, -1, 0, 1); // descriptor seen, payload unknown
        }
    }

    private enum ProbeOutcome { Ok, AuthenticationRequired, Failed }

    private sealed record HeadResult(
        ProbeOutcome Outcome,
        Uri FinalUrl,
        IReadOnlyList<string> Chain,
        string? ContentType,
        string? FileName,
        long ContentLength,
        bool AcceptRanges,
        string? Diagnostic);

    private static Task<HeadResult> ProbeAsync(HttpClient client, Uri uri, CancellationToken ct) =>
        ProbeCoreAsync(client, uri, redirectsLeft: 20, chain: new List<string>(), ct);

    private static async Task<HeadResult> ProbeCoreAsync(HttpClient client, Uri uri,
        int redirectsLeft, List<string> chain, CancellationToken ct)
    {
        if (redirectsLeft < 0)
            return new HeadResult(ProbeOutcome.Failed, uri, chain.ToArray(), null, null, -1, false,
                "Too many redirects (possible redirect loop).");
        chain.Add(uri.ToString());
        using var linked = CreateTimeout(ct, ProbeTimeout);
        try
        {
            // HEAD first; many servers answer it and never start the body.
            using var head = new HttpRequestMessage(HttpMethod.Head, uri);
            using var headResponse = await client.SendAsync(
                head, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);

            var status = headResponse.StatusCode;
            if (IsRedirect(status) && headResponse.Headers.Location is { } location)
            {
                var target = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (chain.Contains(target.ToString(), StringComparer.OrdinalIgnoreCase))
                    return new HeadResult(ProbeOutcome.Failed, uri, chain.ToArray(), null, null, -1, false,
                        "Redirect loop detected.");
                return await ProbeCoreAsync(client, target, redirectsLeft - 1, chain, ct).ConfigureAwait(false);
            }
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new HeadResult(ProbeOutcome.AuthenticationRequired, uri, chain.ToArray(), null, null, -1, false, null);
            if (headResponse.IsSuccessStatusCode)
                return ResultFrom(headResponse, chain, uri);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // HEAD refused or timed out — fall back to a 1-byte range probe.
        }

        try
        {
            using var range = new HttpRequestMessage(HttpMethod.Get, uri);
            range.Headers.Range = new RangeHeaderValue(0, 0);
            using var rangeResponse = await client.SendAsync(
                range, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            var status = rangeResponse.StatusCode;
            if (IsRedirect(status) && rangeResponse.Headers.Location is { } location)
            {
                var target = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (chain.Contains(target.ToString(), StringComparer.OrdinalIgnoreCase))
                    return new HeadResult(ProbeOutcome.Failed, uri, chain.ToArray(), null, null, -1, false,
                        "Redirect loop detected.");
                chain.Add(target.ToString());
                return await ProbeCoreAsync(client, target, redirectsLeft - 1, chain, ct).ConfigureAwait(false);
            }
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new HeadResult(ProbeOutcome.AuthenticationRequired, uri, chain.ToArray(), null, null, -1, false, null);
            if (!rangeResponse.IsSuccessStatusCode)
                return new HeadResult(ProbeOutcome.Failed, uri, chain.ToArray(), null, null, -1, false,
                    $"HTTP {(int)status}");
            return ResultFrom(rangeResponse, chain, uri);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new HeadResult(ProbeOutcome.Failed, uri, chain.ToArray(), null, null, -1, false, ex.Message);
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        (int)status is 301 or 302 or 303 or 307 or 308;

    private static CancellationTokenSource CreateTimeout(CancellationToken ct, TimeSpan timeout)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
        source.CancelAfter(timeout);
        return source;
    }

    private static HeadResult ResultFrom(HttpResponseMessage response, List<string> chain, Uri input)
    {
        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null || !finalUri.IsAbsoluteUri) finalUri = input;
        // Record anything after the first hop that auto-redirect added.
        if (!chain[chain.Count - 1].Equals(finalUri.ToString(), StringComparison.OrdinalIgnoreCase))
            chain.Add(finalUri.ToString());

        var contentRange = response.Content.Headers.ContentRange;
        long length = -1;
        if (contentRange is { HasLength: true, Length: long total } && total > 0)
            length = total;
        else if (response.Content.Headers.ContentLength is long cl && cl > 0)
            length = cl;

        var acceptRanges = (int)response.StatusCode == 206 || response.Headers.AcceptRanges.Contains("bytes");
        return new HeadResult(ProbeOutcome.Ok, finalUri, chain.ToArray(),
            response.Content.Headers.ContentType?.ToString(),
            DispositionFileName(response), length, acceptRanges, null);
    }

    private static string? DispositionFileName(HttpResponseMessage message)
    {
        var disposition = message.Content.Headers.ContentDisposition;
        if (disposition is null) return null;
        var name = disposition.FileNameStar ?? disposition.FileName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        return SanitizeFileName(name.Trim().Trim('"'));
    }

    private static string? SanitizeFileName(string name)
    {
        var baseName = Path.GetFileName(name.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(baseName) || baseName == "." || baseName == "..") return null;
        var invalid = Path.GetInvalidFileNameChars();
        if (baseName.IndexOfAny(invalid) >= 0) return null;
        return baseName;
    }

    private static string? FileNameFromUrl(Uri uri)
    {
        try
        {
            var segment = uri.Segments.Length > 0 ? uri.Segments[uri.Segments.Length - 1] : null;
            if (string.IsNullOrWhiteSpace(segment)) return null;
            var decoded = Uri.UnescapeDataString(segment.TrimEnd('/'));
            return SanitizeFileName(decoded);
        }
        catch { return null; }
    }

    // -- HTML inspection ----------------------------------------------------

    private static async Task<string?> ReadHtmlAsync(HttpClient client, Uri uri, CancellationToken ct)
    {
        try
        {
            using var linked = CreateTimeout(ct, HtmlTimeout);
            using var get = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await client.SendAsync(
                get, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            if (!IsLandingPageContentType(response.Content.Headers.ContentType?.ToString())) return null;

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[16 * 1024];
            var total = 0;
            while (total < HtmlReadLimit)
            {
                var chunk = await stream.ReadAsync(
                    buffer.AsMemory(0, Math.Min(buffer.Length, HtmlReadLimit - total)), ct).ConfigureAwait(false);
                if (chunk <= 0) break;
                ms.Write(buffer, 0, chunk);
                total += chunk;
            }

            var encoding = Encoding.UTF8;
            var charset = response.Content.Headers.ContentType?.CharSet;
            if (!string.IsNullOrWhiteSpace(charset))
            {
                try { encoding = Encoding.GetEncoding(charset); } catch { /* keep UTF-8 */ }
            }
            return encoding.GetString(ms.ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Discover downloadable links on the landing page. Meta refresh is the
    // strongest declared intent and is scored accordingly; anchors are scored
    // by extension, download attribute, anchor text, and any architecture /
    // version query the user carried on the input URL.
    // Public so the unit-test suite and future host integrations can assert
    // candidate discovery without performing network I/O.
    public static List<DownloadCandidate> FindCandidates(string html, Uri pageUri, Uri input)
    {
        var queryTokens = ExtractQueryTokens(input);
        var found = new List<DownloadCandidate>(16);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string rawTarget, string anchorText, bool hasDownloadAttribute, bool fromMetaRefresh)
        {
            var cleaned = rawTarget.Split('#')[0].Trim();
            if (!TryBuildAbsolute(cleaned, pageUri, out var absolute)) return;
            if (!IsHttp(new Uri(absolute))) return;
            if (!seen.Add(absolute)) return;
            var score = ScoreCandidate(absolute, anchorText, hasDownloadAttribute, queryTokens, fromMetaRefresh);
            if (score <= 0 && !fromMetaRefresh) return; // not download-shaped
            found.Add(new DownloadCandidate(absolute, anchorText, hasDownloadAttribute, score,
                Verified: false, ContentType: null, ContentLength: -1));
        }

        // Meta refresh (also inside <noscript>) — the page says it will
        // navigate; that is the most explicit intent a landing page declares.
        foreach (Match match in Regex.Matches(html,
                     @"<meta[^>]+http-equiv\s*=\s*[""']?refresh[""']?[^>]*content\s*=\s*[""']?[^""']*?(?:url)\s*=\s*([^""'>\s]+)",
                     RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            Add(match.Groups[1].Value, "meta refresh", hasDownloadAttribute: true, fromMetaRefresh: true);
        }

        // Anchors: href + inner text + optional download attribute.
        foreach (Match match in Regex.Matches(html,
                     @"<a\b([^>]*)>(.*?)</a>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant))
        {
            var attributes = match.Groups[1].Value;
            var inner = match.Groups[2].Value;
            var hrefMatch = Regex.Match(attributes, @"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (!hrefMatch.Success) continue;
            var href = hrefMatch.Groups[1].Value;
            if (!IsCandidateShaped(href)) continue;
            var hasDownload = Regex.IsMatch(attributes, @"\bdownload\b", RegexOptions.IgnoreCase);
            var text = Regex.Replace(inner, @"<[^>]+>", " ");
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"\s+", " ").Trim();
            Add(href, text, hasDownload, fromMetaRefresh: false);
        }

        found.Sort((a, b) => b.Score.CompareTo(a.Score));
        return found;
    }

    // Tokens like architecture=amd64 that the user selected upstream should
    // steer candidate choice (amd64 ISO over arm64 ISO) without hardcoding
    // any platform list.
    private static readonly string[] IgnoredQueryKeys =
        { "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "ref", "source" };

    private static List<string> ExtractQueryTokens(Uri uri)
    {
        var tokens = new List<string>(8);
        try
        {
            if (string.IsNullOrEmpty(uri.Query)) return tokens;
            var query = uri.Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                var key = Uri.UnescapeDataString(kv[0]).ToLowerInvariant();
                if (IgnoredQueryKeys.Contains(key)) continue;
                if (kv.Length == 2)
                {
                    var value = Uri.UnescapeDataString(kv[1]).Trim().ToLowerInvariant();
                    if (value.Length >= 2) tokens.Add(value);
                }
            }
        }
        catch { /* best effort */ }
        return tokens;
    }

    private static bool IsCandidateShaped(string url)
    {
        if (url.StartsWith("#", StringComparison.Ordinal)) return false;
        if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return false;
        if (url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) return false;
        if (url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) return false;
        var path = url.Split('?', '#')[0].TrimEnd('/').ToLowerInvariant();
        foreach (var assetExt in AssetExtensions)
            if (path.EndsWith(assetExt, StringComparison.Ordinal)) return false;
        return true;
    }

    // Point-scoring for a candidate. The caller multiplies nothing — scores
    // exist only to rank candidates on the same page.
    internal static int ScoreCandidate(string url, string anchorText, bool hasDownloadAttribute,
        List<string> queryTokens, bool fromMetaRefresh)
    {
        var score = fromMetaRefresh ? 200 : 0;
        var lower = url.ToLowerInvariant();
        var path = lower.Split('?', '#')[0];

        foreach (var (ext, points) in DirectDownloadExtensions)
            if (path.EndsWith(ext, StringComparison.Ordinal)) { score += points; break; }

        if (path.EndsWith(".torrent", StringComparison.Ordinal)) score += 60;

        var text = anchorText?.ToLowerInvariant() ?? string.Empty;
        if (text.Contains("download", StringComparison.Ordinal)
            || text.Contains("get ", StringComparison.Ordinal)
            || text.Contains("install", StringComparison.Ordinal)) score += 20;
        if (text.Contains("iso", StringComparison.Ordinal)
            || text.Contains("image", StringComparison.Ordinal)
            || text.Contains("64-bit", StringComparison.Ordinal)
            || text.Contains("desktop", StringComparison.Ordinal)) score += 10;

        if (hasDownloadAttribute) score += 25;
        if (lower.Contains("release", StringComparison.Ordinal)
            || lower.Contains("cdimage", StringComparison.Ordinal)
            || lower.Contains("mirror", StringComparison.Ordinal)) score += 15;

        foreach (var token in queryTokens)
            if (lower.Contains(token, StringComparison.Ordinal)) score += 30;

        return score;
    }

    private static readonly (string ext, int points)[] DirectDownloadExtensions =
    {
        (".tar.gz", 100), (".tar.xz", 100), (".tar.bz2", 100), (".tar", 90),
        (".iso", 100), (".img", 100), (".dmg", 100),
        (".zip", 100), (".7z", 100), (".rar", 100),
        (".exe", 100), (".msi", 100), (".msix", 100), (".apk", 100), (".ipa", 100),
        (".bin", 80), (".run", 80), (".appimage", 100),
        (".vhd", 100), (".vhdx", 100), (".ova", 100), (".ovf", 80),
        (".pdf", 60), (".mp4", 70), (".mkv", 70), (".webm", 70), (".mp3", 60),
        (".docx", 60), (".xlsx", 60), (".pptx", 60), (".epub", 60),
        (".whl", 80), (".deb", 100), (".rpm", 100)
    };

    private static readonly string[] AssetExtensions =
    {
        ".css", ".js", ".mjs", ".map", ".png", ".jpg", ".jpeg", ".gif", ".svg",
        ".webp", ".ico", ".woff", ".woff2", ".ttf", ".eot", ".html", ".htm",
        ".json", ".xml", ".txt", ".md", ".rss", ".atom"
    };

    private static bool TryBuildAbsolute(string raw, Uri pageUri, out string absolute)
    {
        absolute = string.Empty;
        try
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var abs))
            {
                if (abs.Scheme is "http" or "https") { absolute = abs.ToString(); return true; }
                return false;
            }
            if (Uri.TryCreate(pageUri, raw, out var rel) && rel.IsAbsoluteUri)
            {
                absolute = rel.ToString();
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    private static DownloadResolution Failed(string input, IReadOnlyList<string> chain, string diagnostic) =>
        new(input, input, chain, DownloadResolutionKind.Failed,
            null, null, -1, false, Array.Empty<DownloadCandidate>(), diagnostic);
}
