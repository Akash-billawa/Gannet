using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Gannet.Core.Engine;

// Number and Time are the segment's address identity inside the manifest. They
// are null for SegmentList/BaseURL sources (the absolute URI is the identity).
// Live DASH recording uses them to tell a segment that is already written from
// one that just entered the sliding window.
public sealed record DashSegment(
    Uri Uri, long? RangeStart, long? RangeLength, long? Number = null, long? Time = null);

public sealed record DashRepresentation(
    string Id,
    long Bandwidth,
    string Codecs,
    int Width,
    int Height,
    string MimeType,
    Uri? InitializationUri,
    IReadOnlyList<DashSegment> Segments,
    bool IsProtected,
    bool IsMain = false,
    string Language = "",
    string Label = "")
{
    public string Quality => Height > 0 ? $"{Height}p" : $"{Bandwidth / 1024} kbps";
}

public sealed record DashManifest(
    Uri ManifestUri,
    TimeSpan Duration,
    IReadOnlyList<DashRepresentation> Videos,
    IReadOnlyList<DashRepresentation> Audios,
    IReadOnlyList<DashRepresentation> Texts,
    bool IsDynamic = false);

public sealed class DashDrmException(string message) : Exception(message);

public static class DashManifestParser
{
    private const long MaxSegments = 100_000;
    private static readonly Regex TemplateRegex =
        new(@"\$(RepresentationID|Bandwidth|Number|Time)(?:%0(\d+)d)?\$", RegexOptions.Compiled);

    // allowDynamic is used ONLY by the DVR live recorder: a dynamic MPD is a
    // continuing stream, not a finite download. The default download path keeps
    // rejecting it exactly as before (no silent behaviour change).
    public static DashManifest Parse(string text, Uri manifestUri, bool allowDynamic = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("DASH manifest content is empty");

        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<html", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("URL points to a web page (HTML), not a DASH MPD manifest. Please play the video in your browser to capture the media stream.");
        }

