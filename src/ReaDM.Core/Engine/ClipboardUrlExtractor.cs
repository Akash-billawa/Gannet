using System;
using System.Text.RegularExpressions;

namespace ReaDM.Core.Engine;

// Clipboard text is arbitrary: prose, code, passwords, chat messages. The
// clipboard monitor only ever asks about the first absolute http(s) URL in it,
// so extraction is a pure function that can be proven without WPF. Only http
// and https are accepted because the automatic-capture policy deliberately
// excludes ftp/file URLs (manual intake still supports them).
public static class ClipboardUrlExtractor
{
    // The match stops at whitespace and at characters that usually delimit a
    // URL in prose or markup. A 300 ms timeout keeps a pathological clipboard
    // string from stalling the UI thread.
    private static readonly Regex UrlRegex = new(
        "https?://[^\\s\"'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(300));

    // Trailing sentence punctuation is kept out of the resulting URL. '>' and
    // quotes cannot appear in the match at all, but trimming them again keeps
    // this method correct if the pattern ever widens.
    private static readonly char[] TrailingTrim = { '.', ',', ';', ')', '>', '\'', '"' };

    /// <summary>
    /// Finds the first absolute http(s) URL in <paramref name="text"/>.
    /// Returns false for null/blank text, text without a supported scheme,
    /// malformed URLs, and regex timeouts.
    /// </summary>
    public static bool TryExtractFirst(string? text, out string url)
    {
        url = string.Empty;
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
}
