using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Gannet.Core.Engine;

public enum CloudStorageProvider
{
    None,
    GoogleDrive,
    Dropbox,
    MediaFire,
    OneDrive,
    PCloud,
    Mega
}

// Resolves cloud storage and file-hosting share links (Google Drive, Dropbox,
// MediaFire, OneDrive, pCloud) into verified, accelerated direct download streams.
public static class CloudStorageResolver
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

    // Checks whether the given URI belongs to a supported cloud storage provider
    public static bool IsSupported(Uri uri, out CloudStorageProvider provider)
    {
        provider = CloudStorageProvider.None;
        if (uri is null || !uri.IsAbsoluteUri) return false;
        var host = uri.Host.ToLowerInvariant();

        if (host.EndsWith("drive.google.com") || host.EndsWith("docs.google.com") || host.EndsWith("drive.usercontent.google.com"))
        {
            provider = CloudStorageProvider.GoogleDrive;
            return true;
        }

        if (host.EndsWith("dropbox.com") || host.EndsWith("dl.dropboxusercontent.com"))
        {
            provider = CloudStorageProvider.Dropbox;
            return true;
        }

        if (host.EndsWith("mediafire.com"))
        {
            // If already a direct download CDN link, let normal probe handle it
            if (host.StartsWith("download"))
            {
                return false;
            }
            provider = CloudStorageProvider.MediaFire;
            return true;
        }

        if (host.EndsWith("1drv.ms") || host.EndsWith("onedrive.live.com"))
        {
            provider = CloudStorageProvider.OneDrive;
            return true;
        }

        if (host.EndsWith("pcloud.link") || host.EndsWith("pcloud.com"))
        {
            // If already a storage/CDN node (e.g. c123.pcloud.com) or API endpoint, let standard HTTP handling take it
            if ((host.StartsWith("c") && host.Length > 2 && char.IsDigit(host[1])) || host.StartsWith("api.") || host.StartsWith("eapi."))
            {
                return false;
            }
            provider = CloudStorageProvider.PCloud;
            return true;
        }

        if (MegaClient.TryParseMegaUrl(uri, out _))
        {
            provider = CloudStorageProvider.Mega;
            return true;
        }

        return false;
    }

    // Attempts to resolve a cloud storage link to a direct file download
    public static async Task<DownloadResolution?> TryResolveAsync(
        HttpClient client,
        Uri input,
        CloudStorageProvider provider,
        CancellationToken ct = default)
    {
        try
        {
            return provider switch
            {
                CloudStorageProvider.GoogleDrive => await ResolveGoogleDriveAsync(client, input, ct).ConfigureAwait(false),
                CloudStorageProvider.Dropbox => await ResolveDropboxAsync(client, input, ct).ConfigureAwait(false),
                CloudStorageProvider.MediaFire => await ResolveMediaFireAsync(client, input, ct).ConfigureAwait(false),
                CloudStorageProvider.OneDrive => await ResolveOneDriveAsync(client, input, ct).ConfigureAwait(false),
                CloudStorageProvider.PCloud => await ResolvePCloudAsync(client, input, ct).ConfigureAwait(false),
                CloudStorageProvider.Mega => await ResolveMegaAsync(client, input, ct).ConfigureAwait(false),
                _ => null
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Never crash the resolver on unexpected cloud formats; fall back to normal resolution.
            return null;
        }
    }

    #region Google Drive

    public static string? ExtractGoogleDriveFileId(Uri uri)
    {
        // 1. Check path: /file/d/{id} or /d/{id}
        var pathMatch = Regex.Match(uri.AbsolutePath, @"/(?:file/d|d)/([a-zA-Z0-9_-]{20,})", RegexOptions.IgnoreCase);
        if (pathMatch.Success) return pathMatch.Groups[1].Value;

        // 2. Check query: id={id}
        var queryMatch = Regex.Match(uri.Query, @"[?&]id=([a-zA-Z0-9_-]{20,})", RegexOptions.IgnoreCase);
        if (queryMatch.Success) return queryMatch.Groups[1].Value;

        return null;
    }

    public static string? ExtractGoogleDriveConfirmedUrl(string html, string fileId)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;

        // Method 1: Form with action containing download and hidden inputs
        var formMatch = Regex.Match(html, @"<form[^>]*action=""([^""]*download[^""]*)""[^>]*>", RegexOptions.IgnoreCase);
        if (formMatch.Success)
        {
            var action = formMatch.Groups[1].Value;
            var inputMatches = Regex.Matches(html, @"<input[^>]*name=""([^""]+)""[^>]*value=""([^""]*)""", RegexOptions.IgnoreCase);
            var queryParams = new List<string>();
            foreach (Match m in inputMatches)
            {
                queryParams.Add($"{Uri.EscapeDataString(m.Groups[1].Value)}={Uri.EscapeDataString(m.Groups[2].Value)}");
            }

            if (queryParams.Count > 0)
            {
                var separator = action.Contains('?') ? "&" : "?";
                return action + separator + string.Join("&", queryParams);
            }
            return action;
        }

        // Method 2: Link with id="uc-download-link"
        var linkMatch = Regex.Match(html, @"<a[^>]*id=""uc-download-link""[^>]*href=""([^""]+)""", RegexOptions.IgnoreCase);
        if (linkMatch.Success)
        {
            var href = WebUtility.HtmlDecode(linkMatch.Groups[1].Value);
            if (href.StartsWith("/"))
            {
                return "https://drive.google.com" + href;
            }
            return href;
        }

        // Method 3: Search for confirm= and export=download
        var confirmMatch = Regex.Match(html, @"href=""([^""]*confirm=([^&""\s]+)[^""]*)""", RegexOptions.IgnoreCase);
        if (confirmMatch.Success)
        {
            var href = WebUtility.HtmlDecode(confirmMatch.Groups[1].Value);
            if (href.StartsWith("/"))
            {
                return "https://drive.google.com" + href;
            }
            return href;
        }

        // Method 4: JavaScript token extraction
        var tokenMatch = Regex.Match(html, @"confirm=([a-zA-Z0-9_-]+)", RegexOptions.IgnoreCase);
        if (tokenMatch.Success)
        {
            var token = tokenMatch.Groups[1].Value;
            return $"https://drive.usercontent.google.com/download?id={fileId}&export=download&confirm={token}";
        }

        return null;
    }

    private static async Task<DownloadResolution?> ResolveGoogleDriveAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        var fileId = ExtractGoogleDriveFileId(input);
        if (string.IsNullOrWhiteSpace(fileId)) return null;

        var downloadUrl = $"https://drive.usercontent.google.com/download?id={fileId}&export=download&confirm=t";

        using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.Range = new RangeHeaderValue(0, 0);

        using var response = await client.SendAsync(
            req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new DownloadResolution(
                input.ToString(), downloadUrl, new[] { input.ToString(), downloadUrl },
                DownloadResolutionKind.Failed,
                "text/html", $"GoogleDrive_{fileId}", -1, false,
                Array.Empty<DownloadCandidate>(),
                "The requested file was not found on Google Drive (may be private or deleted).");
        }

        var contentType = response.Content.Headers.ContentType?.ToString() ?? "";
        var isHtml = contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase);

        // Case A: Directly downloadable (small file)
        if (!isHtml && ((int)response.StatusCode is 200 or 206))
        {
            var fileName = DownloadResolver.DispositionFileName(response) ?? $"GoogleDrive_{fileId}";
            var length = GetResponseContentLength(response);
            var acceptRanges = (int)response.StatusCode == 206 || response.Headers.AcceptRanges.Contains("bytes");
            var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? downloadUrl;

            return new DownloadResolution(
                input.ToString(), finalUrl, new[] { input.ToString(), finalUrl },
                DownloadResolutionKind.LandingResolved,
                contentType, fileName, length, acceptRanges,
                Array.Empty<DownloadCandidate>(),
                "Cloud storage resolved (Google Drive direct link).");
        }

        // Case B: Large file virus scan warning page (HTML)
        if (isHtml)
        {
            var html = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var confirmedUrl = ExtractGoogleDriveConfirmedUrl(html, fileId);
            if (!string.IsNullOrWhiteSpace(confirmedUrl))
            {
                using var confirmReq = new HttpRequestMessage(HttpMethod.Get, confirmedUrl);
                confirmReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                confirmReq.Headers.Range = new RangeHeaderValue(0, 0);

                using var confirmRes = await client.SendAsync(
                    confirmReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                if ((int)confirmRes.StatusCode is 200 or 206)
                {
                    var confirmedType = confirmRes.Content.Headers.ContentType?.ToString() ?? "";
                    if (!confirmedType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                    {
                        var fileName = DownloadResolver.DispositionFileName(confirmRes) ?? $"GoogleDrive_{fileId}";
                        var length = GetResponseContentLength(confirmRes);
                        var acceptRanges = (int)confirmRes.StatusCode == 206 || confirmRes.Headers.AcceptRanges.Contains("bytes");
                        var finalUrl = confirmRes.RequestMessage?.RequestUri?.ToString() ?? confirmedUrl;

                        return new DownloadResolution(
                            input.ToString(), finalUrl, new[] { input.ToString(), downloadUrl, finalUrl },
                            DownloadResolutionKind.LandingResolved,
                            confirmedType, fileName, length, acceptRanges,
                            Array.Empty<DownloadCandidate>(),
                            "Cloud storage resolved (Google Drive virus-scan bypass applied).");
                    }
                }
            }
        }

        return null;
    }

    #endregion

    #region Dropbox

    public static string? ExtractDropboxFileName(Uri uri)
    {
        var segments = uri.Segments;
        if (segments.Length > 0)
        {
            var last = Uri.UnescapeDataString(segments[^1].TrimEnd('/'));
            if (!string.IsNullOrWhiteSpace(last) && last.Contains('.'))
            {
                return DownloadResolver.SanitizeFileName(last);
            }
        }
        return null;
    }

    private static async Task<DownloadResolution?> ResolveDropboxAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        var inputStr = input.ToString();
        string directUrl;

        // If URL has dl=0, replace with dl=1
        if (inputStr.Contains("dl=0", StringComparison.OrdinalIgnoreCase))
        {
            directUrl = Regex.Replace(inputStr, @"([?&])dl=0", "$1dl=1", RegexOptions.IgnoreCase);
        }
        else if (inputStr.Contains("dl=1", StringComparison.OrdinalIgnoreCase))
        {
            directUrl = inputStr;
        }
        else
        {
            directUrl = inputStr.Contains('?') ? inputStr + "&dl=1" : inputStr + "?dl=1";
        }

        // Rewrite host to dl.dropboxusercontent.com
        var uriBuilder = new UriBuilder(directUrl);
        if (uriBuilder.Host.Equals("www.dropbox.com", StringComparison.OrdinalIgnoreCase)
            || uriBuilder.Host.Equals("dropbox.com", StringComparison.OrdinalIgnoreCase))
        {
            uriBuilder.Host = "dl.dropboxusercontent.com";
            directUrl = uriBuilder.Uri.ToString();
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, directUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.Range = new RangeHeaderValue(0, 0);

        using var response = await client.SendAsync(
            req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if ((int)response.StatusCode is 200 or 206)
        {
            var fileName = DownloadResolver.DispositionFileName(response)
                ?? ExtractDropboxFileName(input)
                ?? "dropbox_download";
            var length = GetResponseContentLength(response);
            var acceptRanges = (int)response.StatusCode == 206 || response.Headers.AcceptRanges.Contains("bytes");
            var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? directUrl;
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

            return new DownloadResolution(
                input.ToString(), finalUrl, new[] { input.ToString(), finalUrl },
                DownloadResolutionKind.LandingResolved,
                contentType, fileName, length, acceptRanges,
                Array.Empty<DownloadCandidate>(),
                "Cloud storage resolved (Dropbox direct link).");
        }

        return null;
    }

    #endregion

    #region MediaFire

    public static string? ExtractMediaFireDirectUrl(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;

        // Pattern 1: id="downloadButton" href="..."
        var m1 = Regex.Match(html, @"id=""downloadButton""[^>]*href=""([^""]+)""", RegexOptions.IgnoreCase);
        if (m1.Success && !string.IsNullOrWhiteSpace(m1.Groups[1].Value))
            return WebUtility.HtmlDecode(m1.Groups[1].Value);

        // Pattern 2: aria-label="Download file" href="..."
        var m2 = Regex.Match(html, @"aria-label=""Download file""[^>]*href=""([^""]+)""", RegexOptions.IgnoreCase);
        if (m2.Success && !string.IsNullOrWhiteSpace(m2.Groups[1].Value))
            return WebUtility.HtmlDecode(m2.Groups[1].Value);

        // Pattern 3: direct download\d*.mediafire.com link
        var m3 = Regex.Match(html, @"href=""(https?://download\d*\.mediafire\.com/[^""]+)""", RegexOptions.IgnoreCase);
        if (m3.Success && !string.IsNullOrWhiteSpace(m3.Groups[1].Value))
            return WebUtility.HtmlDecode(m3.Groups[1].Value);

        // Pattern 4: kNO = "https://download..."
        var m4 = Regex.Match(html, @"kNO\s*=\s*[""'](https?://download[^""']+)[""']", RegexOptions.IgnoreCase);
        if (m4.Success && !string.IsNullOrWhiteSpace(m4.Groups[1].Value))
            return m4.Groups[1].Value;

        return null;
    }

    private static async Task<DownloadResolution?> ResolveMediaFireAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        using var pageReq = new HttpRequestMessage(HttpMethod.Get, input);
        pageReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);

        using var pageRes = await client.SendAsync(pageReq, ct).ConfigureAwait(false);
        if (!pageRes.IsSuccessStatusCode) return null;

        var html = await pageRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(html)) return null;

        var directUrl = ExtractMediaFireDirectUrl(html);
        if (string.IsNullOrWhiteSpace(directUrl)) return null;

        using var probeReq = new HttpRequestMessage(HttpMethod.Get, directUrl);
        probeReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        probeReq.Headers.TryAddWithoutValidation("Referer", input.ToString());
        probeReq.Headers.Range = new RangeHeaderValue(0, 0);

        using var probeRes = await client.SendAsync(
            probeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if ((int)probeRes.StatusCode is 200 or 206)
        {
            var fileName = DownloadResolver.DispositionFileName(probeRes)
                ?? DownloadResolver.FileNameFromUrl(new Uri(directUrl))
                ?? "mediafire_download";
            var length = GetResponseContentLength(probeRes);
            var acceptRanges = (int)probeRes.StatusCode == 206 || probeRes.Headers.AcceptRanges.Contains("bytes");
            var finalUrl = probeRes.RequestMessage?.RequestUri?.ToString() ?? directUrl;
            var contentType = probeRes.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

            return new DownloadResolution(
                input.ToString(), finalUrl, new[] { input.ToString(), directUrl, finalUrl },
                DownloadResolutionKind.LandingResolved,
                contentType, fileName, length, acceptRanges,
                Array.Empty<DownloadCandidate>(),
                "Cloud storage resolved (MediaFire direct CDN link).");
        }

        return null;
    }

    #endregion

    #region OneDrive

    private static async Task<DownloadResolution?> ResolveOneDriveAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        var inputStr = input.ToString();
        string directUrl;

        if (input.Host.EndsWith("onedrive.live.com", StringComparison.OrdinalIgnoreCase))
        {
            if (inputStr.Contains("download=0", StringComparison.OrdinalIgnoreCase))
                directUrl = Regex.Replace(inputStr, @"([?&])download=0", "$1download=1", RegexOptions.IgnoreCase);
            else if (!inputStr.Contains("download=1", StringComparison.OrdinalIgnoreCase))
                directUrl = inputStr.Contains('?') ? inputStr + "&download=1" : inputStr + "?download=1";
            else
                directUrl = inputStr;
        }
        else
        {
            // For 1drv.ms short link, GET with redirect will lead to onedrive.live.com
            using var req = new HttpRequestMessage(HttpMethod.Get, input);
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);

            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var landingUri = res.RequestMessage?.RequestUri ?? input;
            var landingStr = landingUri.ToString();
            directUrl = landingStr.Contains('?') ? landingStr + "&download=1" : landingStr + "?download=1";
        }

        using var probeReq = new HttpRequestMessage(HttpMethod.Get, directUrl);
        probeReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        probeReq.Headers.Range = new RangeHeaderValue(0, 0);

        using var probeRes = await client.SendAsync(
            probeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if ((int)probeRes.StatusCode is 200 or 206)
        {
            var fileName = DownloadResolver.DispositionFileName(probeRes)
                ?? DownloadResolver.FileNameFromUrl(probeRes.RequestMessage?.RequestUri ?? new Uri(directUrl))
                ?? "onedrive_download";
            var length = GetResponseContentLength(probeRes);
            var acceptRanges = (int)probeRes.StatusCode == 206 || probeRes.Headers.AcceptRanges.Contains("bytes");
            var finalUrl = probeRes.RequestMessage?.RequestUri?.ToString() ?? directUrl;
            var contentType = probeRes.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

            return new DownloadResolution(
                input.ToString(), finalUrl, new[] { input.ToString(), directUrl, finalUrl },
                DownloadResolutionKind.LandingResolved,
                contentType, fileName, length, acceptRanges,
                Array.Empty<DownloadCandidate>(),
                "Cloud storage resolved (OneDrive direct link).");
        }

        return null;
    }

    #endregion

    #region pCloud

    public static string? ExtractPCloudCode(Uri uri)
    {
        if (uri is null) return null;

        // 1. Check query parameter: ?code=...
        var queryMatch = Regex.Match(uri.Query, @"[?&]code=([a-zA-Z0-9_-]+)", RegexOptions.IgnoreCase);
        if (queryMatch.Success && !string.IsNullOrWhiteSpace(queryMatch.Groups[1].Value))
        {
            return queryMatch.Groups[1].Value;
        }

        // 2. Check path segment: e.g. /publink/show?code=... or /show?code=... or /XYZ123abc
        var segments = uri.Segments;
        if (segments.Length > 0)
        {
            var last = Uri.UnescapeDataString(segments[^1].Trim('/'));
            if (last.Length >= 6 && Regex.IsMatch(last, @"^[a-zA-Z0-9_-]+$") && !last.Equals("show", StringComparison.OrdinalIgnoreCase))
            {
                return last;
            }
        }

        return null;
    }

    private static async Task<DownloadResolution?> ResolvePCloudAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        var code = ExtractPCloudCode(input);
        if (string.IsNullOrWhiteSpace(code)) return null;

        var apiEndpoints = new[]
        {
            $"https://api.pcloud.com/getpublinkdownload?code={Uri.EscapeDataString(code)}",
            $"https://eapi.pcloud.com/getpublinkdownload?code={Uri.EscapeDataString(code)}"
        };

        string? directUrl = null;
        string? fallbackFileName = null;

        foreach (var endpoint in apiEndpoints)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
                req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);

                using var res = await client.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) continue;

                var jsonStr = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(jsonStr);
                var root = doc.RootElement;
                if (root.TryGetProperty("result", out var resultProp) && resultProp.GetInt32() == 0)
                {
                    if (root.TryGetProperty("path", out var pathProp) &&
                        root.TryGetProperty("hosts", out var hostsProp) &&
                        hostsProp.ValueKind == JsonValueKind.Array &&
                        hostsProp.GetArrayLength() > 0)
                    {
                        var host = hostsProp[0].GetString();
                        var path = pathProp.GetString();
                        if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(path))
                        {
                            directUrl = $"https://{host}{path}";
                            var pathSegments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                            if (pathSegments.Length > 0)
                            {
                                fallbackFileName = Uri.UnescapeDataString(pathSegments[^1]);
                            }
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Try next endpoint (e.g. EU region)
            }
        }

        if (string.IsNullOrWhiteSpace(directUrl)) return null;

        using var probeReq = new HttpRequestMessage(HttpMethod.Get, directUrl);
        probeReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        probeReq.Headers.Range = new RangeHeaderValue(0, 0);

        using var probeRes = await client.SendAsync(
            probeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if ((int)probeRes.StatusCode is 200 or 206)
        {
            var fileName = DownloadResolver.DispositionFileName(probeRes)
                ?? fallbackFileName
                ?? DownloadResolver.FileNameFromUrl(new Uri(directUrl))
                ?? "pcloud_download";
            var length = GetResponseContentLength(probeRes);
            var acceptRanges = (int)probeRes.StatusCode == 206 || probeRes.Headers.AcceptRanges.Contains("bytes");
            var finalUrl = probeRes.RequestMessage?.RequestUri?.ToString() ?? directUrl;
            var contentType = probeRes.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

            return new DownloadResolution(
                input.ToString(), finalUrl, new[] { input.ToString(), directUrl, finalUrl },
                DownloadResolutionKind.LandingResolved,
                contentType, fileName, length, acceptRanges,
                Array.Empty<DownloadCandidate>(),
                "Cloud storage resolved (pCloud direct link).");
        }

        return null;
    }

    #endregion

    #region MEGA

    private static async Task<DownloadResolution?> ResolveMegaAsync(
        HttpClient client, Uri input, CancellationToken ct)
    {
        if (!MegaClient.TryParseMegaUrl(input, out var link))
            return null;

        try
        {
            if (link.HasSingleNode)
            {
                var file = await MegaClient.ResolveFileAsync(client, link, ct).ConfigureAwait(false);
                var mime = MegaClient.GuessMimeType(file.FileName) ?? "application/octet-stream";
                return new DownloadResolution(
                    input.ToString(), file.CanonicalUrl, new[] { input.ToString(), file.CanonicalUrl },
                    DownloadResolutionKind.LandingResolved,
                    mime, file.FileName, file.Size, true,
                    Array.Empty<DownloadCandidate>(),
                    "Cloud storage resolved (MEGA decrypted metadata).");
            }

            var folder = await MegaClient.ResolveFolderAsync(client, link, ct).ConfigureAwait(false);
            if (folder.Files.Count == 0)
            {
                return new DownloadResolution(
                    input.ToString(), link.CanonicalUrl, new[] { input.ToString() },
                    DownloadResolutionKind.Failed,
                    "text/html", folder.FolderName, -1, false,
                    Array.Empty<DownloadCandidate>(),
                    $"MEGA folder '{folder.FolderName}' does not contain any downloadable files.");
            }

            if (folder.Files.Count == 1 && !link.AsZip)
            {
                var only = folder.Files[0];
                var mime = MegaClient.GuessMimeType(only.FileName) ?? "application/octet-stream";
                return new DownloadResolution(
                    input.ToString(), only.CanonicalUrl, new[] { input.ToString(), only.CanonicalUrl },
                    DownloadResolutionKind.LandingResolved,
                    mime, only.FileName, only.Size, true,
                    Array.Empty<DownloadCandidate>(),
                    "Cloud storage resolved (MEGA folder single file).");
            }

            var candidates = folder.Files.Select(f => new DownloadCandidate(
                f.CanonicalUrl,
                f.RelativePath,
                HasDownloadAttribute: true,
                Score: 100,
                Verified: true,
                ContentType: MegaClient.GuessMimeType(f.FileName),
                ContentLength: f.Size)).ToList();

            var totalBytes = folder.Files.Sum(f => Math.Max(f.Size, 0L));
            var displayName = link.AsZip
                ? (folder.FolderName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? folder.FolderName
                    : folder.FolderName + ".zip")
                : folder.FolderName;

            return new DownloadResolution(
                input.ToString(), link.CanonicalUrl, new[] { input.ToString() },
                DownloadResolutionKind.Ambiguous,
                link.AsZip ? "application/zip" : "inode/directory",
                displayName,
                totalBytes,
                !link.AsZip,
                candidates,
                $"Cloud storage (MEGA folder '{folder.FolderName}' · {folder.Files.Count} files).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DownloadResolution(
                input.ToString(), link.CanonicalUrl, new[] { input.ToString() },
                DownloadResolutionKind.Failed,
                "text/html", $"mega_{link.RootId}", -1, false,
                Array.Empty<DownloadCandidate>(),
                ex.Message);
        }
    }

    #endregion

    private static long GetResponseContentLength(HttpResponseMessage response)
    {
        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange is { HasLength: true, Length: long total } && total > 0)
            return total;
        if (response.Content.Headers.ContentLength is long cl && cl > 0)
            return cl;
        return -1;
    }
}
