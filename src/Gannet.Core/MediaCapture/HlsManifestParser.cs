using System.Text;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

internal sealed class ManifestUriResolver
{
    private readonly UrlGuard _guard = new();
    private readonly UrlValidationContext _context;

    public ManifestUriResolver(UrlValidationContext? context = null)
        => _context = context ?? new UrlValidationContext(UrlSourceKind.ManifestOrGrabber);

    public bool TryResolve(Uri manifestBaseUri, string raw, out Uri? resolved, out string? error)
    {
        resolved = null;
        error = null;
        if (!Uri.TryCreate(raw, UriKind.RelativeOrAbsolute, out var candidate))
        {
            error = "ERR_INVALID_URL";
            return false;
        }
        Uri absolute;
        if (candidate.IsAbsoluteUri) absolute = candidate;
        else if (!Uri.TryCreate(manifestBaseUri, candidate, out var relative))
        {
            error = "ERR_INVALID_URL";
            return false;
        }
        else absolute = relative;

        if (absolute.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            error = "ERR_INVALID_URL";
            return false;
        }
        if (manifestBaseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            && !absolute.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            error = "ERR_HTTPS_DOWNGRADE_BLOCKED";
            return false;
        }
        var validation = _guard.Validate(absolute.ToString(), _context);
        if (!validation.IsAllowed || validation.NormalizedUri is null)
        {
            error = validation.ErrorCode ?? "ERR_SSRF_BLOCKED";
            return false;
        }
        resolved = validation.NormalizedUri;
        return true;
    }
}

/// <summary>Hardened RFC 8216 HLS master/media playlist parser.</summary>
public sealed class HlsManifestParser
{
    private const int MaxVariants = 64;
    private const int MaxRenditions = 32;
    private const int MaxSegments = 20_000;
    private readonly DrmDetectionPolicy _drm;
    private readonly ManifestUriResolver _resolver;

    public HlsManifestParser(DrmDetectionPolicy? drm = null)
        : this(drm, null) { }

    internal HlsManifestParser(DrmDetectionPolicy? drm, UrlValidationContext? context)
    {
        _drm = drm ?? new DrmDetectionPolicy();
        _resolver = new ManifestUriResolver(context);
    }

    public HlsParseResult Parse(string text, Uri manifestBaseUri)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Failure("ERR_MANIFEST_INVALID", "The playlist is empty.");
        if (Encoding.UTF8.GetByteCount(text) > ResourceLimitsPolicy.Default.MaxManifestBytes)
            return Failure("ERR_MANIFEST_LIMIT_EXCEEDED", "The playlist is too large.");

        var drm = _drm.InspectHls(text, manifestBaseUri);
        if (drm.IsProtected)
            return Failure(drm.ErrorCode ?? "ERR_DRM_PROTECTED", drm.UserMessage!);
        if (drm.IsInvalid)
            return Failure(drm.ErrorCode ?? "ERR_MANIFEST_INVALID", drm.UserMessage!);

        var isMaster = text.Contains("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase);
        return isMaster ? ParseMaster(text, manifestBaseUri) : ParseMedia(text, manifestBaseUri);
    }

