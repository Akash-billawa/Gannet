using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Gannet.Core.Engine;

// Resolves IPFS (InterPlanetary File System) content-addressed URIs (ipfs:// and ipns://)
// as well as IPFS gateway URLs into accelerated, resumable multi-connection HTTP downloads.
public static class IpfsGatewayResolver
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

    // Fast, publicly accessible decentralized IPFS gateways
    public static readonly IReadOnlyList<string> PublicGateways = new[]
    {
        "https://ipfs.io/ipfs/",
        "https://dweb.link/ipfs/",
        "https://cloudflare-ipfs.com/ipfs/",
        "https://gateway.pinata.cloud/ipfs/",
        "https://4everland.io/ipfs/"
    };

    // Regex validating CIDv0 (Qm... 46 chars Base58btc) and CIDv1 (baf... base32)
    private static readonly Regex CidV0Regex = new(
        @"^Qm[1-9A-HJ-NP-Za-km-z]{44}$",
        RegexOptions.Compiled);

    private static readonly Regex CidV1Regex = new(
        @"^baf[a-z0-9]{29,}$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Determines if a URI is an IPFS URI (ipfs://, ipns://, or HTTP gateway URL)
    public static bool IsIpfs(Uri uri, out string? cid, out string? subpath)
    {
        cid = null;
        subpath = null;
        if (uri is null) return false;

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is "ipfs" or "ipns")
        {
            // Use OriginalString to preserve Base58btc case-sensitivity in CIDv0 (e.g. Qm...)
            var raw = uri.OriginalString;
            var match = Regex.Match(raw, @"^ip[fn]s://([^/?#]+)(?:/([^?#]*))?", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var candidate = match.Groups[1].Value.Trim();
                if (IsValidCidOrPeerId(candidate))
                {
                    cid = CanonicalizeCid(candidate);
                    subpath = match.Groups[2].Success && !string.IsNullOrWhiteSpace(match.Groups[2].Value)
                        ? "/" + match.Groups[2].Value.Trim()
                        : "";
                    return true;
                }
            }
        }

        if (scheme is "http" or "https")
        {
            var raw = uri.OriginalString;
            var match = Regex.Match(raw, @"/ip[fn]s/([^/?#]+)(?:/([^?#]*))?", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var candidate = match.Groups[1].Value.Trim();
                if (IsValidCidOrPeerId(candidate))
                {
                    cid = CanonicalizeCid(candidate);
                    subpath = match.Groups[2].Success && !string.IsNullOrWhiteSpace(match.Groups[2].Value)
                        ? "/" + match.Groups[2].Value.Trim()
                        : "";
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsValidCidOrPeerId(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        // CIDv0: starts with Qm, 46 characters, case-sensitive Base58btc
        if (value.StartsWith("Qm") && value.Length == 46 && CidV0Regex.IsMatch(value)) return true;
        // CIDv1: starts with baf, Base32
        if (value.StartsWith("baf", StringComparison.OrdinalIgnoreCase) && value.Length >= 32 && CidV1Regex.IsMatch(value)) return true;
        // IPNS peer ID: starts with k51
        if (value.StartsWith("k51", StringComparison.OrdinalIgnoreCase) && value.Length >= 10) return true;
        // IPNS DNSLink domain (e.g. ipfs.io, en.wikipedia-on-ipfs.org)
        if (value.Contains('.') && !value.Contains('/') && !value.Contains('?')) return true;
        return false;
    }

    /// <summary>
    /// Applies CID-specific canonicalization: preserves CIDv0 (Base58btc) verbatim,
    /// and canonicalizes CIDv1 (Base32) to lowercase.
    /// </summary>
    public static string CanonicalizeCid(string cid)
    {
        if (string.IsNullOrWhiteSpace(cid)) return cid;
        // CIDv0 must preserve exact casing
        if (cid.StartsWith("Qm") && cid.Length == 46) return cid;
        // CIDv1 base32 is canonically lowercase
        if (cid.StartsWith("baf", StringComparison.OrdinalIgnoreCase)) return cid.ToLowerInvariant();
        return cid;
    }

    // Resolves an IPFS URI by probing gateways and returning verified download metadata
    public static async Task<DownloadResolution> ResolveAsync(
        HttpClient client,
        Uri input,
        CancellationToken ct = default)
    {
        if (!IsIpfs(input, out var cid, out var subpath) || string.IsNullOrWhiteSpace(cid))
        {
            return new DownloadResolution(
                input.OriginalString, input.OriginalString, new[] { input.OriginalString },
                DownloadResolutionKind.Failed, null, null, -1, false,
                Array.Empty<DownloadCandidate>(),
                "Invalid IPFS URI or missing Content Identifier (CID). CIDv0 must be a 46-character Base58 string starting with Qm.");
        }

        var isIpns = string.Equals(input.Scheme, "ipns", StringComparison.OrdinalIgnoreCase)
            || input.AbsolutePath.StartsWith("/ipns/", StringComparison.OrdinalIgnoreCase);

        var prefix = isIpns ? "/ipns/" : "/ipfs/";
        var defaultFileName = DeriveDefaultFileName(cid, subpath);

        // Build list of public gateway candidates (never hardcode 127.0.0.1:8080)
        var candidateGateways = new List<string>();
        foreach (var gw in PublicGateways)
        {
            var baseGw = isIpns ? gw.Replace("/ipfs/", "/ipns/") : gw;
            candidateGateways.Add(baseGw);
        }

        // Probe gateways to find the fastest answering node
        var probeTasks = candidateGateways.Select(async gw =>
        {
            var candidateUrl = gw.TrimEnd('/') + "/" + cid + (string.IsNullOrEmpty(subpath) ? "" : subpath);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(6)); // Fast timeout per gateway probe

                using var req = new HttpRequestMessage(HttpMethod.Get, candidateUrl);
                req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                req.Headers.Range = new RangeHeaderValue(0, 0); // Byte probe

                using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                if ((int)res.StatusCode is 200 or 206)
                {
                    var candidateHost = new Uri(candidateUrl).Host;
                    var contentType = res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

                    // Validate that the response is not an HTML error or proxy error page
                    if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                    {
                        var subExt = Path.GetExtension(subpath ?? "");
                        if (!string.IsNullOrEmpty(subExt)
                            && !subExt.Equals(".html", StringComparison.OrdinalIgnoreCase)
                            && !subExt.Equals(".htm", StringComparison.OrdinalIgnoreCase))
                        {
                            // Binary file expected, but HTML error returned: reject this gateway
                            return new ProbeResult(false, candidateUrl, defaultFileName, -1, false, null, "");
                        }

                        // Inspect body snippet for proxy errors (Burp Suite, Squid, Fiddler, etc.)
                        try
                        {
                            await using var snippetStream = await res.Content.ReadAsStreamAsync().ConfigureAwait(false);
                            var snippetBuffer = new byte[2048];
                            var snippetRead = await snippetStream.ReadAsync(snippetBuffer, 0, snippetBuffer.Length).ConfigureAwait(false);
                            if (snippetRead > 0)
                            {
                                var snippetText = Encoding.UTF8.GetString(snippetBuffer, 0, snippetRead);
                                if (DownloadResponseValidator.IsProxyError(snippetText, out _))
                                {
                                    return new ProbeResult(false, candidateUrl, defaultFileName, -1, false, null, "");
                                }
                            }
                        }
                        catch
                        {
                            // Ignore read error; gateway rejected if error occurs
                        }
                    }

                    var length = GetResponseContentLength(res);
                    var dispositionName = DownloadResolver.DispositionFileName(res);
                    var acceptRanges = (int)res.StatusCode == 206 || res.Headers.AcceptRanges.Contains("bytes");
                    var finalUrl = res.RequestMessage?.RequestUri?.ToString() ?? candidateUrl;

                    return new ProbeResult(true, finalUrl, dispositionName ?? defaultFileName, length, acceptRanges, contentType, candidateHost);
                }
            }
            catch
            {
                // Gateway failed or timed out; ignore and allow other gateways
            }
            return new ProbeResult(false, candidateUrl, defaultFileName, -1, false, null, "");
        }).ToList();

        // Race the gateway probes
        while (probeTasks.Count > 0)
        {
            var completed = await Task.WhenAny(probeTasks).ConfigureAwait(false);
            probeTasks.Remove(completed);

            var probeResult = await completed.ConfigureAwait(false);
            if (probeResult.Success)
            {
                return new DownloadResolution(
                    input.OriginalString, probeResult.FinalUrl, new[] { input.OriginalString, probeResult.FinalUrl },
                    DownloadResolutionKind.LandingResolved,
                    probeResult.ContentType, probeResult.FileName, probeResult.ContentLength, probeResult.AcceptRanges,
                    Array.Empty<DownloadCandidate>(),
                    $"IPFS content resolved via {probeResult.GatewayHost} (CID: {cid}).",
                    IsIpfs: true,
                    IpfsCid: cid);
            }
        }

        // Fallback: If live racing probes timed out, default to primary public gateway
        var fallbackUrl = "https://ipfs.io" + prefix + cid + (string.IsNullOrEmpty(subpath) ? "" : subpath);
        return new DownloadResolution(
            input.OriginalString, fallbackUrl, new[] { input.OriginalString, fallbackUrl },
            DownloadResolutionKind.LandingResolved,
            "application/octet-stream", defaultFileName, -1, true,
            Array.Empty<DownloadCandidate>(),
            $"IPFS content routed to primary gateway (CID: {cid}).",
            IsIpfs: true,
            IpfsCid: cid);
    }

    public static string DeriveDefaultFileName(string cid, string? subpath)
    {
        if (!string.IsNullOrWhiteSpace(subpath))
        {
            var segments = subpath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 0)
            {
                var candidate = Uri.UnescapeDataString(segments[^1]);
                var sanitized = DownloadResolver.SanitizeFileName(candidate);
                if (!string.IsNullOrEmpty(sanitized)) return sanitized;
            }
        }

        var shortCid = cid.Length > 16 ? cid[..16] : cid;
        return $"ipfs_{shortCid}";
    }

    private static long GetResponseContentLength(HttpResponseMessage response)
    {
        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange is { HasLength: true, Length: long total } && total > 0)
            return total;
        if (response.Content.Headers.ContentLength is long cl && cl > 0)
            return cl;
        return -1;
    }

    private sealed record ProbeResult(
        bool Success,
        string FinalUrl,
        string FileName,
        long ContentLength,
        bool AcceptRanges,
        string? ContentType,
        string GatewayHost);
}
