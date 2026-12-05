namespace Gannet.Core.I18n;

/// <summary>Text flow direction for a locale (REQ-I18N-001 / REQ-A11Y-001).</summary>
public enum TextDirection { LeftToRight, RightToLeft }

/// <summary>One supported locale and the metadata the Shell needs for layout/accessibility.</summary>
public sealed record LocaleDescriptor(
    string CultureTag,
    string NativeName,
    string EnglishName,
    TextDirection Direction,
    bool IsPseudolocale);

public sealed record StringExpansionCheckResult(
    string Key,
    int OriginalLength,
    int ExpandedLength,
    double ExpansionRatio,
    bool PlaceholdersPreserved,
    bool FormatSurvived,
    bool RtlSurvived,
    bool IsSurvivable);

public sealed record LocalizationAuditIssue(string Key, string Code, string Message);

public sealed record LocalizationAuditReport(
    int KeyCount,
    IReadOnlyList<LocalizationAuditIssue> Issues,
    IReadOnlyList<StringExpansionCheckResult> ExpansionChecks,
    DateTimeOffset GeneratedUtc)
{
    public bool IsClean => Issues.Count == 0 && ExpansionChecks.All(c => c.IsSurvivable);
}
