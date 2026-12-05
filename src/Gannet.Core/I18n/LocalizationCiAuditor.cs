using System.Globalization;
using System.Text.RegularExpressions;
using Gannet.Core.AppConfiguration;

namespace Gannet.Core.I18n;

/// <summary>
/// CI-grade verifier for the embedded Core resource catalog (REQ-I18N-001).
/// Checks empties, duplicates, internal jargon, format syntax and survival of
/// both pseudo-locales, including +40% expansion and intact placeholders.
/// </summary>
public static partial class LocalizationCiAuditor
{
    private static readonly object[] SampleArgs =
        { "sample", 42, 1.5d, DateTimeOffset.UnixEpoch, 7L, "file.bin", 3.25m, TimeSpan.FromMinutes(1) };

    public static LocalizationAuditReport Audit(IReadOnlyList<KeyValuePair<string, string>>? entries = null)
    {
        var source = entries ?? CoreStringCatalog.AllStrings().ToArray();
        var issues = new List<LocalizationAuditIssue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var checks = new List<StringExpansionCheckResult>();

        foreach (var pair in source)
        {
            var key = pair.Key;
            var value = pair.Value;

            if (!seen.Add(key))
                issues.Add(new LocalizationAuditIssue(key, "DUPLICATE_KEY", "The resource key is defined more than once."));
            if (string.IsNullOrWhiteSpace(value))
            {
                issues.Add(new LocalizationAuditIssue(key, "EMPTY_VALUE", "The resource value is empty."));
                continue;
            }
            if (CanonicalUiTerminology.ContainsBannedInternalJargon(value))
                issues.Add(new LocalizationAuditIssue(key, "INTERNAL_JARGON",
                    "The user-facing value contains an internal implementation term."));
            if (!ValidPlaceholders(value))
                issues.Add(new LocalizationAuditIssue(key, "INVALID_PLACEHOLDER",
                    "The value does not contain valid string.Format placeholders."));
            if (!Formats(value))
                issues.Add(new LocalizationAuditIssue(key, "FORMAT_FAILED",
                    "string.Format failed on the resource value."));

            var pseudo = Pseudolocalizer.Pseudolocalize(value);
            var rtl = Pseudolocalizer.Pseudolocalize(value, rtlMirror: true);
            var ratio = pseudo.Length / (double)Math.Max(1, value.Length);
            var preserved = Pseudolocalizer.PlaceholdersPreserved(value, pseudo);
            var formatSurvived = Formats(pseudo);
            var rtlSurvived = ratio >= 1.4
                              && Pseudolocalizer.PlaceholdersPreserved(value, rtl)
                              && Formats(rtl);
            var survivable = ratio >= 1.4 && preserved && formatSurvived && rtlSurvived;
            if (!survivable)
                issues.Add(new LocalizationAuditIssue(key, "PSEUDO_SURVIVAL_FAILED",
                    "The value did not survive pseudolocalization at +40% expansion."));

            checks.Add(new StringExpansionCheckResult(key, value.Length, pseudo.Length, ratio,
                preserved, formatSurvived, rtlSurvived, survivable));
        }

        return new LocalizationAuditReport(source.Count, issues, checks, DateTimeOffset.UtcNow);
    }

    private static bool Formats(string value)
    {
        try
        {
            _ = string.Format(CultureInfo.InvariantCulture, value, SampleArgs);
            return true;
        }
        catch (FormatException) { return false; }
    }

    private static bool ValidPlaceholders(string value)
    {
        var matches = PlaceholderTokenRegex().Matches(value);
        var stripped = PlaceholderTokenRegex().Replace(value, string.Empty);
        if (stripped.Contains('{') || stripped.Contains('}')) return false;
        foreach (Match match in matches)
        {
            var token = match.Value.AsSpan(1, match.Length - 2);
            if (token.IsEmpty) return false;
            var text = token.ToString();
            if (NumericPlaceholderRegex().IsMatch(text)) continue;
            if (NamedPlaceholderRegex().IsMatch(text)) continue;
            return false;
        }
        return true;
    }

    [GeneratedRegex(@"\{[^{}]*\}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PlaceholderTokenRegex();

    [GeneratedRegex(@"^\d+(,[^,]*)?(:[^}]*)?$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex NumericPlaceholderRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant, 250)]
    private static partial Regex NamedPlaceholderRegex();
}
