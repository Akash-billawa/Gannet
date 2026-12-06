using System;
using System.Text.RegularExpressions;

namespace Gannet.Core.Engine;

// Clipboard text is arbitrary: prose, code, passwords, chat messages. The
// clipboard monitor only ever asks about the first downloadable link in it,
// so extraction is a pure function that can be proven without WPF. http,
// https and magnet are supported (ftp/file URLs are deliberately refused).
public static class ClipboardUrlExtractor
{
    // The match stops at whitespace and at characters that usually delimit a
    // URL in prose or markup. A 300 ms timeout keeps a pathological clipboard
    // string from stalling the UI thread.
    private static readonly Regex UrlRegex = new(
        "https?://[^\\s\"'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(300));

    // Magnet URIs carry the infohash, optional display name, optional exact
    // length and trackers. They contain no http-style URL characters so a
    // dedicated matcher wins them cleanly over the http(s) pattern.
    private static readonly Regex MagnetRegex = new(
        "magnet:\\?[^\\s\"'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(300));

    // Trailing sentence punctuation is kept out of the resulting URL. '>' and
    // quotes cannot appear in the match at all, but trimming them again keeps
    // this method correct if the pattern ever widens.
    private static readonly char[] TrailingTrim = { '.', ',', ';', ')', '>', '\'', '"' };

    /// <summary>
    /// Finds the first downloadable link (magnet or http/https) in <paramref name="text"/>.
    /// Returns false for null/blank text, text without a supported scheme,
    /// malformed URLs, and regex timeouts.
    /// </summary>
    public static bool TryExtractFirst(string? text, out string url)
    {
        url = string.Empty;
        if (TryExtractMagnet(text, out var magnet))
        {
            url = magnet;
            return true;
        }
        if (string.IsNullOrWhiteSpace(text)) return false;

        Match match;
        try
        {
            match = UrlRegex.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!match.Success) return false;
        var candidate = match.Value.TrimEnd(TrailingTrim);
        if (candidate.Length == 0
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        url = uri.AbsoluteUri;
        return true;
    }

    // Magnets may not contain any of the whiteSpace/quote characters that
    // delimit a URL in prose/markup. Match is greedy but capped by Regex
    // timeout; whatever follows is trimmed to safe magnet characters.
    public static bool TryExtractMagnet(string? text, out string url)
    {
        url = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;

        Match match;
        try
        {
            match = MagnetRegex.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!match.Success) return false;
        var candidate = match.Value.TrimEnd(TrailingTrim);
        if (candidate.Length == 0) return false;
        // Sharp validation of the magnet payload = btih parsing even for the
        // extractor gate; drop malformed payloads rather than hand them on.
        if (!MagnetLink.TryParse(candidate, out var info, out _))
        {
            return false;
        }
        url = candidate;
        return true;
    }
}