        XDocument doc;
        try
        {
            doc = XDocument.Parse(text);
        }
        catch (Exception ex) when (ex is System.IO.FileLoadException or System.IO.FileNotFoundException)
        {
            throw new InvalidOperationException("Gannet could not load a .NET XML component (the shared framework may have been updated while Gannet was running). Restart Gannet, then retry this download.", ex);
        }
        var mpd = doc.Root;
        if (mpd is null || !string.Equals(mpd.Name.LocalName, "MPD", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("DASH manifest root is not MPD");
        }
        var isDynamic = string.Equals(Attr(mpd, "type"), "dynamic", StringComparison.OrdinalIgnoreCase);
        if (isDynamic && !allowDynamic)
        {
            throw new InvalidOperationException("dynamic DASH manifests are not supported");
        }

        var mpdDuration = ParseDuration(Attr(mpd, "mediaPresentationDuration")) ?? TimeSpan.Zero;
        var mpdBase = Combine(manifestUri, Text(Child(mpd, "BaseURL")));
        var period = Child(mpd, "Period")
            ?? throw new InvalidOperationException("DASH manifest has no Period");
        var periodStart = ParseDuration(Attr(period, "start")) ?? TimeSpan.Zero;
        var periodDuration = ParseDuration(Attr(period, "duration")) ?? TimeSpan.Zero;
        var duration = mpdDuration > TimeSpan.Zero && periodStart < mpdDuration
            ? mpdDuration - periodStart
            : periodDuration;
        var periodBase = Combine(mpdBase, Text(Child(period, "BaseURL")));
        var periodProtected = HasDirectProtection(period);

        var videos = new List<DashRepresentation>();
        var audios = new List<DashRepresentation>();
        var texts = new List<DashRepresentation>();
        foreach (var adaptation in Children(period, "AdaptationSet"))
        {
            var adaptationBase = Combine(periodBase, Text(Child(adaptation, "BaseURL")));
            var adaptationProtected = periodProtected || HasDirectProtection(adaptation);
            var contentType = (Attr(adaptation, "contentType") ?? "").Trim().ToLowerInvariant();
            var mainRole = Children(adaptation, "Role").Any(role =>
                string.Equals(Attr(role, "value"), "main", StringComparison.OrdinalIgnoreCase));
            var subtitleRole = Children(adaptation, "Role").Any(role =>
                Attr(role, "value") is { } value
                && (string.Equals(value, "subtitle", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "caption", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "forced-subtitle", StringComparison.OrdinalIgnoreCase)));
            var adaptationMime = (Attr(adaptation, "mimeType") ?? "").Trim().ToLowerInvariant();
            var adaptationCodecs = Attr(adaptation, "codecs") ?? "";
            var adaptationWidth = ParseInt(Attr(adaptation, "width")) ?? 0;
            var adaptationHeight = ParseInt(Attr(adaptation, "height")) ?? 0;
            var adaptationText = contentType == "text"
                || adaptationMime.StartsWith("text/", StringComparison.Ordinal)
                || adaptationMime.Contains("ttml", StringComparison.Ordinal)
                || adaptationCodecs.Contains("stpp", StringComparison.OrdinalIgnoreCase)
                || adaptationCodecs.Contains("wvtt", StringComparison.OrdinalIgnoreCase)
                || adaptationCodecs.Contains("tx3g", StringComparison.OrdinalIgnoreCase)
                || subtitleRole;
            var hasBaseUrl = Child(mpd, "BaseURL") is not null
                || Child(period, "BaseURL") is not null
                || Child(adaptation, "BaseURL") is not null;

            foreach (var representation in Children(adaptation, "Representation"))
            {
                var id = Attr(representation, "id")
                    ?? throw new InvalidOperationException("DASH representation has no id");
                var mime = (Attr(representation, "mimeType") ?? adaptationMime).Trim().ToLowerInvariant();
                var codecs = Attr(representation, "codecs") ?? adaptationCodecs;
                // bandwidth is mandatory for media representations but text
                // sidecars often omit it; they only need the URI.
                var representationText = adaptationText
                    || mime.StartsWith("text/", StringComparison.Ordinal)
                    || mime.Contains("ttml", StringComparison.Ordinal)
                    || codecs.Contains("stpp", StringComparison.OrdinalIgnoreCase)
                    || codecs.Contains("wvtt", StringComparison.OrdinalIgnoreCase)
                    || codecs.Contains("tx3g", StringComparison.OrdinalIgnoreCase);
                var bandwidth = ParseLong(Attr(representation, "bandwidth"))
                    ?? (representationText
                        ? 0
                        : throw new InvalidOperationException($"DASH representation '{id}' has no bandwidth"));
                var representationBase = Combine(adaptationBase, Text(Child(representation, "BaseURL")));
                var width = ParseInt(Attr(representation, "width")) ?? adaptationWidth;
                var height = ParseInt(Attr(representation, "height")) ?? adaptationHeight;
                var kind = contentType.Length > 0
                    ? contentType
                    : mime.StartsWith("video/", StringComparison.Ordinal)
                        ? "video"
                        : mime.StartsWith("audio/", StringComparison.Ordinal)
                            ? "audio"
                            : mime.StartsWith("text/", StringComparison.Ordinal) || mime.Contains("ttml", StringComparison.Ordinal)
                                ? "text"
                                : CodecsKind(codecs);
                var representationHasBase = hasBaseUrl || Child(representation, "BaseURL") is not null;
                var trackProtected = adaptationProtected || HasDirectProtection(representation);
                if (adaptationText || kind == "text")
                {
                    var (textInit, textSegments) = BuildSegments(
                        mpd, period, adaptation, representation, representationBase, duration,
                        representationHasBase, id, bandwidth, mime, codecs, allowDynamic);
                    texts.Add(new DashRepresentation(
                        id, bandwidth, codecs, width, height, mime, textInit, textSegments, trackProtected,
                        Language: (Attr(representation, "lang") ?? Attr(adaptation, "lang") ?? "").Trim(),
                        Label: (Text(Child(representation, "Label")) ?? Text(Child(adaptation, "Label")) ?? "").Trim()));
                    continue;
                }
                if (kind is not ("video" or "audio")) continue;

                var (init, segments) = BuildSegments(
                    mpd, period, adaptation, representation, representationBase, duration,
                    representationHasBase, id, bandwidth, mime, codecs, allowDynamic);
                var item = new DashRepresentation(
                    id, bandwidth, codecs, width, height, mime, init, segments,
                    trackProtected, kind == "audio" && mainRole,
                    // The picker shows exactly what the MPD declares; a missing
                    // lang/label stays empty rather than being invented.
                    Language: (Attr(representation, "lang") ?? Attr(adaptation, "lang") ?? "").Trim(),
                    Label: (Attr(representation, "label") ?? Text(Child(representation, "Label"))
                        ?? Attr(adaptation, "label") ?? Text(Child(adaptation, "Label")) ?? "").Trim());
                if (kind == "video") videos.Add(item);
                else audios.Add(item);
            }
        }

        if (videos.Count == 0 && texts.Count == 0) throw new InvalidOperationException("DASH manifest has no video representations");
        return new DashManifest(
            manifestUri,
            duration,
            videos.OrderBy(v => v.Bandwidth).ToList(),
            audios.OrderByDescending(a => a.IsMain).ThenByDescending(a => a.Bandwidth).ToList(),
            texts,
            isDynamic);
    }

