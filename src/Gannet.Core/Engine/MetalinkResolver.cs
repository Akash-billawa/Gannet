using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Gannet.Core.Engine;

public sealed record MetalinkFileEntry(
    string FileName,
    long Size,
    IReadOnlyList<string> Mirrors,
    string? Sha256,
    string? Sha1,
    string? Md5);

public sealed record MetalinkDocument(
    string? Generator,
    IReadOnlyList<MetalinkFileEntry> Files);

/// <summary>
/// Parser and resolver for RFC 5854 Metalink 4.0 (.meta4) and Metalink 3.0 (.metalink) files.
/// Metalink enables accelerated swarm downloads by coordinating multi-connection range
/// downloads across multiple distributed mirrors with automatic cryptographic verification.
/// </summary>
public static class MetalinkResolver
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

    private const int MaxMetalinkSizeBytes = 2 << 20; // 2 MiB safety limit for XML

    public static bool IsMetalink(Uri uri, string? contentType = null)
    {
        if (uri is null) return false;

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is "metalink" or "metalink4") return true;

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            var media = contentType.Split(';')[0].Trim().ToLowerInvariant();
            if (media is "application/metalink4+xml" or "application/metalink+xml") return true;
        }

        var path = uri.AbsolutePath.ToLowerInvariant();
        return path.EndsWith(".meta4") || path.EndsWith(".metalink");
    }

    /// <summary>
    /// Parses Metalink 4.0 (RFC 5854) or Metalink 3.0 XML with XXE protections.
    /// </summary>
    public static bool TryParse(string xmlContent, out MetalinkDocument? doc, out string? error)
    {
        doc = null;
        error = null;
        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            error = "Metalink document is empty.";
            return false;
        }

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxMetalinkSizeBytes
            };

            using var stringReader = new StringReader(xmlContent);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            var xdoc = XDocument.Load(xmlReader);
            var root = xdoc.Root;
            if (root is null || !root.Name.LocalName.Equals("metalink", StringComparison.OrdinalIgnoreCase))
            {
                error = "XML does not contain a root <metalink> element.";
                return false;
            }

            var files = new List<MetalinkFileEntry>();

            // Metalink 4.0 (RFC 5854): <file> direct children of <metalink>
            // Metalink 3.0: <file> children of <files>
            var fileElements = root.Elements().Where(e => e.Name.LocalName.Equals("file", StringComparison.OrdinalIgnoreCase))
                .Concat(root.Elements().Where(e => e.Name.LocalName.Equals("files", StringComparison.OrdinalIgnoreCase))
                    .Elements().Where(e => e.Name.LocalName.Equals("file", StringComparison.OrdinalIgnoreCase)));

            foreach (var fileElem in fileElements)
            {
                var nameAttr = fileElem.Attribute("name")?.Value?.Trim();
                var identityElem = fileElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("identity", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
                var fileName = !string.IsNullOrWhiteSpace(nameAttr) ? nameAttr : identityElem ?? "download";
                fileName = DownloadResolver.SanitizeFileName(Path.GetFileName(fileName));

                var sizeStr = fileElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("size", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
                long.TryParse(sizeStr, out var size);

                string? sha256 = null;
                string? sha1 = null;
                string? md5 = null;

                // Hashes: direct <hash> elements (Metalink 4) or inside <verification> (Metalink 3)
                var hashElements = fileElem.Elements().Where(e => e.Name.LocalName.Equals("hash", StringComparison.OrdinalIgnoreCase))
                    .Concat(fileElem.Elements().Where(e => e.Name.LocalName.Equals("verification", StringComparison.OrdinalIgnoreCase))
                        .Elements().Where(e => e.Name.LocalName.Equals("hash", StringComparison.OrdinalIgnoreCase)));

                foreach (var hashElem in hashElements)
                {
                    var typeAttr = hashElem.Attribute("type")?.Value?.Trim().ToLowerInvariant() ?? "";
                    var hashVal = hashElem.Value?.Trim().ToLowerInvariant();
                    if (string.IsNullOrWhiteSpace(hashVal)) continue;

                    if (typeAttr is "sha-256" or "sha256") sha256 = hashVal;
                    else if (typeAttr is "sha-1" or "sha1") sha1 = hashVal;
                    else if (typeAttr is "md5") md5 = hashVal;
                }

                // URLs: direct <url> elements (Metalink 4) or inside <resources> (Metalink 3)
                var urlElements = fileElem.Elements().Where(e => e.Name.LocalName.Equals("url", StringComparison.OrdinalIgnoreCase))
                    .Concat(fileElem.Elements().Where(e => e.Name.LocalName.Equals("resources", StringComparison.OrdinalIgnoreCase))
                        .Elements().Where(e => e.Name.LocalName.Equals("url", StringComparison.OrdinalIgnoreCase)));

                var mirrorCandidates = new List<(string url, int priority)>();
                foreach (var urlElem in urlElements)
                {
                    var urlText = urlElem.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(urlText)) continue;
                    if (!urlText.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                        && !urlText.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        && !urlText.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Metalink 4: priority (1 = highest)
                    // Metalink 3: preference (100 = highest)
                    var prioAttr = urlElem.Attribute("priority")?.Value?.Trim();
                    var prefAttr = urlElem.Attribute("preference")?.Value?.Trim();

                    var priority = 100;
                    if (int.TryParse(prioAttr, out var p)) priority = p;
                    else if (int.TryParse(prefAttr, out var pref)) priority = 1000 - pref; // Invert preference to priority

                    mirrorCandidates.Add((urlText, priority));
                }

                var sortedMirrors = mirrorCandidates
                    .OrderBy(m => m.priority)
                    .Select(m => m.url)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (sortedMirrors.Count > 0)
                {
                    files.Add(new MetalinkFileEntry(fileName ?? "download", size, sortedMirrors, sha256, sha1, md5));
                }
            }

            if (files.Count == 0)
            {
                error = "Metalink file does not contain any valid download mirrors.";
                return false;
            }

            doc = new MetalinkDocument(root.Element("generator")?.Value, files);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse Metalink XML: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Fetches and resolves a Metalink descriptor into a verified multi-mirror download resolution.
    /// </summary>
    public static async Task<DownloadResolution> ResolveAsync(
        HttpClient client,
        Uri input,
        CancellationToken ct = default)
    {
        string xmlContent;
        if (input.IsFile && File.Exists(input.LocalPath))
        {
            xmlContent = await File.ReadAllTextAsync(input.LocalPath, ct).ConfigureAwait(false);
        }
        else
        {
            // Normalize metalink:// to https://
            var fetchUrl = input.OriginalString;
            if (fetchUrl.StartsWith("metalink4://", StringComparison.OrdinalIgnoreCase))
                fetchUrl = "https://" + fetchUrl["metalink4://".Length..];
            else if (fetchUrl.StartsWith("metalink://", StringComparison.OrdinalIgnoreCase))
                fetchUrl = "https://" + fetchUrl["metalink://".Length..];

            using var req = new HttpRequestMessage(HttpMethod.Get, fetchUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            req.Headers.TryAddWithoutValidation("Accept", "application/metalink4+xml, application/metalink+xml, application/xml, text/xml");

            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return new DownloadResolution(
                    input.OriginalString, input.OriginalString, new[] { input.OriginalString },
                    DownloadResolutionKind.Failed, null, null, -1, false,
                    Array.Empty<DownloadCandidate>(),
                    $"Failed to retrieve Metalink descriptor: HTTP {(int)res.StatusCode} ({res.ReasonPhrase}).");
            }

            xmlContent = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }

        if (!TryParse(xmlContent, out var doc, out var parseError) || doc is null || doc.Files.Count == 0)
        {
            return new DownloadResolution(
                input.OriginalString, input.OriginalString, new[] { input.OriginalString },
                DownloadResolutionKind.Failed, null, null, -1, false,
                Array.Empty<DownloadCandidate>(),
                parseError ?? "Invalid Metalink specification.");
        }

        // Use the first file in the Metalink collection (multi-file Metalinks default to primary file)
        var targetFile = doc.Files[0];
        var primaryMirror = targetFile.Mirrors[0];

        // Probe primary mirror to ensure byte-range capability
        var acceptRanges = true;
        try
        {
            using var probeReq = new HttpRequestMessage(HttpMethod.Get, primaryMirror);
            probeReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            probeReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);

            using var probeRes = await client.SendAsync(probeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            acceptRanges = (int)probeRes.StatusCode == 206 || probeRes.Headers.AcceptRanges.Contains("bytes");
        }
        catch
        {
            // Fall back to true (multi-connection range enabled)
            acceptRanges = true;
        }

        var mirrorHosts = targetFile.Mirrors
            .Select(m => Uri.TryCreate(m, UriKind.Absolute, out var u) ? u.Host : m)
            .Distinct()
            .Take(3)
            .ToList();
        var mirrorSummary = string.Join(", ", mirrorHosts);
        if (targetFile.Mirrors.Count > 3) mirrorSummary += $", +{targetFile.Mirrors.Count - 3} more";

        var hashNote = !string.IsNullOrEmpty(targetFile.Sha256) ? ", SHA-256 verified" : "";

        return new DownloadResolution(
            input.OriginalString, primaryMirror, targetFile.Mirrors,
            DownloadResolutionKind.LandingResolved,
            "application/octet-stream", targetFile.FileName, targetFile.Size > 0 ? targetFile.Size : -1, acceptRanges,
            Array.Empty<DownloadCandidate>(),
            $"Metalink swarm resolved ({targetFile.Mirrors.Count} mirrors: {mirrorSummary}{hashNote}).",
            IsMetalink: true,
            MetalinkMirrors: targetFile.Mirrors,
            MetalinkHashSha256: targetFile.Sha256);
    }
}
