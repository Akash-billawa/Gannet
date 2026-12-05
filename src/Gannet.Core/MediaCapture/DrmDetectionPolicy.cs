using System.Xml;
using System.Xml.Linq;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

/// <summary>Canonical, honest DRM detector. Never attempts circumvention: any
/// protected scheme yields a plain-English refusal with ERR_DRM_PROTECTED.</summary>
public sealed class DrmDetectionPolicy
{
    private readonly UrlGuard _urlGuard;
    private readonly UrlValidationContext _context = new(UrlSourceKind.ManifestOrGrabber);

    public DrmDetectionPolicy(UrlGuard? urlGuard = null) => _urlGuard = urlGuard ?? new UrlGuard();

    public static string RefusalMessage(DrmSchemeKind scheme)
        => scheme switch
        {
            DrmSchemeKind.Widevine => "This video uses Widevine DRM protection. Gannet does not bypass DRM and cannot download protected streams.",
            DrmSchemeKind.PlayReady => "This video uses PlayReady DRM protection. Gannet does not bypass DRM and cannot download protected streams.",
            DrmSchemeKind.FairPlay => "This video uses FairPlay DRM protection. Gannet does not bypass DRM and cannot download protected streams.",
            DrmSchemeKind.ClearKey => "This video uses Clear Key DRM protection. Gannet does not bypass DRM and cannot download protected streams.",
            DrmSchemeKind.SampleAes => "This video uses sample-encrypted media protection. Gannet does not bypass DRM and cannot download protected streams.",
            _ => "This video is protected by digital rights management. Gannet does not bypass DRM and cannot download protected streams."
        };

    public DrmDetectionResult InspectHls(string text, Uri? manifestBaseUri = null)
    {
        var aesKeyUri = (Uri?)null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("#EXT-X-KEY:", StringComparison.OrdinalIgnoreCase)
                && !line.StartsWith("#EXT-X-SESSION-KEY:", StringComparison.OrdinalIgnoreCase)) continue;

            var colon = line.IndexOf(':');
            var attributes = ManifestAttributes.Parse(line[(colon + 1)..]);
            var method = attributes.GetValueOrDefault("METHOD") ?? string.Empty;
            var keyFormat = attributes.GetValueOrDefault("KEYFORMAT") ?? string.Empty;

