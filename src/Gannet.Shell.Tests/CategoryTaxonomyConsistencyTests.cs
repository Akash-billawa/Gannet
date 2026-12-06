using Xunit;

namespace Gannet.Shell.Tests;

public class CategoryTaxonomyConsistencyTests
{
    [Fact]
    public void OtherRow_MatchesOtherOnly_NotGeneral_AndCountsUnderOther()
    {
        Assert.True(MainWindow.CategoryFilterMatches("Other", "Other"));
        Assert.True(MainWindow.CategoryFilterMatches("other", "OTHER"));
        Assert.False(MainWindow.CategoryFilterMatches("General", "Other"));
        Assert.Equal("Other", MainWindow.CategoryCountKey("Other"));
    }

    [Theory]
    [InlineData("General")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void GeneralOrBlankRow_MatchesGeneralOnly_NotOther_AndCountsUnderGeneral(string? rowCategory)
    {
        Assert.True(MainWindow.CategoryFilterMatches("General", rowCategory));
        Assert.True(MainWindow.CategoryFilterMatches("general", rowCategory));
        Assert.False(MainWindow.CategoryFilterMatches("Other", rowCategory));
        Assert.Equal("General", MainWindow.CategoryCountKey(rowCategory));
    }

    [Theory]
    [InlineData("Audio", "Music")]
    [InlineData("Videos", "Video")]
    [InlineData("Installers", "Programs")]
    [InlineData("Music", "Audio")]
    [InlineData("Video", "Videos")]
    [InlineData("Programs", "Installers")]
    public void OrganizerAndBuiltinCategories_ExactMatchOwnFilters_AliasesDoNotMatch(string rowCategory, string aliasFilter)
    {
        Assert.True(MainWindow.CategoryFilterMatches(rowCategory, rowCategory));
        Assert.True(MainWindow.CategoryFilterMatches(rowCategory.ToLowerInvariant(), rowCategory.ToUpperInvariant()));
        Assert.False(MainWindow.CategoryFilterMatches(aliasFilter, rowCategory));
        Assert.Equal(rowCategory, MainWindow.CategoryCountKey(rowCategory));
    }

    [Theory]
    [InlineData("Compressed")]
    [InlineData("Documents")]
    [InlineData("Music")]
    [InlineData("Video")]
    [InlineData("Programs")]
    [InlineData("General")]
    [InlineData("Custom Research")]
    public void BuiltinsAndCustomUserCategories_ExactMatchCaseInsensitive(string category)
    {
        Assert.True(MainWindow.CategoryFilterMatches(category, category));
        Assert.True(MainWindow.CategoryFilterMatches(category.ToLowerInvariant(), category));
        Assert.False(MainWindow.CategoryFilterMatches("Other", category == "Other" ? "General" : category));
        Assert.Equal(category, MainWindow.CategoryCountKey(category));
    }

    [Fact]
    public void SingleOtherRow_NoDoubleCounting_OneOtherAndZeroGeneral()
    {
        var counts = MainWindow.CountCategories(["Other"]);

        Assert.Equal(1, counts.GetValueOrDefault("Other"));
        Assert.Equal(0, counts.GetValueOrDefault("General"));
        Assert.Single(counts);

        var settings = new AppSettings();
        var nav = MainWindow.BuildCategoryNavItems(settings, ["Other"]);
        MainWindow.ApplyCategoryCounts(nav, counts, total: 1, grabberTotal: 0);

        var allItem = Assert.Single(nav, i => i.Tag == "All");
        var otherItem = Assert.Single(nav, i => i.Tag == "Other");
        var generalItem = Assert.Single(nav, i => i.Tag == "General");

        Assert.Equal(1, allItem.Count);
        Assert.Equal(1, otherItem.Count);
        Assert.Equal(0, generalItem.Count);
    }

    [Fact]
    public void OrganizerAndLegacyAliases_CountIndependentlyWithoutMirroring()
    {
        string?[] rows = ["Audio", "Videos", "Installers", "Other", null, ""];
        var counts = MainWindow.CountCategories(rows);

        Assert.Equal(1, counts.GetValueOrDefault("Audio"));
        Assert.Equal(0, counts.GetValueOrDefault("Music"));
        Assert.Equal(1, counts.GetValueOrDefault("Videos"));
        Assert.Equal(0, counts.GetValueOrDefault("Video"));
        Assert.Equal(1, counts.GetValueOrDefault("Installers"));
        Assert.Equal(0, counts.GetValueOrDefault("Programs"));
        Assert.Equal(1, counts.GetValueOrDefault("Other"));
        Assert.Equal(2, counts.GetValueOrDefault("General"));
    }

    [Fact]
    public void RailConstruction_ExposesRowOrganizerCategories_AndKeepsSpecialTagsExcluded()
    {
        var settings = new AppSettings
        {
            CategoryTree = [new UserCategory { Name = "Custom Research" }],
            LibraryAdditionalCategories = ["Custom Research"]
        };

        string?[] rowCategories =
        [
            "Other",
            "Audio",
            "Videos",
            "Installers",
            "General",
            "",
            "Grabber",
            "All Categories",
            "Grabber Projects"
        ];

        var nav = MainWindow.BuildCategoryNavItems(settings, rowCategories);
        var tags = nav.Select(i => i.Tag).ToList();

        Assert.Contains("Other", tags);
        Assert.Contains("Audio", tags);
        Assert.Contains("Videos", tags);
        Assert.Contains("Installers", tags);
        Assert.Contains("Custom Research", tags);
        Assert.Single(tags, t => string.Equals(t, "General", StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain("Grabber", tags, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("All Categories", tags, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Grabber Projects", tags, StringComparer.OrdinalIgnoreCase);
    }
}
