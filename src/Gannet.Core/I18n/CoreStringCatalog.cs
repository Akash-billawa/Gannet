using System.Collections;
using System.Resources;

namespace Gannet.Core.I18n;

/// <summary>
/// Strongly typed accessor over the embedded Core resource table. The existing
/// <c>Gannet.Core.Localization.StringCatalog</c> is left untouched; this catalog
/// is the WP-6.3 ResourceManager-backed source for the canonical Core strings.
/// </summary>
public static class CoreStringCatalog
{
    private static readonly string BaseName = ResolveBaseName();
    private static readonly ResourceManager Manager = new(BaseName, typeof(CoreStringCatalog).Assembly);

    public static int KeyCount => AllStrings().Count;

    public static bool TryGet(string key, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(key)) return false;
        var found = Manager.GetString(key);
        if (found is null) return false;
        value = found;
        return true;
    }

    public static string GetString(string key)
        => TryGet(key, out var value)
            ? value
            : throw new KeyNotFoundException("No Core string is defined for key '" + key + "'.");

    /// <summary>Enumeration used by the CI auditor and by locale coverage checks.</summary>
    public static IReadOnlyDictionary<string, string> AllStrings()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var set = Manager.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, true, true);
        if (set is null) return result;
        foreach (DictionaryEntry entry in set)
        {
            if (entry.Key is string key && entry.Value is string value)
                result[key] = value;
        }
        return result;
    }

    private static string ResolveBaseName()
    {
        var names = typeof(CoreStringCatalog).Assembly.GetManifestResourceNames();
        var resource = names.FirstOrDefault(n => n.EndsWith("GannetStrings.resources", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("GannetStrings.resx was not embedded into Gannet.Core.");
        return resource[..^".resources".Length];
    }
}
