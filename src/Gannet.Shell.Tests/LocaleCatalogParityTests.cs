using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Localization;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class LocaleCatalogParityTests
{
    private static readonly string[] ShippedLocales = { "en", "es", "de", "fr", "ru" };
    private static readonly Regex PlaceholderRegex = new(@"\{(\d+)(?:[,:][^}]*)?\}", RegexOptions.Compiled);

    [Fact]
    public void AllFiveLocales_HaveIdenticalKeySets()
    {
        var catalogs = LoadAllCatalogs();
        var baseline = catalogs["en"].Keys.ToHashSet(StringComparer.Ordinal);
        var errors = new List<string>();

        foreach (var locale in ShippedLocales)
        {
            if (locale == "en") continue;
            var keys = catalogs[locale].Keys.ToHashSet(StringComparer.Ordinal);

            var missing = baseline.Except(keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var orphaned = keys.Except(baseline, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();

            if (missing.Count > 0)
                errors.Add($"{locale}.json missing {missing.Count} key(s): {string.Join(", ", missing.Take(20))}");
            if (orphaned.Count > 0)
                errors.Add($"{locale}.json has {orphaned.Count} orphaned key(s): {string.Join(", ", orphaned.Take(20))}");
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("ru")]
    public void LocaleCatalog_HasNoEmptyOrWhitespaceValues(string locale)
    {
        var catalog = LoadCatalog(locale);
        var blankKeys = catalog
            .Where(kvp => string.IsNullOrWhiteSpace(kvp.Value))
            .Select(kvp => kvp.Key)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        Assert.True(blankKeys.Count == 0,
            $"{locale}.json has {blankKeys.Count} empty/whitespace key(s): {string.Join(", ", blankKeys.Take(20))}");
    }

    [Fact]
    public void AllFiveLocales_HaveMatchingFormatPlaceholders()
    {
        var catalogs = LoadAllCatalogs();
        var en = catalogs["en"];
        var mismatches = new List<string>();

        foreach (var key in en.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var expectedPlaceholders = ExtractPlaceholders(en[key]);
            foreach (var locale in ShippedLocales)
            {
                if (locale == "en") continue;
                if (!catalogs[locale].TryGetValue(key, out var localized)) continue;

                var actualPlaceholders = ExtractPlaceholders(localized);
                if (!expectedPlaceholders.SequenceEqual(actualPlaceholders, StringComparer.Ordinal))
                {
                    mismatches.Add(
                        $"{key} [{locale}]: expected [{string.Join(", ", expectedPlaceholders)}], got [{string.Join(", ", actualPlaceholders)}]");
                }
            }
        }

        Assert.True(mismatches.Count == 0,
            $"Placeholder mismatches ({mismatches.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, mismatches.Take(30))}");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("ru")]
    public void LocaleCatalog_HasBalancedBraces(string locale)
    {
        var catalog = LoadCatalog(locale);
        var errors = new List<string>();

        foreach (var kvp in catalog.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var reason = FindBraceError(kvp.Value);
            if (reason is not null)
                errors.Add($"{locale}.json [{kvp.Key}]: {reason} in \"{kvp.Value}\"");
        }

        Assert.True(errors.Count == 0,
            $"Unbalanced braces in {locale}.json ({errors.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, errors.Take(30))}");
    }

    [Fact]
    public void AllFiveLocales_HaveContiguousZeroBasedPlaceholderIndices()
    {
        var catalogs = LoadAllCatalogs();
        var en = catalogs["en"];
        var errors = new List<string>();

        foreach (var key in en.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var expectedIndices = ExtractNormalizedIndices(en[key]);
            if (!IsContiguousFromZero(expectedIndices))
            {
                errors.Add($"en.json [{key}]: non-contiguous or non-zero-based indices [{string.Join(", ", expectedIndices)}]");
            }

            foreach (var locale in ShippedLocales)
            {
                if (locale == "en") continue;
                if (!catalogs[locale].TryGetValue(key, out var localized)) continue;

                var actualIndices = ExtractNormalizedIndices(localized);
                if (!IsContiguousFromZero(actualIndices))
                {
                    errors.Add($"{locale}.json [{key}]: non-contiguous or non-zero-based indices [{string.Join(", ", actualIndices)}]");
                }

                if (!expectedIndices.SequenceEqual(actualIndices))
                {
                    errors.Add($"{key} [{locale}]: expected indices [{string.Join(", ", expectedIndices)}], got [{string.Join(", ", actualIndices)}]");
                }
            }
        }

        Assert.True(errors.Count == 0,
            $"Placeholder index errors ({errors.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, errors.Take(30))}");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("ru")]
    public void LocaleCatalog_AllParameterizedKeysFormatWithoutException(string locale)
    {
        var catalog = LoadCatalog(locale);
        var errors = new List<string>();

        foreach (var kvp in catalog.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var normalized = NormalizePercentPlaceholders(kvp.Value);
            var indices = ExtractNormalizedIndices(kvp.Value);
            var hasBraces = normalized.IndexOf('{') >= 0 || normalized.IndexOf('}') >= 0;
            if (indices.Count == 0 && !hasBraces) continue;

            var argCount = indices.Count == 0 ? 0 : indices.Max() + 1;
            var dummyArgs = Enumerable.Range(0, argCount).Select(i => (object)i).ToArray();

            try
            {
                _ = string.Format(CultureInfo.InvariantCulture, normalized, dummyArgs);
            }
            catch (FormatException ex)
            {
                errors.Add($"{locale}.json [{kvp.Key}]: {ex.Message} (template: \"{kvp.Value}\")");
            }
        }

        Assert.True(errors.Count == 0,
            $"FormatException in {locale}.json ({errors.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, errors.Take(30))}");
    }

    [Fact]
    public void StringCatalog_Format_BrokenLocalizedTemplate_FallsBackToEnglishWithoutThrowing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-loc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "en.json"), """{"greeting": "Hello {0}"}""");
            File.WriteAllText(Path.Combine(tempDir, "es.json"), """{"greeting": "Hola {0"}""");

            var catalog = StringCatalog.Load(tempDir, "es");
            var formatted = catalog.Format("greeting", "World");

            Assert.Equal("Hello World", formatted);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void StringCatalog_Format_BrokenEnglishAndLocalizedTemplates_ReturnsRawTemplateWithoutThrowing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-loc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "en.json"), """{"broken": "Items: {0} and {1}"}""");
            File.WriteAllText(Path.Combine(tempDir, "es.json"), """{"broken": "Elementos: {bad}"}""");

            var catalog = StringCatalog.Load(tempDir, "es");
            var formatted = catalog.Format("broken", 5);

            Assert.Equal("Elementos: {bad}", formatted);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ProgressDialogLocRefs_HaveExactCaseNonEmptyEnglishLabels()
    {
        var xamlPath = FindRepoFile("src", "Gannet.Shell", "DownloadProgressDialog.xaml");
        var xaml = File.ReadAllText(xamlPath);
        var refs = Regex.Matches(xaml, @"\{DynamicResource\s+loc\.([A-Za-z0-9._-]+)\}")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(refs);

        var en = LoadCatalog("en");
        var failures = new List<string>();
        foreach (var key in refs)
        {
            if (!en.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                failures.Add(key);
        }

        Assert.True(failures.Count == 0,
            $"Missing or blank exact-case en.json key(s) referenced by DownloadProgressDialog.xaml: {string.Join(", ", failures)}");
    }

    [Fact]
    public void NoDuplicateDownloadedKey_AnyCasing()
    {
        var errors = new List<string>();
        foreach (var locale in ShippedLocales)
        {
            var path = FindRepoFile("local", $"{locale}.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var matches = doc.RootElement.EnumerateObject()
                .Select(p => p.Name)
                .Where(name => string.Equals(name, "downloaded", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count != 1 || !string.Equals(matches[0], "downloaded", StringComparison.Ordinal))
            {
                errors.Add($"{locale}.json: expected single lowercase 'downloaded', found [{string.Join(", ", matches)}]");
            }
        }

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    private static string? FindBraceError(string value)
    {
        var i = 0;
        while (i < value.Length)
        {
            var ch = value[i];
            if (ch == '{')
            {
                if (i + 1 < value.Length && value[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                var close = value.IndexOf('}', i + 1);
                if (close < 0)
                    return "unclosed '{'";

                var inner = value.Substring(i + 1, close - i - 1);
                if (inner.IndexOf('{') >= 0)
                    return "nested '{' inside placeholder";

                if (!Regex.IsMatch(inner, @"^\d+(?:[,:][^}]*)?$"))
                    return $"invalid placeholder '{{{inner}}}'";

                i = close + 1;
                continue;
            }

            if (ch == '}')
            {
                if (i + 1 < value.Length && value[i + 1] == '}')
                {
                    i += 2;
                    continue;
                }

                return "stray '}'";
            }

            i++;
        }

        return null;
    }

    private static string NormalizePercentPlaceholders(string value) =>
        Regex.Replace(value, "%(\\d)", m => "{" + (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) - 1) + "}");

    private static List<int> ExtractNormalizedIndices(string value)
    {
        var normalized = NormalizePercentPlaceholders(value);
        return PlaceholderRegex.Matches(normalized)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Distinct()
            .OrderBy(i => i)
            .ToList();
    }

    private static bool IsContiguousFromZero(IReadOnlyList<int> sortedDistinctIndices)
    {
        for (var i = 0; i < sortedDistinctIndices.Count; i++)
        {
            if (sortedDistinctIndices[i] != i) return false;
        }
        return true;
    }

    private static List<string> ExtractPlaceholders(string value)
    {
        return PlaceholderRegex.Matches(value)
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
    }

    private static Dictionary<string, Dictionary<string, string>> LoadAllCatalogs()
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var locale in ShippedLocales)
            result[locale] = LoadCatalog(locale);
        return result;
    }

    private static Dictionary<string, string> LoadCatalog(string locale)
    {
        var path = FindRepoFile("local", $"{locale}.json");
        var json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            dict[prop.Name] = prop.Value.GetString() ?? string.Empty;
        }
        return dict;
    }

    private static string FindRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("Repo file not found: " + string.Join("/", parts));
    }
}
