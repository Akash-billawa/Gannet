using System;
using System.IO;
using Gannet.Core.Localization;
using Xunit;

namespace Gannet.Core.Tests;

public class StringCatalogTests
{
    private const string ReferenceJson = """
    {
      "add-url": "Add URL",
      "file-name": "File name",
      "%1 file selected": "%1 file selected",
      "bytes-of-total": "%1 of %2"
    }
    """;

    private const string SpanishJson = """
    {
      "add-url": "ANADIR-URL-VALUE",
      "file-name": "Nombre del archivo"
    }
    """;

    private static string WriteCatalog(string folder, string code, string json)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, code + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    private static StringCatalog LoadTwoLocales(string folder, string? active = "es")
    {
        WriteCatalog(folder, "en", ReferenceJson);
        WriteCatalog(folder, "es", SpanishJson);
        return StringCatalog.Load(folder, active);
    }

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gannet-i18n-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public void ActiveLocale_WinsOverEnglish()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);

            Assert.Equal("es", catalog.Code);
            Assert.Equal("ANADIR-URL-VALUE", catalog.Get("add-url"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void MissingKeyInActiveLocale_FallsBackToEnglish()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);

            Assert.Equal("Nombre del archivo", catalog.Get("file-name")); // present in Spanish
            Assert.Equal("{0} of {1}", catalog.Get("bytes-of-total")); // missing in es -> en
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void UnknownLocale_FallsBackToEnglishCode()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder, active: "xx");

            Assert.Equal(LocaleCodes.English, catalog.Code);
            Assert.Equal("Add URL", catalog.Get("add-url"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void UnknownKey_ReturnsHumanFallbackNotTheBareKey()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);
            var value = catalog.Get("no-such-key");

            Assert.Contains("no-such-key", value);
            Assert.StartsWith("(", value);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TryGetValue_ReturnsNullForUnknownKey()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);

            Assert.Null(catalog.TryGetValue("nope"));
            Assert.NotNull(catalog.TryGetValue("add-url"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Format_SubstitutesPositionalArgs()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);

            Assert.Equal(catalog.Get("add-url"), catalog.Format("add-url"));
            Assert.Equal("7 of 40", catalog.Format("bytes-of-total", 7, 40));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Coverage_ReportsMissingKeysPerLocale()
    {
        var folder = NewFolder();
        try
        {
            var catalog = LoadTwoLocales(folder);
            var coverage = catalog.Coverage();

            Assert.Equal(0, coverage["en"]);
            Assert.Equal(2, coverage["es"]); // the two %1 keys are missing
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void BlankValues_AreTreatedAsMissing_AndFallBack()
    {
        var folder = NewFolder();
        try
        {
            WriteCatalog(folder, "en", ReferenceJson);
            WriteCatalog(folder, "es", "{ \"add-url\": \"  \" }");
            var catalog = StringCatalog.Load(folder, "es");

            Assert.Equal("Add URL", catalog.Get("add-url"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void DamagedCatalog_IsIgnored_AndDoesNotBreakLoad()
    {
        var folder = NewFolder();
        try
        {
            WriteCatalog(folder, "en", ReferenceJson);
            WriteCatalog(folder, "es", "not json at all");
            var catalog = StringCatalog.Load(folder, "es");

            Assert.Equal(LocaleCodes.English, catalog.Code);
            Assert.Equal("Add URL", catalog.Get("add-url"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void MissingEnglish_Throws()
    {
        var folder = NewFolder();
        try
        {
            WriteCatalog(folder, "es", SpanishJson);
            Assert.Throws<InvalidOperationException>(() => StringCatalog.Load(folder, "es"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "local", "en.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    [Fact]
    public void ShippedCatalogs_AreComplete_AndTranslated()
    {
        var root = FindRepositoryRoot();
        Assert.NotNull(root);
        var folder = Path.Combine(root!, "local");
        var english = StringCatalog.Load(folder, "en");
        var catalog = StringCatalog.Load(folder, "es");

        Assert.Equal(5, catalog.LocaleCount);
        Assert.True(english.KeyCount("en") >= 200);
        foreach (var pair in catalog.Coverage()) Assert.Equal(0, pair.Value);

        // A translated value, not an English copy, for representative keys in
        // every shipped locale. Russian must really be Cyrillic.
        var samples = new[] { "settings", "save", "cancel", "language", "downloads-and-paths" };
        foreach (var locale in new[] { "es", "de", "fr", "ru" })
        {
            var localized = StringCatalog.Load(folder, locale);
            foreach (var key in samples)
            {
                Assert.False(string.IsNullOrWhiteSpace(localized.Get(key)));
                Assert.NotEqual(english.Get(key), localized.Get(key));
            }
        }
        Assert.Matches("[А-Яа-я]", StringCatalog.Load(folder, "ru").Get("settings"));
    }

    [Fact]
    public void ShippedLocales_AreRecognised_AndAreFive()
    {
        Assert.Equal(5, LocaleCodes.Shipped.Count);
        foreach (var locale in LocaleCodes.Shipped)
        {
            Assert.Equal(locale.Code, locale.Code);
            Assert.False(string.IsNullOrWhiteSpace(locale.Endonym));
            Assert.True(LocaleCodes.IsShipped(locale.Code));
        }
        Assert.False(LocaleCodes.IsShipped("xx"));
    }
}