    private static (Uri? Init, List<DashSegment> Segments) BuildSegments(
        XElement mpd, XElement period, XElement adaptation, XElement representation, Uri baseUri,
        TimeSpan duration, bool hasBaseUrl, string id, long bandwidth, string mime, string codecs,
        bool allowDynamic)
    {
        var template = Child(representation, "SegmentTemplate")
            ?? Child(adaptation, "SegmentTemplate")
            ?? Child(period, "SegmentTemplate")
            ?? Child(mpd, "SegmentTemplate");
        if (template is not null)
        {
            return BuildTemplate(template, baseUri, duration, id, bandwidth, mime, codecs, allowDynamic);
        }

        var list = Child(representation, "SegmentList")
            ?? Child(adaptation, "SegmentList")
            ?? Child(period, "SegmentList")
            ?? Child(mpd, "SegmentList");
        if (list is not null)
        {
            return BuildList(list, baseUri, id, bandwidth, mime, codecs);
        }

        if (allowDynamic)
        {
            throw new InvalidOperationException(
                $"dynamic DASH representation '{id}' has no SegmentTemplate or SegmentList window");
        }
        if (!hasBaseUrl)
        {
            throw new InvalidOperationException($"DASH representation '{id}' has no segment source");
        }
        return (null, [new DashSegment(baseUri, null, null)]);
    }

