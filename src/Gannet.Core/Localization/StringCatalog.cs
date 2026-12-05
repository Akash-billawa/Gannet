using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gannet.Core.Localization;

/// <summary>The locales Gannet ships. English is the reference catalog.</summary>
public static class LocaleCodes
{
    public const string English = "en";
    public const string Spanish = "es";
    public const string German = "de";
    public const string French = "fr";
    public const string Russian = "ru";

    /// <summary>Shipped locales in display order, with their endonyms.</summary>
    public static readonly IReadOnlyList<(string Code, string Endonym)> Shipped =
        new[]
        {
            (English, "English"),
            (Spanish, "Español"),
            (German, "Deutsch"),
            (French, "Français"),
            (Russian, "Русский")
        };

    public static bool IsShipped(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        foreach (var locale in Shipped)
            if (string.Equals(locale.Code, code, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>
/// Per-locale key/value maps. The English catalog is the reference: any key it
/// defines is guaranteed to exist, and other locales fall back to it. A locale
/// file may omit keys - Coverage() reports how many.
/// </summary>
public sealed class LocaleCatalog
{
    private readonly Dictionary<string, string> _values;

    private LocaleCatalog(string code, Dictionary<string, string> values)
    {
        Code = code;
        _values = values;
    }

    public string Code { get; }

    public int KeyCount => _values.Count;

    public static LocaleCatalog FromJson(string code, string json)
    {
        var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                     ?? throw new InvalidDataException($"Catalog '{code}' is not a JSON object of strings.");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in parsed)
        {
            // Empty or whitespace values would render as blank UI; treat them
            // as absent so the English fallback covers the gap.
            if (string.IsNullOrWhiteSpace(pair.Value)) continue;
            values[pair.Key] = NormalizePlaceholders(pair.Value);
        }
        return new LocaleCatalog(code, values);
    }

    internal string? GetDirect(string key) =>
        _values.TryGetValue(key, out var value) ? value : null;

    // Catalogs are authored with %1/%2 placeholders because they read the same
    // in every locale and in every editor; .NET's string.Format needs {0}.
    // The rewrite is safe because % followed by a digit is never part of a
    // translation, and a literal "%" alone is left untouched.
    private static string NormalizePlaceholders(string value) =>
        Regex.Replace(value, "%(\\d)", m => "{" + (int.Parse(m.Groups[1].Value) - 1) + "}");

    internal IEnumerable<string> Keys => _values.Keys;
}

/// <summary>
/// Resolves UI strings for one locale, falling back to English for every
/// missing key and to a human-readable label for unknown keys. Pure and
/// WPF-free so the whole policy is unit-testable.
/// </summary>
public sealed class StringCatalog
{
    private readonly Dictionary<string, LocaleCatalog> _locales;

    private StringCatalog(Dictionary<string, LocaleCatalog> locales, string code)
    {
        _locales = locales;
        Code = code;
    }

    /// <summary>The active locale code.</summary>
    public string Code { get; private set; }

    /// <summary>True when the active locale is the English reference.</summary>
    public bool IsEnglish => string.Equals(Code, LocaleCodes.English, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Loads catalogs from a folder holding &lt;locale&gt;.json files. Unknown or
    /// unreadable files are ignored; English must be present because it is the
    /// reference and the fallback for everything else.
    /// </summary>
    public static StringCatalog Load(string folder, string? activeCode = null)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("A catalog folder is required.", nameof(folder));

        var locales = new Dictionary<string, LocaleCatalog>(StringComparer.OrdinalIgnoreCase);
        foreach (var locale in LocaleCodes.Shipped)
        {
            var path = Path.Combine(folder, locale.Code + ".json");
            if (!File.Exists(path)) continue;
            try
            {
                locales[locale.Code] = LocaleCatalog.FromJson(locale.Code, File.ReadAllText(path, Encoding.UTF8));
            }
            catch
            {
                // One damaged catalog must not break the whole app: the
                // locale is treated as missing and falls back to English.
            }
        }

        if (!locales.ContainsKey(LocaleCodes.English))
            throw new InvalidOperationException("The English reference catalog is required.");

        var catalog = new StringCatalog(locales, ResolveCode(locales, activeCode));
        catalog.SetLocale(activeCode);
        return catalog;
    }

    /// <summary>Code actually used after fallback: unknown codes become English.</summary>
    public static string ResolveCode(IReadOnlyDictionary<string, LocaleCatalog> locales, string? code) =>
        code is { Length: > 0 } wanted && locales.ContainsKey(wanted) ? wanted : LocaleCodes.English;

    /// <summary>Switches locale; unknown codes stay on English.</summary>
    public void SetLocale(string? code)
    {
        if (code is { Length: > 0 } wanted && _locales.ContainsKey(wanted))
        {
            Code = wanted;
            return;
        }
        Code = LocaleCodes.English;
    }

    /// <summary>Locale count actually loaded.</summary>
    public int LocaleCount => _locales.Count;

    public IReadOnlyList<string> Locales => LocaleCodes.Shipped
        .Where(locale => _locales.ContainsKey(locale.Code))
        .Select(locale => locale.Code)
        .ToList();

    /// <summary>
    /// Localized value, or null when no shipped locale defines the key. The
    /// active locale is tried first, then English.
    /// </summary>
    public string? TryGetValue(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (_locales.TryGetValue(Code, out var active) && active.GetDirect(key) is { } direct)
            return direct;
        if (_locales.TryGetValue(LocaleCodes.English, out var english) && english.GetDirect(key) is { } fallback)
            return fallback;
        return null;
    }

    /// <summary>
    /// Localized value with a human fallback for unknown keys, so a typo never
    /// reaches the user as a bare key.
    /// </summary>
    public string Get(string key) => TryGetValue(key) ?? "(missing text: " + key + ")";

    public string Format(string key, params object?[] args)
    {
        var value = Get(key);
        if (args is null || args.Length == 0) return value;

        try
        {
            return string.Format(CultureInfo.InvariantCulture, value, args);
        }
        catch (FormatException)
        {
            if (!IsEnglish
                && _locales.TryGetValue(LocaleCodes.English, out var english)
                && english.GetDirect(key) is { } englishTemplate
                && !string.Equals(englishTemplate, value, StringComparison.Ordinal))
            {
                try
                {
                    return string.Format(CultureInfo.InvariantCulture, englishTemplate, args);
                }
                catch (FormatException)
                {
                }
            }

            return value;
        }
    }

    /// <summary>
    /// Missing-key counts for every loaded locale relative to English. A
    /// non-zero count means that locale has gaps that fall back to English.
    /// </summary>
    public IReadOnlyDictionary<string, int> Coverage()
    {
        var report = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _locales.TryGetValue(LocaleCodes.English, out var english);
        foreach (var pair in _locales)
        {
            var missing = 0;
            if (english is not null)
            {
                foreach (var key in english.Keys)
                    if (pair.Value.GetDirect(key) is null) missing++;
            }
            report[pair.Key] = missing;
        }
        return report;
    }

    /// <summary>Key count for a locale, or 0 when it is not loaded.</summary>
    public int KeyCount(string locale) => _locales.TryGetValue(locale, out var catalog) ? catalog.KeyCount : 0;

    /// <summary>
    /// The canonical key set, taken from the English reference catalog and
    /// sorted so callers can build a stable resource dictionary.
    /// </summary>
    public IReadOnlyList<string> Keys
    {
        get
        {
            if (!_locales.TryGetValue(LocaleCodes.English, out var english))
                return Array.Empty<string>();
            var keys = new List<string>(english.KeyCount);
            foreach (var key in english.Keys) keys.Add(key);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }
    }
}
