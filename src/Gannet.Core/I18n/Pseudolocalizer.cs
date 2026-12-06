using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.I18n;

/// <summary>
/// Deterministic Microsoft-style pseudolocalization (REQ-I18N-001). ASCII
/// letters become accented, the payload is framed in brackets, and it is padded
/// by at least 40% so truncation and untranslated strings are visible in CI.
/// Format placeholders are never modified.
/// </summary>
public static partial class Pseudolocalizer
{
    private const double ExpansionTarget = 0.4;
    private const char Filler = 'Ā';
    private const string RtlMark = "\u200F";

    private static readonly Dictionary<char, char> Accents = new()
    {
        ['a'] = 'å', ['b'] = 'ƀ', ['c'] = 'ç', ['d'] = 'ð', ['e'] = 'ë', ['f'] = 'ƒ',
        ['g'] = 'ĝ', ['h'] = 'ĥ', ['i'] = 'ï', ['j'] = 'ĵ', ['k'] = 'ķ', ['l'] = 'ĺ',
        ['m'] = 'ṁ', ['n'] = 'ń', ['o'] = 'ô', ['p'] = 'þ', ['q'] = 'ĸ', ['r'] = 'ŕ',
        ['s'] = 'ś', ['t'] = 'ŧ', ['u'] = 'ü', ['v'] = 'ν', ['w'] = 'ŵ', ['x'] = 'ẋ',
        ['y'] = 'ÿ', ['z'] = 'ź'
    };

    [GeneratedRegex(@"\{\d+(?:,[^}]*)?(?::[^}]*)?\}|\{[A-Za-z_][A-Za-z0-9_]*\}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PlaceholderRegex();

    public static string Pseudolocalize(string input, bool rtlMirror = false)
    {
        ArgumentNullException.ThrowIfNull(input);

        var body = new StringBuilder(input.Length + (int)(input.Length * ExpansionTarget) + 2);
        var cursor = 0;
        foreach (Match token in PlaceholderRegex().Matches(input))
        {
            AppendAccented(body, input.AsSpan(cursor, token.Index - cursor));
            body.Append(token.Value); // placeholders pass through byte-for-byte
            cursor = token.Index + token.Length;
        }
        AppendAccented(body, input.AsSpan(cursor));

        var padding = (int)Math.Ceiling(input.Length * ExpansionTarget);
        for (var i = 0; i < padding; i++) body.Append(Filler);

        var framed = "[" + body + "]";
        return rtlMirror ? RtlMark + framed + RtlMark : framed;
    }

    /// <summary>RTL mirror pseudo-locale (qps-plocm).</summary>
    public static string PseudolocalizeRtl(string input) => Pseudolocalize(input, rtlMirror: true);

    /// <summary>True when every placeholder in the original survives verbatim.</summary>
    public static bool PlaceholdersPreserved(string original, string pseudolocalized)
    {
        foreach (Match token in PlaceholderRegex().Matches(original))
            if (!pseudolocalized.Contains(token.Value, StringComparison.Ordinal)) return false;
        return true;
    }

    private static void AppendAccented(StringBuilder target, ReadOnlySpan<char> span)
    {
        foreach (var c in span)
        {
            if (Accents.TryGetValue(c, out var mapped)) target.Append(mapped);
            else if (c is >= 'A' and <= 'Z') target.Append(char.ToUpperInvariant(Accents[char.ToLowerInvariant(c)]));
            else target.Append(c);
        }
    }
}
