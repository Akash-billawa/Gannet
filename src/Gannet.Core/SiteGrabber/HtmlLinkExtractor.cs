namespace Gannet.Core.SiteGrabber;

/// <summary>Linear-time, zero-backtracking HTML link scanner (no regex).</summary>
public static class HtmlLinkExtractor
{
    public static IReadOnlyList<ExtractedLink> Extract(string html, Uri documentUri)
    {
        var result = new List<ExtractedLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var effectiveBase = documentUri;
        var i = 0;

        while (i < html.Length)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0) break;
            if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = end < 0 ? html.Length : end + 3;
                continue;
            }
            var gt = html.IndexOf('>', lt + 1);
            if (gt < 0) break;
            var tag = html[(lt + 1)..gt].TrimStart('/').Trim();
            var nameEnd = 0;
            while (nameEnd < tag.Length && !char.IsWhiteSpace(tag[nameEnd]) && tag[nameEnd] != '/') nameEnd++;
            var name = tag[..nameEnd].ToLowerInvariant();
            var attributes = tag[nameEnd..];

            var skipBody = name is "script" or "style";
            var attributeName = name is "a" or "area" or "link" or "base" ? "href" : "src";
            var raw = ReadAttribute(attributes, attributeName);
            if (raw is not null)
            {
                var value = DecodeEntities(raw.Trim());
                var hash = value.IndexOf('#');
                if (hash >= 0) value = value[..hash];
                if (value.Length > 0 && Uri.TryCreate(effectiveBase, value, out var resolved)
                    && resolved.Scheme is "http" or "https")
                {
                    if (name == "base") { effectiveBase = resolved; i = gt + 1; continue; }
                    var kind = name is "a" or "area" ? ExtractedLinkKind.PageOrFile : ExtractedLinkKind.Asset;
                    var key = resolved.AbsoluteUri;
                    if (seen.Add(key)) result.Add(new ExtractedLink(resolved, kind, raw));
                }
            }

            if (skipBody)
            {
                var close = html.IndexOf("</" + name, gt + 1, StringComparison.OrdinalIgnoreCase);
                i = close < 0 ? html.Length : Math.Max(gt + 1, html.IndexOf('>', close) + 1);
            }
            else i = gt + 1;
        }
        return result;
    }

    private static string? ReadAttribute(string text, string name)
    {
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            var start = i;
            while (i < text.Length && text[i] != '=' && !char.IsWhiteSpace(text[i])) i++;
            var key = text[start..i];
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != '=') { if (i >= text.Length) break; i++; continue; }
            i++;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) break;
            char quote = '\0';
            if (text[i] is '"' or '\'') { quote = text[i]; i++; }
            var valueStart = i;
            if (quote == '\0')
            {
                while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            }
            else
            {
                while (i < text.Length && text[i] != quote) i++;
            }
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return text[valueStart..Math.Min(i, text.Length)];
            if (i < text.Length && text[i] != '\0') i++;
        }
        return null;
    }

    private static string DecodeEntities(string value)
        => value.Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("&#38;", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("&#x26;", "&", StringComparison.OrdinalIgnoreCase)
            .Replace("&quot;", "\"", StringComparison.OrdinalIgnoreCase)
            .Replace("&#39;", "'", StringComparison.OrdinalIgnoreCase);
}
