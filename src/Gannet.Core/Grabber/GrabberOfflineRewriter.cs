using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Grabber;

public sealed record GrabberRewriteResult(string Html, int LinksRewritten);

public readonly record struct GrabberFileRewrite(bool Changed, int LinksRewritten);

/// <summary>
/// Rewrites a downloaded HTML page so it can be opened offline. Every URL that
/// is present in the downloaded-target map becomes a path relative to the
/// saved page; other URLs are left alone. The tokenizer mirrors
/// <see cref="HtmlLinkExtractor"/> (tags, srcset, CSS url(), meta refresh,
/// first &lt;base href&gt;) and never loads a third-party parser.
///
/// <see cref="RewriteFile"/> reads and writes with Latin-1 so every byte above
/// 127 is preserved verbatim even when the page's real encoding is UTF-8. Only
/// the ASCII tag text is touched, which keeps non-ASCII content byte-identical.
/// </summary>
public static class GrabberOfflineRewriter
{
    private const RegexOptions Options =
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled;

    private static readonly Regex TagRegex = new(
        @"<\s*(?<tag>a|area|link|img|script|iframe|frame|source|video|audio|form|object|embed|base|input|meta)\b(?<attrs>[^>]*)>",
        Options);

    private static readonly Regex AttributeRegex = new(
        @"(?<name>[a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>]+))",
        Options);

    private static readonly Regex CssUrlRegex = new(
        @"url\(\s*(?:""(?<url>[^""]*)""|'(?<url>[^']*)'|(?<url>[^)'""\s]+))\s*\)",
        Options);

    private static readonly Regex BaseTagRegex = new(
        @"<\s*base\b(?<attrs>[^>]*)>", Options);

    private static readonly Regex MetaRefreshUrlRegex = new(
        @"\burl\s*=\s*", Options);

    private static readonly Regex HeadRegex = new(
        @"<\s*head\b[^>]*>", Options);

    private const string OfflineMarker = "gannet-offline";

    private static readonly string[] AnchorAttributes = ["href"];
    private static readonly string[] ImageAttributes = ["src", "data-src", "data-original"];
    private static readonly string[] SrcSetAttributes = ["srcset", "data-srcset"];