    private static (Uri? Init, List<DashSegment> Segments) BuildTemplate(
        XElement template, Uri baseUri, TimeSpan duration, string id, long bandwidth, string mime, string codecs,
        bool allowDynamic)
    {
        var media = Attr(template, "media")
            ?? throw new InvalidOperationException("DASH SegmentTemplate has no media template");
        var initText = Attr(template, "initialization");
        if (initText is null && IsMp4(mime, codecs))
        {
            throw new InvalidOperationException($"DASH representation '{id}' has no initialization segment");
        }
        var timescale = Math.Max(ParseLong(Attr(template, "timescale")) ?? 1, 1);
        var segmentDuration = ParseLong(Attr(template, "duration")) ?? 0;
        var startNumber = ParseLong(Attr(template, "startNumber")) ?? 1;
        var init = initText is null
            ? null
            : Combine(baseUri, ResolveTemplate(initText, id, bandwidth, null, null));
        var segments = new List<DashSegment>();
        var timeline = Child(template, "SegmentTimeline");
        if (timeline is not null)
        {
            var time = 0L;
            var lastDuration = segmentDuration;
            foreach (var entry in Children(timeline, "S"))
            {
                var d = ParseLong(Attr(entry, "d")) ?? lastDuration;
                if (d <= 0) throw new InvalidOperationException("DASH SegmentTimeline has invalid duration");
                var start = ParseLong(Attr(entry, "t")) ?? time;
                var repeat = ParseLong(Attr(entry, "r")) ?? 0;
                if (repeat < 0)
                {
                    // r="-1" repeats until the next S element (or the Period
                    // end) and, for a live window, needs the wall clock to know
                    // which repetition is playing now. Guessing would fabricate
                    // segments, so the live path refuses it explicitly.
                    if (allowDynamic)
                        throw new InvalidOperationException(
                            "dynamic DASH SegmentTimeline uses an open-ended repeat (r=-1), which is not supported");
                    repeat = 0;
                }
                for (var i = 0L; i <= repeat; i++)
                {
                    var number = startNumber + segments.Count;
                    var current = start + i * d;
                    segments.Add(new DashSegment(
                        Combine(baseUri, ResolveTemplate(media, id, bandwidth, number, current)), null, null,
                        number, current));
                    if (segments.Count >= MaxSegments) break;
                }
                time = start + (repeat + 1) * d;
                lastDuration = d;
                if (segments.Count >= MaxSegments) break;
            }
        }
        else
        {
            if (allowDynamic)
            {
                throw new InvalidOperationException(
                    "dynamic DASH SegmentTemplate without SegmentTimeline cannot be mapped to a live window");
            }
            if (segmentDuration <= 0)
            {
                throw new InvalidOperationException("DASH SegmentTemplate has no segment duration");
            }
            var ticks = duration > TimeSpan.Zero ? duration.Ticks * timescale : 0;
            var count = (long)Math.Ceiling(ticks / (double)(segmentDuration * TimeSpan.TicksPerSecond));
            if (count <= 0) count = 1;
            if (count > MaxSegments) count = MaxSegments;
            for (var i = 0L; i < count; i++)
            {
                var number = startNumber + i;
                var current = i * segmentDuration;
                segments.Add(new DashSegment(
                    Combine(baseUri, ResolveTemplate(media, id, bandwidth, number, current)), null, null));
            }
        }
        if (segments.Count == 0) throw new InvalidOperationException("DASH SegmentTemplate has no segments");
        return (init, segments);
    }

    private static (Uri? Init, List<DashSegment> Segments) BuildList(
        XElement list, Uri baseUri, string id, long bandwidth, string mime, string codecs)
    {
        var initElement = Child(list, "Initialization");
        var initText = initElement is null ? null : Attr(initElement, "sourceURL");
        if (initText is null && IsMp4(mime, codecs))
        {
            throw new InvalidOperationException($"DASH representation '{id}' has no initialization segment");
        }
        var init = initText is null ? null : Combine(baseUri, initText);
        var segments = new List<DashSegment>();
        foreach (var entry in Children(list, "SegmentURL"))
        {
            var media = Attr(entry, "media")
                ?? throw new InvalidOperationException("DASH SegmentURL has no media URL");
            ParseRange(Attr(entry, "mediaRange"), out var start, out var length);
            segments.Add(new DashSegment(Combine(baseUri, media), start, length));
            if (segments.Count >= MaxSegments) break;
        }
        if (segments.Count == 0) throw new InvalidOperationException("DASH SegmentList has no segments");
        return (init, segments);
    }

