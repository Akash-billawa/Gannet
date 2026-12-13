using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Gannet.Core.Localization;

namespace Gannet.Shell;

// Bridges the WPF resource system to the pure Core catalog. Every localised
// XAML attribute uses {DynamicResource loc.<key>}; switching locale rewrites
// that dictionary, so open windows re-render without a restart. C# callers use
// Get/Format directly for text they build at runtime.
internal static class Strings
{
    private static StringCatalog? _catalog;
    private static ResourceDictionary? _language;

    public static event Action? LanguageChanged;

    public static string Current => _catalog?.Code ?? LocaleCodes.English;

    public static bool IsReady => _catalog is not null;

    public static IReadOnlyList<string> Locales =>
        _catalog?.Locales ?? (IReadOnlyList<string>)Array.Empty<string>();

    public static int KeyCount => _catalog?.Keys.Count ?? 0;

    public static IReadOnlyDictionary<string, int> Coverage() =>
        _catalog?.Coverage() ?? new Dictionary<string, int>();

    public static void Initialize(string? code)
    {
        if (_catalog is not null) return;
        var folder = Path.Combine(AppContext.BaseDirectory, "local");
        _catalog = StringCatalog.Load(folder, code);
        _language = new ResourceDictionary();
        FillLanguageDictionary();
        Application.Current?.Resources.MergedDictionaries.Add(_language);
    }

    public static void SetLocale(string? code)
    {
        if (_catalog is null) return;
        _catalog.SetLocale(code);
        FillLanguageDictionary();
        LanguageChanged?.Invoke();
    }

    public static string Get(string key) => _catalog?.Get(key) ?? key;

    /// <summary>
    /// Localized value, or <paramref name="fallback"/> when no shipped locale
    /// defines the key. Used by runtime-built lists (tool cards) whose source
    /// text lives outside XAML and must still work before the catalog loads.
    /// </summary>
    public static string GetOr(string key, string fallback)
        => _catalog?.TryGetValue(key) ?? fallback;

    public static string Format(string key, params object?[] args) =>
        _catalog?.Format(key, args) ?? key;

    private static void FillLanguageDictionary()
    {
        if (_catalog is null || _language is null) return;
        // Assigning an existing key updates every DynamicResource reference.
        foreach (var key in _catalog.Keys)
        {
            var value = _catalog.Get(key);
            _language["loc." + key] = value;
            // WPF resource keys are case-sensitive, whereas the catalog may keep another casing.
            var lower = key.ToLowerInvariant();
            if (!string.Equals(lower, key, StringComparison.Ordinal))
                _language["loc." + lower] = value;
        }
    }
}