    public static GrabberRewriteResult Rewrite(string html, Uri pageUrl, string pageLocalPath,
        IReadOnlyDictionary<string, string> localTargets)
    {
        if (string.IsNullOrEmpty(html)) return new GrabberRewriteResult(html ?? "", 0);

        var lookup = BuildLookup(localTargets);
        var baseUri = pageUrl;
        var hasBase = false;
        var baseMatch = BaseTagRegex.Match(html);
        if (baseMatch.Success)
        {
            var attrs = ParseAttributes(baseMatch.Groups["attrs"].Value);
            if (attrs.TryGetValue("href", out var baseHref)
                && Uri.TryCreate(pageUrl, WebUtility.HtmlDecode(baseHref).Trim(), out var absoluteBase))
            {
                baseUri = absoluteBase;
                hasBase = true;
            }
        }

        var pageDirectory = LocalDirectory(pageLocalPath);
        var rewrittenLinks = 0;

        var rewritten = TagRegex.Replace(html, tagMatch =>
        {
            var tag = tagMatch.Groups["tag"].Value.ToLowerInvariant();
            var attrsGroup = tagMatch.Groups["attrs"];

            if (tag == "base")
            {
                // Rewritten links are relative to the saved page, so a live
                // base URL would make them resolve against the wrong folder.
                var replacement = AttributeRegex.Replace(attrsGroup.Value, attribute =>
                    attribute.Groups["name"].Value.Equals("href", StringComparison.OrdinalIgnoreCase)
                        ? ReplaceValue(attribute, "./")
                        : attribute.Value);
                return ReplaceGroup(tagMatch, attrsGroup, replacement);
            }

            if (tag == "meta")
            {
                var attrs = ParseAttributes(attrsGroup.Value);
                if (!attrs.TryGetValue("http-equiv", out var httpEquiv)
                    || !httpEquiv.Equals("refresh", StringComparison.OrdinalIgnoreCase))
                {
                    return tagMatch.Value;
                }
                var replacement = AttributeRegex.Replace(attrsGroup.Value, attribute =>
                {
                    if (!attribute.Groups["name"].Value.Equals("content", StringComparison.OrdinalIgnoreCase))
                        return attribute.Value;
                    if (!TryRewriteMetaRefresh(attribute.Groups["value"].Value, out var content))
                        return attribute.Value;
                    if (content != attribute.Groups["value"].Value) rewrittenLinks++;
                    return ReplaceValue(attribute, content);
                });
                return ReplaceGroup(tagMatch, attrsGroup, replacement);
            }

            if (tag == "form")
            {
                var attrs = ParseAttributes(attrsGroup.Value);
                if (attrs.TryGetValue("method", out var method)
                    && !method.Equals("get", StringComparison.OrdinalIgnoreCase))
                {
                    // A POST target is an endpoint, not a saved page.
                    return tagMatch.Value;
                }
            }

            if (tag == "input")
            {
                var attrs = ParseAttributes(attrsGroup.Value);
                if (!attrs.TryGetValue("type", out var type)
                    || !type.Equals("image", StringComparison.OrdinalIgnoreCase))
                {
                    return tagMatch.Value;
                }
            }

            var attributesToRewrite = AttributesFor(tag);
            var srcSet = SrcSetAllowed(tag);
            if (attributesToRewrite.Count == 0 && !srcSet) return tagMatch.Value;

            var rewrittenAttrs = AttributeRegex.Replace(attrsGroup.Value, attribute =>
            {
                var name = attribute.Groups["name"].Value;
                if (srcSet && SrcSetAttributes.Any(candidate =>
                        candidate.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!TryRewriteSrcSet(attribute.Groups["value"].Value,
                            out var value, out var count))
                    {
                        return attribute.Value;
                    }
                    rewrittenLinks += count;
                    return ReplaceValue(attribute, value);
                }

                if (!attributesToRewrite.Any(candidate =>
                        candidate.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    return attribute.Value;
                }

                if (!TryRewriteUrl(attribute.Groups["value"].Value, out var rewrittenUrl))
                    return attribute.Value;
                rewrittenLinks++;
                return ReplaceValue(attribute, rewrittenUrl);
            });
            return ReplaceGroup(tagMatch, attrsGroup, rewrittenAttrs);
        });

        rewritten = CssUrlRegex.Replace(rewritten, match =>
        {
            if (!TryRewriteUrl(match.Groups["url"].Value, out var url)) return match.Value;
            rewrittenLinks++;
            return $"url(\"{url}\")";
        });

        return new GrabberRewriteResult(rewritten, rewrittenLinks);

        bool TryRewriteUrl(string raw, out string replacement)
        {
            replacement = "";
            var decoded = WebUtility.HtmlDecode(raw ?? "").Trim();
            if (decoded.Length == 0 || decoded[0] == '#') return false;
            if (decoded.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                || decoded.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!Uri.TryCreate(baseUri, decoded, out var absolute)) return false;
            if (absolute.Scheme is not ("http" or "https" or "ftp")) return false;

            var fragment = absolute.Fragment;
            var key = StripFragment(absolute).AbsoluteUri;
            if (lookup.TryGetValue(key, out var localPath))
            {
                string relative;
                try
                {
                    relative = RelativeLocalPath(pageDirectory, localPath);
                }
                catch
                {
                    return false;
                }
                replacement = EncodePath(relative) + fragment;
                return !string.Equals(replacement, raw, StringComparison.Ordinal);
            }

            // The page's <base> is neutralized above. A relative link that was
            // not downloaded would otherwise resolve against the local folder;
            // keep its online meaning instead.
            if (!hasBase || IsAbsoluteUrl(decoded)) return false;
            replacement = absolute.AbsoluteUri;
            return !string.Equals(replacement, raw, StringComparison.Ordinal);
        }

        bool TryRewriteSrcSet(string raw, out string value, out int links)
        {
            value = raw;
            links = 0;
            var decoded = WebUtility.HtmlDecode(raw ?? "").Trim();
            if (decoded.Length == 0
                || decoded.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var changed = false;
            var candidates = new List<string>();
            foreach (var part in decoded.Split(','))
            {
                var candidate = part.Trim();
                if (candidate.Length == 0) continue;
                var split = candidate.IndexOfAny([' ', '\t', '\r', '\n']);
                var url = split < 0 ? candidate : candidate[..split];
                var descriptor = split < 0 ? "" : candidate[split..].Trim();
                if (TryRewriteUrl(url, out var rewrittenUrl))
                {
                    changed = true;
                    links++;
                    url = rewrittenUrl;
                }
                candidates.Add(descriptor.Length > 0 ? url + " " + descriptor : url);
            }

            if (!changed) return false;
            value = string.Join(", ", candidates);
            return !string.Equals(value, raw, StringComparison.Ordinal);
        }

        bool TryRewriteMetaRefresh(string content, out string replacement)
        {
            replacement = content;
            var marker = MetaRefreshUrlRegex.Match(content ?? "");
            if (!marker.Success) return false;

            var start = marker.Index + marker.Length;
            var tail = content![start..].TrimEnd();
            var trailing = content.Length - start - tail.Length;
            var quote = tail.Length > 0 && (tail[0] == '"' || tail[0] == '\'') ? tail[0] : '\0';

            string url;
            var suffix = "";
            if (quote != '\0')
            {
                var close = tail.IndexOf(quote, 1);
                if (close < 0)
                {
                    url = tail[1..];
                }
                else
                {
                    url = tail[1..close];
                    suffix = tail[(close + 1)..];
                }
            }
            else
            {
                url = tail;
            }

            if (!TryRewriteUrl(url, out var rewrittenUrl)) return false;
            var quoted = quote == '\0' ? rewrittenUrl : $"{quote}{rewrittenUrl}{quote}";
            replacement = content[..start] + quoted + suffix + new string(' ', trailing);
            return true;
        }
    }

    /// <summary>
    /// Rewrites one saved HTML file in place. Latin-1 round-trips every byte,
    /// so a UTF-8 page keeps its original non-ASCII bytes untouched. A page
    /// already carrying the offline marker is skipped: generated local links
    /// may not resolve back to their original URLs in a flat layout.
    /// </summary>
    public static GrabberFileRewrite RewriteFile(string path, Uri pageUrl, string pageLocalPath,
        IReadOnlyDictionary<string, string> localTargets)
    {
        var bytes = File.ReadAllBytes(path);
        var html = Encoding.Latin1.GetString(bytes);
        if (html.Contains(OfflineMarker, StringComparison.OrdinalIgnoreCase))
        {
            return new GrabberFileRewrite(false, 0);
        }

        var result = Rewrite(html, pageUrl, pageLocalPath, localTargets);
        if (string.Equals(result.Html, html, StringComparison.Ordinal))
        {
            return new GrabberFileRewrite(false, result.LinksRewritten);
        }
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(AddOfflineMarker(result.Html)));
        return new GrabberFileRewrite(true, result.LinksRewritten);
    }

    private static string AddOfflineMarker(string html)
    {
        const string meta = "<meta name=\"gannet-offline\" content=\"1\">";
        var head = HeadRegex.Match(html);
        if (head.Success) return html.Insert(head.Index + head.Length, meta);
        // No head element: a stray meta at the end is ignored by browsers and
        // keeps the marker out of the doctype's way.
        return html + meta;
    }

    private static List<string> AttributesFor(string tag) => tag switch
    {
        "a" or "area" or "link" => [.. AnchorAttributes],
        "img" => [.. ImageAttributes],
        "script" or "iframe" or "frame" or "embed" or "source" => ["src"],
        "video" or "audio" => ["src", "poster"],
        "object" => ["data"],
        "input" => ["src"],
        "form" => ["action"],
        _ => []
    };

    private static bool SrcSetAllowed(string tag) => tag is "img" or "source";

    private static Dictionary<string, string> BuildLookup(
        IReadOnlyDictionary<string, string> localTargets)
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in localTargets)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                continue;
            if (!Uri.TryCreate(pair.Key, UriKind.Absolute, out var uri)) continue;
            lookup[StripFragment(uri).AbsoluteUri] = pair.Value;
        }
        return lookup;
    }

    private static Dictionary<string, string> ParseAttributes(string text)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match attribute in AttributeRegex.Matches(text))
        {
            var name = attribute.Groups["name"].Value;
            if (!attributes.ContainsKey(name)) attributes[name] = attribute.Groups["value"].Value;
        }
        return attributes;
    }

    private static string ReplaceValue(Match attribute, string value)
    {
        var group = attribute.Groups["value"];
        var offset = group.Index - attribute.Index;
        return attribute.Value[..offset] + value + attribute.Value[(offset + group.Length)..];
    }

    private static string ReplaceGroup(Match tag, Group group, string value)
    {
        var offset = group.Index - tag.Index;
        return tag.Value[..offset] + value + tag.Value[(offset + group.Length)..];
    }

    private static string LocalDirectory(string pageLocalPath)
    {
        var normalized = (pageLocalPath ?? "").Replace('\\', '/').Trim('/');
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? "" : normalized[..slash];
    }

    private static string RelativeLocalPath(string fromDirectory, string target)
    {
        var from = SplitPath(fromDirectory);
        var to = SplitPath(target.Replace('\\', '/'));
        if (to.Count == 0) return "";

        var common = 0;
        while (common < from.Count && common < to.Count
               && string.Equals(from[common], to[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }

        var parts = new List<string>();
        for (var i = common; i < from.Count; i++) parts.Add("..");
        for (var i = common; i < to.Count; i++) parts.Add(to[i]);
        return string.Join('/', parts);
    }

    private static List<string> SplitPath(string path)
        => path.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string EncodePath(string path)
    {
        if (path.Length == 0) return path;
        return string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
    }

    private static bool IsAbsoluteUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Scheme);

    private static Uri StripFragment(Uri uri)
    {
        if (string.IsNullOrEmpty(uri.Fragment)) return uri;
        return new UriBuilder(uri) { Fragment = "" }.Uri;
    }
}