    private static string ResolveTemplate(
        string template, string id, long bandwidth, long? number, long? time)
    {
        return TemplateRegex.Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            var width = int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
            return name switch
            {
                "RepresentationID" => id,
                "Bandwidth" => Format(bandwidth, width),
                "Number" => number is { } n ? Format(n, width)
                    : throw new InvalidOperationException("DASH template uses $Number$ without a segment number"),
                "Time" => time is { } t ? Format(t, width)
                    : throw new InvalidOperationException("DASH template uses $Time$ without a segment time"),
                _ => match.Value
            };
        });

        static string Format(long value, int width)
            => width > 0
                ? value.ToString("D" + width, CultureInfo.InvariantCulture)
                : value.ToString(CultureInfo.InvariantCulture);
    }

    private static string CodecsKind(string codecs)
    {
        if (codecs.Contains("avc", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("hvc", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("hev", StringComparison.OrdinalIgnoreCase))
        {
            return "video";
        }
        if (codecs.Contains("mp4a", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("opus", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("ac-3", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("ec-3", StringComparison.OrdinalIgnoreCase))
        {
            return "audio";
        }
        return "";
    }

    private static bool IsMp4(string mime, string codecs)
        => mime.Contains("mp4", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("mp4a", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("avc", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("hvc", StringComparison.OrdinalIgnoreCase)
            || codecs.Contains("hev", StringComparison.OrdinalIgnoreCase);

    private static bool HasDirectProtection(XElement element)
        => element.Elements().Any(e => string.Equals(e.Name.LocalName, "ContentProtection", StringComparison.Ordinal));

    private static XElement? Child(XElement element, string name)
        => element.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.Ordinal));

    private static IEnumerable<XElement> Children(XElement element, string name)
        => element.Elements().Where(e => string.Equals(e.Name.LocalName, name, StringComparison.Ordinal));

    private static string? Attr(XElement element, string name) => (string?)element.Attribute(name);

    private static string? Text(XElement? element) => element?.Value.Trim();

    private static Uri Combine(Uri baseUri, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return baseUri;
        var resolved = Uri.TryCreate(relative, UriKind.Absolute, out var absolute)
            ? absolute
            : new Uri(baseUri, relative);
        return InheritQuery(baseUri, resolved);
    }

    // Signed manifest URLs (for example Hotstar's ?hdnea=...) apply to relative
    // segment and initialization URLs too. Uri resolution drops the base query
    // whenever the relative URL has a path, so carry it over explicitly. Do not
    // leak a token to a different origin, and let an explicit query win.
    // However, single-resource CDN signature parameters (such as AWS CloudFront
    // Signature/Key-Pair-Id/Policy/Expires, AWS S3 X-Amz-*, Google Cloud X-Goog-*,
    // or Azure sig) are bound cryptographically to the manifest's specific path;
    // appending them to segment paths produces invalid signatures and causes 403 Forbidden.
    private static Uri InheritQuery(Uri baseUri, Uri resolved)
    {
        if (string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(resolved.Query)) return resolved;
        if (!string.Equals(baseUri.Scheme, resolved.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseUri.IdnHost, resolved.IdnHost, StringComparison.OrdinalIgnoreCase)
            || baseUri.Port != resolved.Port)
        {
            return resolved;
        }

        var filteredQuery = FilterInheritedQuery(baseUri.Query);
        if (string.IsNullOrEmpty(filteredQuery)) return resolved;

        var builder = new UriBuilder(resolved) { Query = filteredQuery };
        return builder.Uri;
    }

    private static string FilterInheritedQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return "";
        var trimmed = query.TrimStart('?');
        if (trimmed.Length == 0) return "";

        var parts = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var hasCloudFrontSignature = parts.Any(p =>
        {
            var key = p.Split('=', 2)[0].Trim();
            return string.Equals(key, "Signature", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "Key-Pair-Id", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "Policy", StringComparison.OrdinalIgnoreCase);
        });

        var kept = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var key = part.Split('=', 2)[0].Trim();
            if (string.IsNullOrEmpty(key)) continue;

            if (string.Equals(key, "Signature", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "Key-Pair-Id", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "Policy", StringComparison.OrdinalIgnoreCase)
                || (hasCloudFrontSignature && string.Equals(key, "Expires", StringComparison.OrdinalIgnoreCase))
                || key.StartsWith("X-Amz-", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("X-Goog-", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "sig", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            kept.Add(part);
        }

        return string.Join("&", kept);
    }

    private static void ParseRange(string? text, out long? start, out long? length)
    {
        start = null;
        length = null;
        if (string.IsNullOrWhiteSpace(text)) return;
        var parts = text.Split('-', 2);
        if (parts.Length != 2) return;
        if (!long.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var begin)) return;
        if (!long.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var end)) return;
        if (end < begin) return;
        start = begin;
        length = end - begin + 1;
    }

    private static TimeSpan? ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return XmlConvert.ToTimeSpan(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static long? ParseLong(string? text)
    {
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static int? ParseInt(string? text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
