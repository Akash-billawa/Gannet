namespace Gannet.Core.I18n;

/// <summary>Active-culture manager contract for the WPF Shell (REQ-I18N-001 / REQ-A11Y-001).</summary>
public interface ILocalizationService
{
    string CurrentCultureTag { get; }
    TextDirection CurrentDirection { get; }
    bool IsRightToLeft { get; }
    string GetString(string key, params object[] args);
    IReadOnlyList<LocaleDescriptor> GetSupportedLocales();
    void SetCulture(string cultureTag);
}
