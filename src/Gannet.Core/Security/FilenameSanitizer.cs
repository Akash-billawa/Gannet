using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Security;

public sealed record SanitizedFilenameResult(
    string SafeFileName,
    bool WasModified,
    IReadOnlyList<string> AppliedSanitizations);

/// <summary>
/// WP-1.3 server-controlled filename and Content-Disposition sanitizer
/// (REQ-SEC-004, THR-001, THR-002). Ordered, fail-safe pipeline.
/// </summary>
public sealed partial class FilenameSanitizer
{
    public const int MaxFileNameLength = 180;
    public const int MaxExtensionLength = 20;

    private static readonly HashSet<string> WindowsReserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5",
        "COM6", "COM7", "COM8", "COM9", "LPT0", "LPT1", "LPT2", "LPT3", "LPT4",
        "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    [GeneratedRegex("filename\\*\\s*=\\s*(?<enc>[A-Za-z0-9-]+)'[^']*'(?<val>[^;]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex Rfc5987Regex();

    [GeneratedRegex("(?<![a-z])filename\\s*=\\s*(?:\"(?<quoted>[^\"]*)\"|(?<plain>[^;]*))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex PlainFilenameRegex();

    /// <summary>Sanitizes either a raw filename or a full Content-Disposition header value.</summary>
    public SanitizedFilenameResult Sanitize(string? input)
    {
        var notes = new List<string>();
        if (string.IsNullOrEmpty(input)) return Result("download", notes);

        var candidate = input;
        if (input.Contains("filename", StringComparison.OrdinalIgnoreCase)
            && (input.Contains("filename*", StringComparison.OrdinalIgnoreCase) || input.Contains("attachment", StringComparison.OrdinalIgnoreCase)))
        {
            candidate = ParseContentDisposition(input, notes) ?? candidate;
        }

        // 2. Unicode Form C.
        var text = candidate.Normalize(NormalizationForm.FormC);

        // 3. BiDi / RLO and zero-width spoofing characters.
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'
                or '\u200E' or '\u200F' or '\u061C' or >= '\u200B' and <= '\u200D' or '\uFEFF')
            {
                notes.Add("StrippedBiDiControlCharacter");
                continue;
            }
            sb.Append(c);
        }
        text = sb.ToString();

        // 4. Paths, drive prefixes and traversal.
        var slash = Math.Max(text.LastIndexOf('/'), text.LastIndexOf('\\'));
        if (slash >= 0) { text = text[(slash + 1)..]; notes.Add("StrippedDirectoryComponents"); }
        if (text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':')
        { text = text[2..]; notes.Add("StrippedDrivePrefix"); }
        while (text.Contains("..", StringComparison.Ordinal))
        { text = text.Replace("..", "", StringComparison.Ordinal); notes.Add("StrippedTraversal"); }

        // 5. NTFS ADS colons, illegal chars and control chars.
        var illegal = new HashSet<char> { ':', '<', '>', '"', '|', '?', '*' };
        sb.Clear();
        foreach (var c in text)
        {
            if (c == 0) { notes.Add("RejectedNul"); continue; }
            if (c <= 0x1F || c == 0x7F) { notes.Add("StrippedControlCharacter"); continue; }
            if (illegal.Contains(c)) { sb.Append('_'); notes.Add("ReplacedIllegalCharacter"); continue; }
            sb.Append(c);
        }
        text = sb.ToString();

        // 6. Trim whitespace and trailing dots.
        var trimmed = text.Trim().TrimEnd('.');
        if (trimmed.Length != text.Length) notes.Add("TrimmedWhitespaceAndDots");
        text = trimmed;

        // 7. Windows reserved device names.
        var dot = text.IndexOf('.');
        var stem = dot < 0 ? text : text[..dot];
        if (WindowsReserved.Contains(stem))
        { text = "_" + text; notes.Add("NeutralizedReservedDeviceName"); }

        // 8. Fallback and length cap preserving extension.
        if (text.Length == 0 || text.All(c => c is '_' or '.')) return Result("download", notes);
        if (text.Length > MaxFileNameLength)
        {
            var ext = Path.GetExtension(text);
            if (ext.Length > MaxExtensionLength) ext = ext[..MaxExtensionLength];
            var basePart = text[..Math.Min(text.Length - ext.Length, MaxFileNameLength - ext.Length)];
            text = basePart + ext;
            notes.Add("CappedLength");
        }
        return Result(text, notes);
    }

    public SanitizedFilenameResult SanitizeContentDisposition(string? header) => Sanitize(header);

    private static string? ParseContentDisposition(string header, List<string> notes)
    {
        var star = Rfc5987Regex().Match(header);
        if (star.Success)
        {
            var enc = star.Groups["enc"].Value;
            if (!enc.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
                notes.Add("UnsupportedRfc5987Encoding");
            var raw = star.Groups["val"].Value;
            try
            {
                var decoded = Uri.UnescapeDataString(raw);
                if (decoded.Contains('\0')) { notes.Add("RejectedNul"); return "download"; }
                return decoded;
            }
            catch (UriFormatException) { notes.Add("InvalidPercentEncoding"); return "download"; }
        }
        var plain = PlainFilenameRegex().Match(header);
        if (plain.Success)
            return plain.Groups["quoted"].Success ? plain.Groups["quoted"].Value : plain.Groups["plain"].Value.Trim();
        return null;
    }

    private static SanitizedFilenameResult Result(string name, List<string> notes)
    {
        var distinct = notes.Distinct().ToArray();
        return new SanitizedFilenameResult(name, distinct.Length > 0 || name == "download", distinct);
    }
}
