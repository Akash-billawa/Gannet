using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Engine;

/// <summary>
/// Validates HTTP responses and downloaded files to prevent false download completions.
/// Detects proxy error pages (e.g. Burp Suite, Fiddler, Squid), gateway failures (502, 504),
/// and content-type mismatches (e.g. HTML error received when binary is expected), while
/// preserving legitimate HTML downloads.
/// </summary>
public static class DownloadResponseValidator
{
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Images
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tiff", ".ico", ".svgz",
        // Video
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".ts", ".m4v", ".3gp",
        // Audio
        ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg", ".opus", ".wma",
        // Archives & Disk Images
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".img",
        // Documents (non-HTML)
        ".pdf", ".epub", ".docx", ".xlsx", ".pptx",
        // Executables & Installers
        ".exe", ".msi", ".dll", ".bin", ".dmg", ".apk", ".deb", ".rpm"
    };

    /// <summary>
    /// Checks whether the provided text contains recognizable proxy error signatures.
    /// </summary>
    public static bool IsProxyError(string bodyOrSnippet, out string? reason)
    {
        reason = null;
        if (string.IsNullOrWhiteSpace(bodyOrSnippet)) return false;

        // Burp Suite proxy errors
        if (bodyOrSnippet.Contains("Invalid client request received", StringComparison.OrdinalIgnoreCase)
            || bodyOrSnippet.Contains("try enabling invisible proxy support", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Proxy error: Burp Suite rejected the request (First line did not contain an absolute URL / invisible proxy required).";
            return true;
        }

        if (bodyOrSnippet.Contains("Burp Suite", StringComparison.OrdinalIgnoreCase)
            && (bodyOrSnippet.Contains("proxy", StringComparison.OrdinalIgnoreCase)
                || bodyOrSnippet.Contains("error", StringComparison.OrdinalIgnoreCase)
                || bodyOrSnippet.Contains("invalid", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "Proxy error: Burp Suite error response received.";
            return true;
        }

        // Fiddler proxy errors
        if (bodyOrSnippet.Contains("[Fiddler]", StringComparison.OrdinalIgnoreCase)
            && (bodyOrSnippet.Contains("connection to", StringComparison.OrdinalIgnoreCase)
                || bodyOrSnippet.Contains("failed", StringComparison.OrdinalIgnoreCase)
                || bodyOrSnippet.Contains("DNS Lookup Failed", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "Proxy error: Fiddler proxy reported a connection or lookup failure.";
            return true;
        }

        // Squid proxy errors
        if (bodyOrSnippet.Contains("The following error was encountered while trying to retrieve the URL", StringComparison.OrdinalIgnoreCase)
            || (bodyOrSnippet.Contains("Squid", StringComparison.OrdinalIgnoreCase)
                && bodyOrSnippet.Contains("ERROR: The requested URL could not be retrieved", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "Proxy error: Squid proxy reported an error retrieving the URL.";
            return true;
        }

        // Generic gateway error pages returned inside 200 OK
        if (IsHtmlDocument(bodyOrSnippet))
        {
            if (Regex.IsMatch(bodyOrSnippet, @"<title>\s*(?:502\s+Bad\s+Gateway|504\s+Gateway\s+Time-?out|400\s+Bad\s+Request|403\s+Forbidden|500\s+Internal\s+Server\s+Error|Error\s+404)\s*</title>", RegexOptions.IgnoreCase)
                || Regex.IsMatch(bodyOrSnippet, @"<h1[^>]*>\s*(?:502\s+Bad\s+Gateway|504\s+Gateway\s+Time-?out|400\s+Bad\s+Request|403\s+Forbidden|500\s+Internal\s+Server\s+Error)\s*</h1>", RegexOptions.IgnoreCase))
            {
                reason = "Gateway error: Received HTML error page from server or gateway.";
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether an HTML response was incorrectly returned for a requested binary file.
    /// Preserves legitimate HTML file downloads.
    /// </summary>
    public static bool IsHtmlErrorForBinary(string fileNameOrPath, string? contentType, byte[] initialBytes, out string? reason)
    {
        reason = null;
        var ext = Path.GetExtension(fileNameOrPath);
        if (string.IsNullOrEmpty(ext)) return false;

        // If the expected file is explicitly HTML, legitimate HTML is preserved
        if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".xhtml", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Only enforce for known binary formats
        if (!BinaryExtensions.Contains(ext)) return false;

        var textSnippet = Encoding.UTF8.GetString(initialBytes, 0, Math.Min(initialBytes.Length, 4096));

        // Check if content is HTML
        var hasHtmlHeader = contentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true;
        var isHtmlContent = IsHtmlDocument(textSnippet);

        if (hasHtmlHeader || isHtmlContent)
        {
            // First check if it matches a proxy error signature
            if (IsProxyError(textSnippet, out var proxyReason))
            {
                reason = proxyReason;
                return true;
            }

            reason = $"Server returned an HTML error page instead of the requested binary file ({ext}).";
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates a completed file on disk before marking a download as Completed.
    /// </summary>
    public static bool ValidateDownloadedFile(string targetPath, string fileName, string? category, out string? error)
    {
        error = null;
        if (!File.Exists(targetPath))
        {
            error = "Target file does not exist on disk.";
            return false;
        }

        var fi = new FileInfo(targetPath);
        if (fi.Length == 0)
        {
            error = "Downloaded file is empty (0 bytes).";
            return false;
        }

        // Read initial chunk (up to 8 KB) to inspect header
        var buffer = new byte[Math.Min(fi.Length, 8192)];
        try
        {
            using var fs = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var read = fs.Read(buffer, 0, buffer.Length);
            if (read > 0)
            {
                var text = Encoding.UTF8.GetString(buffer, 0, read);

                // 1. Detect proxy error pages
                if (IsProxyError(text, out var proxyReason))
                {
                    error = proxyReason;
                    return false;
                }

                // 2. Detect HTML error returned for binary files (only for files under 256 KB)
                if (fi.Length < (256 << 10) && IsHtmlErrorForBinary(fileName, null, buffer, out var htmlReason))
                {
                    error = htmlReason;
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            error = $"Failed to validate file: {ex.Message}";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validates an HTTP response before or during download processing.
    /// </summary>
    public static bool ValidateHttpResponse(HttpResponseMessage response, string requestedNameOrUrl, out string? error)
    {
        error = null;
        var status = (int)response.StatusCode;

        if (status is 502)
        {
            error = "IPFS gateway or upstream server returned 502 Bad Gateway.";
            return false;
        }
        if (status is 504)
        {
            error = "IPFS gateway or upstream server timed out (504 Gateway Timeout).";
            return false;
        }
        if (status is 404)
        {
            error = "Content not found on gateway or server (404 Not Found).";
            return false;
        }
        if (status is 400)
        {
            error = "Request rejected by gateway or proxy (400 Bad Request).";
            return false;
        }
        if (status is 403)
        {
            error = "Access forbidden by gateway or server (403 Forbidden).";
            return false;
        }
        if (status is < 200 or > 299)
        {
            error = $"Server returned HTTP error status {status} ({response.ReasonPhrase}).";
            return false;
        }

        var contentType = response.Content.Headers.ContentType?.MediaType;
        var ext = Path.GetExtension(requestedNameOrUrl);
        if (BinaryExtensions.Contains(ext) && contentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            error = $"Gateway or server returned text/html instead of requested {ext} file.";
            return false;
        }

        return true;
    }

    private static bool IsHtmlDocument(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.TrimStart();
        return trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase);
    }
}