            if (method.Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;

            if (method.StartsWith("SAMPLE-AES", StringComparison.OrdinalIgnoreCase))
                return Blocked(DrmSchemeKind.SampleAes);

            var scheme = SchemeFromKeyFormat(keyFormat);
            if (scheme is not DrmSchemeKind.None) return Blocked(scheme);

            if (method.Equals("AES-128", StringComparison.OrdinalIgnoreCase))
            {
                if (keyFormat.Length > 0 && !keyFormat.Equals("identity", StringComparison.OrdinalIgnoreCase))
                    return Blocked(DrmSchemeKind.UnknownDrm);

                if (attributes.TryGetValue("URI", out var keyUriText) && Uri.TryCreate(keyUriText, UriKind.RelativeOrAbsolute, out var parsed))
                {
                    var resolved = Resolve(parsed, manifestBaseUri, out var error);
                    if (error is not null)
                        return new DrmDetectionResult(false, DrmSchemeKind.None, error,
                            "The encryption key address is not allowed.", IsInvalid: true);
                    aesKeyUri = resolved;
                }
            }
        }
        return new DrmDetectionResult(false, DrmSchemeKind.None, null, null,
            RequiresAes128Key: aesKeyUri is not null, KeyUri: aesKeyUri);
    }

    public DrmDetectionResult InspectDash(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), ManifestXml.Settings);
            var document = XDocument.Load(reader, LoadOptions.None);
            foreach (var element in document.Descendants())
            {
                if (element.Name.LocalName != "ContentProtection") continue;
                var schemeId = Attribute(element, "schemeIdUri");
                var value = Attribute(element, "value") ?? string.Empty;
                var hasKID = element.Attributes().Any(a => a.Name.LocalName == "default_KID");

                var scheme = SchemeFromDashId(schemeId, value, hasKID);
                if (scheme is not DrmSchemeKind.None) return Blocked(scheme);
            }
            return new DrmDetectionResult(false, DrmSchemeKind.None, null, null);
        }
        catch (XmlException)
        {
            return new DrmDetectionResult(false, DrmSchemeKind.None, "ERR_MANIFEST_INVALID",
                "This media description could not be read safely.", IsInvalid: true);
        }
    }

    private Uri? Resolve(Uri candidate, Uri? baseUri, out string? error)
    {
        error = null;
        Uri resolved;
        if (candidate.IsAbsoluteUri) resolved = candidate;
        else if (baseUri is not null && Uri.TryCreate(baseUri, candidate, out var relative)) resolved = relative;
        else { error = "ERR_INVALID_URL"; return null; }

        if (resolved.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            error = "ERR_INVALID_URL";
            return null;
        }
        if (baseUri is { Scheme: "https" } && !resolved.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            error = "ERR_HTTPS_DOWNGRADE_BLOCKED";
            return null;
        }
        var validation = _urlGuard.Validate(resolved.ToString(), _context);
        if (!validation.IsAllowed || validation.NormalizedUri is null)
        {
            error = validation.ErrorCode ?? "ERR_SSRF_BLOCKED";
            return null;
        }
        return validation.NormalizedUri;
    }

    private static DrmSchemeKind SchemeFromKeyFormat(string keyFormat)
    {
        if (keyFormat.Length == 0 || keyFormat.Equals("identity", StringComparison.OrdinalIgnoreCase))
            return DrmSchemeKind.None;
        if (keyFormat.Contains("com.apple.streamingkeydelivery", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.FairPlay;
        if (keyFormat.Contains("edef8ba9-79d6-4ace-a3c8-27dcd51d21ed", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.Widevine;
        if (keyFormat.Contains("com.microsoft.playready", StringComparison.OrdinalIgnoreCase)
            || keyFormat.Contains("9a04f079-9840-4286-ab92-e65be0885f95", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.PlayReady;
        if (keyFormat.Contains("1077efec-c0b2-4d02-ace3-3c1e52e2fb4b", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.ClearKey;
        if (keyFormat.Contains("com.apple.fps", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.FairPlay;
        return DrmSchemeKind.UnknownDrm;
    }

    private static DrmSchemeKind SchemeFromDashId(string? schemeId, string value, bool hasKID)
    {
        var id = schemeId ?? string.Empty;
        if (id.Contains("edef8ba9-79d6-4ace-a3c8-27dcd51d21ed", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.Widevine;
        if (id.Contains("9a04f079-9840-4286-ab92-e65be0885f95", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.PlayReady;
        if (id.Contains("94ce86fb-07ff-4f43-adb8-93d2fa968ca2", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.FairPlay;
        if (id.Contains("1077efec-c0b2-4d02-ace3-3c1e52e2fb4b", StringComparison.OrdinalIgnoreCase)) return DrmSchemeKind.ClearKey;
        if (id.Contains("mp4protection:2011", StringComparison.OrdinalIgnoreCase))
        {
            var common = new[] { "cenc", "cbcs", "cens", "cbc1" };
            if (hasKID || common.Any(c => value.Contains(c, StringComparison.OrdinalIgnoreCase)))
                return DrmSchemeKind.UnknownDrm;
        }
        return DrmSchemeKind.None;
    }

    private static string? Attribute(XElement element, string localName)
        => element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static DrmDetectionResult Blocked(DrmSchemeKind scheme)
        => new(true, scheme, "ERR_DRM_PROTECTED", RefusalMessage(scheme));
}

internal static class ManifestXml
{
    public static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 1024,
        MaxCharactersInDocument = ResourceLimitsPolicy.Default.MaxManifestBytes,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true
    };
}

internal static class ManifestAttributes
{
    public static Dictionary<string, string> Parse(string payload)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var current = new System.Text.StringBuilder();
        var quoted = false;
        void Flush()
        {
            var item = current.ToString().Trim();
            current.Clear();
            var eq = item.IndexOf('=');
            if (eq <= 0) return;
            var key = item[..eq].Trim();
            var value = item[(eq + 1)..].Trim().Trim('"');
            result[key] = value;
        }
        foreach (var c in payload)
        {
            if (c == '"') { quoted = !quoted; current.Append(c); }
            else if (c == ',' && !quoted) Flush();
            else current.Append(c);
        }
        Flush();
        return result;
    }
}
