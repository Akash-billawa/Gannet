using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

/// <summary>Hardened MPEG-DASH parser: XXE-safe XML, bounded timelines,
/// validated segment URIs and video/audio quality pairing.</summary>
public sealed class DashManifestParser
{
    private const int MaxSegments = 20_000;
    private readonly DrmDetectionPolicy _drm;
    private readonly ManifestUriResolver _resolver;

    public DashManifestParser(DrmDetectionPolicy? drm = null)
        : this(drm, null) { }

    internal DashManifestParser(DrmDetectionPolicy? drm, UrlValidationContext? context)
    {
        _drm = drm ?? new DrmDetectionPolicy();
        _resolver = new ManifestUriResolver(context);
    }

    public DashParseResult Parse(string text, Uri manifestBaseUri)
    {
        if (string.IsNullOrWhiteSpace(text)) return Failure("ERR_MANIFEST_INVALID", "The manifest is empty.");
        if (Encoding.UTF8.GetByteCount(text) > ResourceLimitsPolicy.Default.MaxManifestBytes)
            return Failure("ERR_MANIFEST_LIMIT_EXCEEDED", "The manifest is too large.");

        var drm = _drm.InspectDash(text);
        if (drm.IsProtected) return Failure(drm.ErrorCode ?? "ERR_DRM_PROTECTED", drm.UserMessage!);
        if (drm.IsInvalid) return Failure(drm.ErrorCode ?? "ERR_MANIFEST_INVALID", drm.UserMessage!);

        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), ManifestXml.Settings);
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException)
        {
            return Failure("ERR_MANIFEST_INVALID", "This media description could not be read safely.");
        }

        var mpd = document.Root;
        if (mpd is null || mpd.Name.LocalName != "MPD")
            return Failure("ERR_MANIFEST_INVALID", "The manifest root is not an MPD.");

        var isLive = string.Equals(Attr(mpd, "type"), "dynamic", StringComparison.OrdinalIgnoreCase);
        var rootBase = ResolveBase(manifestBaseUri, Children(mpd, "BaseURL"));
        var videos = new List<MediaQualityOption>();
        var audios = new List<MediaTrackSpec>();

        foreach (var period in document.Descendants().Where(e => e.Name.LocalName == "Period"))
        {
            var periodBase = ResolveBase(rootBase, Children(period, "BaseURL"));
            foreach (var set in Children(period, "AdaptationSet"))
            {
                var setBase = ResolveBase(periodBase, Children(set, "BaseURL"));
                var mime = Attr(set, "mimeType") ?? string.Empty;
                var isAudio = mime.StartsWith("audio", StringComparison.OrdinalIgnoreCase);
                foreach (var representation in Children(set, "Representation"))
                {
                    var repBase = ResolveBase(setBase, Children(representation, "BaseURL"));
                    var id = Attr(representation, "id") ?? Guid.NewGuid().ToString("N");
                    var width = ParseInt(Attr(representation, "width"));
                    var height = ParseInt(Attr(representation, "height"));
                    var bitrate = ParseInt(Attr(representation, "bandwidth"));
                    var codecs = Attr(representation, "codecs") ?? mime;
                    var segments = BuildSegments(representation, repBase, id, out var initUri, out var error);
                    if (error is not null) return Failure(error, "A media segment address is not allowed.");

                    var track = new MediaTrackSpec(id, !isAudio, width, height, bitrate, codecs,
                        Attr(set, "lang") ?? Attr(representation, "lang"), initUri, segments);
                    if (isAudio) audios.Add(track);
                    else videos.Add(new MediaQualityOption(id, height is > 0 ? $"{height}p" : $"{bitrate} bps",
                        height, bitrate, mime.Contains("webm", StringComparison.OrdinalIgnoreCase) ? "WebM" : "Mp4",
                        manifestBaseUri, track, null));
                }
            }
        }

        if (videos.Count == 0 && audios.Count == 0)
            return Failure("ERR_MANIFEST_INVALID", "No playable tracks were found.");

        var bestAudio = audios.OrderByDescending(a => a.Bitrate ?? 0).FirstOrDefault();
        var paired = videos.OrderByDescending(v => v.Height ?? 0).ThenByDescending(v => v.Bitrate ?? 0)
            .Select(v => v with { Audio = bestAudio }).ToList();
        if (audios.Count > 0)
            paired.Add(new MediaQualityOption("audio-only", "Audio only", null, bestAudio?.Bitrate, "AudioOnly",
                manifestBaseUri, null, bestAudio, true));
        return new DashParseResult(true, paired, isLive, null, null);
    }

    private List<MediaSegmentSpec> BuildSegments(XElement representation, Uri repBase, string id,
        out string? initUri, out string? error)
    {
        initUri = null;
        error = null;
        var result = new List<MediaSegmentSpec>();
        var segmentList = Children(representation, "SegmentList").FirstOrDefault()
                          ?? AncestorChild(representation, "SegmentList");
        if (segmentList is not null)
        {
            var init = Descendant(segmentList, "Initialization");
            var initSource = init is null ? null : Attr(init, "sourceURL") ?? Attr(init, "media");
            if (initSource is not null && Try(repBase, initSource, out var initSegment, out error)) initUri = initSegment?.ToString();
            foreach (var url in Descendants(segmentList, "SegmentURL"))
            {
                if (result.Count >= MaxSegments) { error = "ERR_MANIFEST_LIMIT_EXCEEDED"; return result; }
                var media = Attr(url, "media");
                if (media is null) continue;
                if (!Try(repBase, media, out var resolved, out error)) return result;
                result.Add(new MediaSegmentSpec(resolved!, null, null, null, initUri));
            }
            return result;
        }

        var template = Children(representation, "SegmentTemplate").FirstOrDefault()
                       ?? AncestorChild(representation, "SegmentTemplate");
        if (template is null) return result;

        var initTemplate = Attr(template, "initialization");
        if (initTemplate is not null && Try(repBase, Expand(initTemplate, id, 0, 0), out var initResolved, out error))
            initUri = initResolved?.ToString();

        var mediaTemplate = Attr(template, "media");
        if (mediaTemplate is null) return result;
        var timescale = ParseInt(Attr(template, "timescale")) ?? 1;
        var startNumber = ParseInt(Attr(template, "startNumber")) ?? 1;
        var timeline = Descendant(template, "SegmentTimeline");
        var entries = new List<(long Time, long Duration)>();

        if (timeline is not null)
        {
            long time = 0;
            foreach (var s in Children(timeline, "S"))
            {
                var duration = ParseLong(Attr(s, "d")) ?? 0;
                var explicitTime = ParseLong(Attr(s, "t"));
                if (explicitTime.HasValue) time = explicitTime.Value;
                var repeat = ParseLong(Attr(s, "r"));
                if (repeat is < 0) { error = "ERR_MANIFEST_INVALID"; return result; }
                var count = (repeat ?? 0) + 1;
                if (entries.Count + count > MaxSegments) { error = "ERR_MANIFEST_LIMIT_EXCEEDED"; return result; }
                for (var i = 0L; i < count; i++)
                {
                    entries.Add((time, duration));
                    time += duration;
                }
            }
        }
        else
        {
            var duration = ParseLong(Attr(template, "duration")) ?? timescale;
            var total = ParseIsoSeconds(AncestorAttr(representation, "mediaPresentationDuration"));
            var count = total <= 0 ? 1 : Math.Min(MaxSegments, (long)Math.Ceiling(total * timescale / duration));
            for (var i = 0L; i < count; i++) entries.Add((i * duration, duration));
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var (time, duration) = entries[i];
            var expanded = Expand(mediaTemplate, id, startNumber + i, time);
            if (!Try(repBase, expanded, out var resolved, out error)) return result;
            result.Add(new MediaSegmentSpec(resolved!, null, null,
                TimeSpan.FromSeconds(duration / (double)Math.Max(1, timescale)), initUri));
        }
        return result;
    }

    private bool Try(Uri baseUri, string raw, out Uri? resolved, out string? error)
    {
        resolved = null;
        error = null;
        if (!_resolver.TryResolve(baseUri, raw, out resolved, out error)) return false;
        return true;
    }

    private static string Expand(string template, string representationId, long number, long time)
    {
        var result = template.Replace("$RepresentationID$", representationId, StringComparison.Ordinal);
        var numberToken = System.Text.RegularExpressions.Regex.Replace(result, @"\$Number(%0\d+d)?\$", match =>
        {
            var format = match.Groups[1].Value.Trim('$', '%', 'd');
            return format.Length > 0 && int.TryParse(format.TrimStart('0'), out var width) && width > 0
                ? number.ToString("D" + width, CultureInfo.InvariantCulture)
                : number.ToString(CultureInfo.InvariantCulture);
        });
        return numberToken.Replace("$Time$", time.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static Uri ResolveBase(Uri parent, IEnumerable<XElement> bases)
    {
        var current = parent;
        foreach (var element in bases)
        {
            var value = element.Value.Trim();
            if (value.Length == 0) continue;
            if (Uri.TryCreate(value, UriKind.Absolute, out var absolute)) current = absolute;
            else if (Uri.TryCreate(current, value, out var relative)) current = relative;
        }
        return current;
    }

    private static IEnumerable<XElement> Children(XElement parent, string localName)
        => parent.Elements().Where(e => e.Name.LocalName == localName);

    private static IEnumerable<XElement> Descendants(XElement parent, string localName)
        => parent.Descendants().Where(e => e.Name.LocalName == localName);

    private static XElement? Descendant(XElement parent, string localName)
        => Descendants(parent, localName).FirstOrDefault();

    private static XElement? AncestorChild(XElement element, string localName)
        => element.Ancestors().SelectMany(a => Children(a, localName)).FirstOrDefault();

    private static string? AncestorAttr(XElement element, string localName)
        => element.AncestorsAndSelf().Select(a => Attr(a, localName)).FirstOrDefault(v => v is not null);

    private static string? Attr(XElement element, string localName)
        => element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static int? ParseInt(string? value)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static long? ParseLong(string? value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static double ParseIsoSeconds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("PT", StringComparison.OrdinalIgnoreCase)) return 0;
        var text = value[2..].TrimEnd('S').Replace('H', ':').Replace('M', ':');
        var parts = text.Split(':');
        double seconds = 0;
        foreach (var part in parts)
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) seconds = seconds * 60 + n;
        return seconds;
    }

    private static DashParseResult Failure(string code, string reason)
        => new(false, Array.Empty<MediaQualityOption>(), false, code, reason);
}