    private HlsParseResult ParseMaster(string text, Uri baseUri)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries);
        var audio = new List<MediaTrackSpec>();
        var variants = new List<MediaQualityOption>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.OrdinalIgnoreCase))
            {
                if (audio.Count >= MaxRenditions) return Failure("ERR_MANIFEST_LIMIT_EXCEEDED", "Too many audio tracks.");
                var attrs = ManifestAttributes.Parse(line[(line.IndexOf(':') + 1)..]);
                var type = attrs.GetValueOrDefault("TYPE") ?? string.Empty;
                if (!type.Equals("AUDIO", StringComparison.OrdinalIgnoreCase)) continue;
                Uri? uri = null;
                if (attrs.TryGetValue("URI", out var rawUri) && !_resolver.TryResolve(baseUri, rawUri, out uri, out var err))
                    return Failure(err!, "A playlist address is not allowed.");
                audio.Add(new MediaTrackSpec(attrs.GetValueOrDefault("GROUP-ID") ?? "audio", false, null, null, null,
                    attrs.GetValueOrDefault("LANGUAGE") ?? "", attrs.GetValueOrDefault("NAME"),
                    uri?.ToString(), Array.Empty<MediaSegmentSpec>()));
            }
            else if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.OrdinalIgnoreCase))
            {
                if (variants.Count >= MaxVariants) return Failure("ERR_MANIFEST_LIMIT_EXCEEDED", "Too many quality options.");
                var attrs = ManifestAttributes.Parse(line[(line.IndexOf(':') + 1)..]);
                var next = lines.Skip(i + 1).FirstOrDefault(l => !l.StartsWith('#') && l.Length > 0);
                Uri? variantUri = null;
                string? err = null;
                if (next is null || !_resolver.TryResolve(baseUri, next, out variantUri, out err))
                    return Failure(err ?? "ERR_MANIFEST_INVALID", "A quality address is not allowed.");
                var height = ParseHeight(attrs.GetValueOrDefault("RESOLUTION"));
                var bitrate = ParseInt(attrs.GetValueOrDefault("BANDWIDTH"));
                var group = attrs.GetValueOrDefault("AUDIO");
                var audioTrack = audio.FirstOrDefault(a => a.Id.Equals(group, StringComparison.OrdinalIgnoreCase)) ?? audio.FirstOrDefault();
                var id = height?.ToString() ?? bitrate?.ToString() ?? variants.Count.ToString();
                variants.Add(new MediaQualityOption(id, height is > 0 ? $"{height}p" : $"{bitrate} bps", height, bitrate,
                    "HLS", variantUri!, new MediaTrackSpec(id, true, null, height, bitrate,
                        attrs.GetValueOrDefault("CODECS") ?? "", null, null, Array.Empty<MediaSegmentSpec>()), audioTrack));
            }
        }

        if (variants.Count == 0) return Failure("ERR_MANIFEST_INVALID", "No quality options were found.");
        var sorted = variants.OrderByDescending(v => v.Height ?? 0).ThenByDescending(v => v.Bitrate ?? 0).ToArray();
        return new HlsParseResult(true, true, sorted, audio.Concat(sorted.Select(v => v.Video!)).ToArray(), false, null, null);
    }

    private HlsParseResult ParseMedia(string text, Uri baseUri)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries);
        var segments = new List<MediaSegmentSpec>();
        string? initUri = null;
        TimeSpan? pendingDuration = null;
        long? rangeStart = null, rangeLength = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.OrdinalIgnoreCase))
            {
                var attrs = ManifestAttributes.Parse(line[(line.IndexOf(':') + 1)..]);
                Uri? resolved = null;
                string? mapError = null;
                if (attrs.TryGetValue("URI", out var raw) && !_resolver.TryResolve(baseUri, raw, out resolved, out mapError))
                    return Failure(mapError!, "The initialization segment address is not allowed.");
                initUri = resolved?.ToString();
            }
            else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.OrdinalIgnoreCase))
            {
                var spec = line[(line.IndexOf(':') + 1)..].Trim();
                var parts = spec.Split('@', 2);
                rangeLength = ParseInt(parts[0]);
                rangeStart = parts.Length == 2 ? ParseInt(parts[1]) : null;
            }
            else if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var value = line[(line.IndexOf(':') + 1)..].Split(',')[0];
                pendingDuration = double.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                    ? TimeSpan.FromSeconds(seconds) : null;
            }
            else if (!line.StartsWith('#') && line.Length > 0)
            {
                if (segments.Count >= MaxSegments) return Failure("ERR_MANIFEST_LIMIT_EXCEEDED", "Too many segments.");
                if (!_resolver.TryResolve(baseUri, line, out var segmentUri, out var err))
                    return Failure(err!, "A segment address is not allowed.");
                segments.Add(new MediaSegmentSpec(segmentUri!, rangeStart, rangeLength, pendingDuration, initUri));
                pendingDuration = null; rangeStart = null; rangeLength = null;
            }
        }

        var isLive = !text.Contains("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase);
        var track = new MediaTrackSpec("main", true, null, null, null, "", null, initUri, segments);
        var option = new MediaQualityOption("main", "Default", null, null, "HLS", baseUri, track, null);
        return new HlsParseResult(true, false, new[] { option }, new[] { track }, isLive, null, null);
    }

    private static int? ParseHeight(string? resolution)
    {
        if (string.IsNullOrWhiteSpace(resolution)) return null;
        var parts = resolution.ToLowerInvariant().Split('x');
        return parts.Length == 2 && int.TryParse(parts[1], out var h) ? h : null;
    }

    private static int? ParseInt(string? value)
        => int.TryParse(value, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    private static HlsParseResult Failure(string code, string reason)
        => new(false, false, Array.Empty<MediaQualityOption>(), Array.Empty<MediaTrackSpec>(), false, code, reason);
}
