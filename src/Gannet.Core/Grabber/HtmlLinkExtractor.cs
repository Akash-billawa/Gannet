using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Grabber;

public sealed record HtmlLink(string Url, string Text, bool IsDownload);

public sealed class HtmlDocumentLinks
{
    public string BaseUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public List<HtmlLink> Links { get; set; } = [];
}

/// <summary>
/// Tolerant, dependency-free link extraction for Site Grabber pages. It is not
/// a full HTML parser: it scans the tags that can carry a URL (links, images,
/// media, scripts, forms, base, object/embed) plus CSS url() values, resolves
/// them against the page (or the first &lt;base href&gt;), and drops script /
/// data / mail links. Anchor text is carried as the file description.
/// </summary>
public static class HtmlLinkExtractor
{
    private static readonly Regex TagRegex = new(
        @"<\s*(?<tag>a|area|link|img|script|iframe|frame|source|video|audio|form|object|embed|base|input|meta)\b(?<attrs>[^>]*)>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex AttributeRegex = new(
        @"(?<name>[a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>]+))",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex AnchorRegex = new(
        @"<\s*a\b(?<attrs>[^>]*)>(?<text>.*?)<\s*/\s*a\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex CssUrlRegex = new(
        @"url\(\s*(?:""(?<url>[^""]*)""|'(?<url>[^']*)'|(?<url>[^)'""\s]+))\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex TagStripRegex = new(
        @"<[^>]+>", RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex WhitespaceRegex = new(
        @"\s+", RegexOptions.Compiled);

    public static HtmlDocumentLinks Extract(string html, Uri pageUrl)
    {
        var result = new HtmlDocumentLinks();
        if (string.IsNullOrEmpty(html)) return result;

        var title = Regex.Match(html, @"<\s*title\b[^>]*>(?<title>.*?)<\s*/\s*title\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (title.Success)
        {
            result.Title = CleanText(title.Groups["title"].Value, 300);
        }

        // Anchor text by raw href. The first occurrence wins; this is only a
        // display description, so a missing entry is harmless.
        var anchorText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match anchor in AnchorRegex.Matches(html))
        {
            var attrs = ParseAttributes(anchor.Groups["attrs"].Value);
            if (!attrs.TryGetValue("href", out var href) || string.IsNullOrWhiteSpace(href)) continue;
            var text = CleanText(anchor.Groups["text"].Value, 300);
            if (text.Length == 0) continue;
            var key = WebUtility.HtmlDecode(href).Trim();
            if (!anchorText.ContainsKey(key)) anchorText[key] = text;
        }

        // The first <base href> controls every relative URL on the page.
        var baseUri = pageUrl;
        var baseMatch = Regex.Match(html, @"<\s*base\b(?<attrs>[^>]*)>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (baseMatch.Success)
        {
            var attrs = ParseAttributes(baseMatch.Groups["attrs"].Value);
            if (attrs.TryGetValue("href", out var baseHref)
                && Uri.TryCreate(pageUrl, Decode(baseHref), out var absoluteBase))
            {
                baseUri = absoluteBase;
                result.BaseUrl = absoluteBase.AbsoluteUri;
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match tag in TagRegex.Matches(html))
        {
            var name = tag.Groups["tag"].Value.ToLowerInvariant();
            var attrs = ParseAttributes(tag.Groups["attrs"].Value);

            if (name == "base") continue;

            if (name == "meta")
            {
                if (attrs.TryGetValue("http-equiv", out var httpEquiv)
                    && httpEquiv.Equals("refresh", StringComparison.OrdinalIgnoreCase)
                    && attrs.TryGetValue("content", out var content))
                {
                    var marker = content.IndexOf("url=", StringComparison.OrdinalIgnoreCase);
                    if (marker >= 0)
                    {
                        Add(Decode(content[(marker + 4)..]).Trim().Trim('\'', '"'));
                    }
                }
                continue;
            }

            if (name == "form")
            {
                if (attrs.TryGetValue("method", out var method)
                    && !method.Equals("get", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (attrs.TryGetValue("action", out var action)) Add(Decode(action));
                continue;
            }

            if (name == "input")
            {
                if (attrs.TryGetValue("type", out var type)
                    && type.Equals("image", StringComparison.OrdinalIgnoreCase)
                    && attrs.TryGetValue("src", out var inputSrc))
                {
                    Add(Decode(inputSrc));
                }
                continue;
            }

            if (name == "a" || name == "area")
            {
                if (!attrs.TryGetValue("href", out var href)) continue;
                var raw = Decode(href);
                var key = raw.Trim();
                anchorText.TryGetValue(key, out var text);
                Add(raw, text ?? "", HasDownloadAttribute(attrs, tag.Groups["attrs"].Value));
                continue;
            }

            if (name == "img")
            {
                AddAttribute(attrs, "src");
                AddAttribute(attrs, "data-src");
                AddAttribute(attrs, "data-original");
                AddSrcSet(attrs, "srcset");
                AddSrcSet(attrs, "data-srcset");
                continue;
            }

            if (name == "source")
            {
                AddAttribute(attrs, "src");
                AddSrcSet(attrs, "srcset");
                continue;
            }

            if (name == "video" || name == "audio")
            {
                AddAttribute(attrs, "src");
                AddAttribute(attrs, "poster");
                continue;
            }

            if (name == "object")
            {
                AddAttribute(attrs, "data");
                continue;
            }

            if (name is "link" or "script" or "iframe" or "frame" or "embed")
            {
                AddAttribute(attrs, "src");
                if (name == "link") AddAttribute(attrs, "href");
            }
        }

        foreach (Match css in CssUrlRegex.Matches(html))
        {
            Add(Decode(css.Groups["url"].Value), isDownload: false);
        }

        return result;

        void AddAttribute(Dictionary<string, string> attributes, string attribute)
        {
            if (attributes.TryGetValue(attribute, out var value)) Add(Decode(value));
        }

        void AddSrcSet(Dictionary<string, string> attributes, string attribute)
        {
            if (!attributes.TryGetValue(attribute, out var value)) return;
            value = Decode(value);
            // A srcset can carry inline data images. Splitting those on the
            // comma inside the payload would fabricate a bogus relative URL.
            if (value.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            foreach (var candidate in value.Split(','))
            {
                var url = candidate.Trim().Split(' ', '\t', '\n', '\r')[0];
                if (url.Length > 0) Add(url);
            }
        }

        void Add(string raw, string text = "", bool isDownload = false)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            raw = raw.Trim();
            if (raw.StartsWith('#')) return;
            if (raw.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!Uri.TryCreate(baseUri, raw, out var absolute)) return;
            if (absolute.Scheme is not ("http" or "https" or "ftp")) return;

            absolute = StripFragment(absolute);
            if (!seen.Add(absolute.AbsoluteUri)) return;
            result.Links.Add(new HtmlLink(absolute.AbsoluteUri, text, isDownload));
        }
    }

    private static Dictionary<string, string> ParseAttributes(string text)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match attribute in AttributeRegex.Matches(text))
        {
            var name = attribute.Groups["name"].Value;
            var value = attribute.Groups["value"].Value;
            if (!attributes.ContainsKey(name)) attributes[name] = value;
        }
        return attributes;
    }

    // The download attribute is usually valueless (<a href=... download>), so
    // the key=value attribute scan cannot see it. Strip quoted values first so
    // a word such as class="download" is not mistaken for the attribute.
    private static bool HasDownloadAttribute(Dictionary<string, string> attributes, string rawAttributes)
    {
        if (attributes.ContainsKey("download")) return true;
        var bare = Regex.Replace(rawAttributes, @"""[^""]*""|'[^']*'", " ");
        return Regex.IsMatch(bare, @"(?:^|\s)download(?:\s|=|$)", RegexOptions.IgnoreCase);
    }

    private static Uri StripFragment(Uri uri)
    {
        if (string.IsNullOrEmpty(uri.Fragment)) return uri;
        var builder = new UriBuilder(uri) { Fragment = "" };
        return builder.Uri;
    }

    private static string Decode(string value) => WebUtility.HtmlDecode(value ?? "");

    private static string CleanText(string html, int maxLength)
    {
        var text = TagStripRegex.Replace(html ?? "", " ");
        text = WebUtility.HtmlDecode(text);
        text = WhitespaceRegex.Replace(text, " ").Trim();
        if (text.Length > maxLength) text = text[..maxLength].TrimEnd();
        return text;
    }
}
