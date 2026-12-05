using System.Globalization;

namespace Gannet.Core.I18n;

/// <summary>
/// Pure Core culture manager. Real locales resolve to the canonical English
/// resource values until translated catalogs are wired by the Shell; the two
/// pseudo-locales transform every value so untranslated strings are detectable.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    public static readonly IReadOnlyList<LocaleDescriptor> SupportedLocales = new[]
    {
        new LocaleDescriptor("en-US", "English", "English", TextDirection.LeftToRight, false),
        new LocaleDescriptor("de-DE", "Deutsch", "German", TextDirection.LeftToRight, false),
        new LocaleDescriptor("es-ES", "Español", "Spanish", TextDirection.LeftToRight, false),
        new LocaleDescriptor("fr-FR", "Français", "French", TextDirection.LeftToRight, false),
        new LocaleDescriptor("ru-RU", "Русский", "Russian", TextDirection.LeftToRight, false),
        new LocaleDescriptor("ar-SA", "العربية", "Arabic", TextDirection.RightToLeft, false),
        new LocaleDescriptor("he-IL", "עברית", "Hebrew", TextDirection.RightToLeft, false),
        new LocaleDescriptor("ur-PK", "اردو", "Urdu", TextDirection.RightToLeft, false),
        new LocaleDescriptor("qps-ploc", "Pseudo-Locale", "Pseudo-Locale", TextDirection.LeftToRight, true),
        new LocaleDescriptor("qps-plocm", "Pseudo-Locale (Mirror)", "Pseudo-Locale RTL Mirror",
            TextDirection.RightToLeft, true)
    };

    private LocaleDescriptor _current = SupportedLocales[0];

    public string CurrentCultureTag => _current.CultureTag;
    public TextDirection CurrentDirection => _current.Direction;
    public bool IsRightToLeft => _current.Direction == TextDirection.RightToLeft;

    public IReadOnlyList<LocaleDescriptor> GetSupportedLocales() => SupportedLocales.ToArray();

    public void SetCulture(string cultureTag)
    {
        if (string.IsNullOrWhiteSpace(cultureTag)) return;
        var match = SupportedLocales.FirstOrDefault(l =>
                        string.Equals(l.CultureTag, cultureTag, StringComparison.OrdinalIgnoreCase))
                    ?? SupportedLocales.FirstOrDefault(l =>
                        cultureTag.StartsWith(l.CultureTag.Split('-')[0], StringComparison.OrdinalIgnoreCase));
        _current = match ?? SupportedLocales[0];
    }

    public string GetString(string key, params object[] args)
    {
        var value = CoreStringCatalog.GetString(key);
        if (_current.IsPseudolocale)
            value = Pseudolocalizer.Pseudolocalize(value, rtlMirror: _current.Direction == TextDirection.RightToLeft);
        return args.Length == 0 ? value : string.Format(CultureInfo.InvariantCulture, value, args);
    }
}
