using System;
using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ChangelogPromptTests
{
    private const string SampleMarkdown = """
        # Gannet changelog

        ## [Unreleased]

        - Pending item

        ## [1.0.5] - 2026-12-07

        ### Fixed
        - Fixed startup timing issue

        ## [1.0.0] - Initial

        - First release
        """;

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("   ", "1.0.4", false)]
    [InlineData("1.0.5", "1.0.5", false)]
    [InlineData("1.0.5-RC1", "1.0.5-rc1", false)]
    [InlineData(" 1.0.5 ", "1.0.5\n", false)]
    [InlineData("1.0.5", null, true)]
    [InlineData("1.0.5", "", true)]
    [InlineData("1.0.5", "1.0.4", true)]
    [InlineData(" 1.0.6 ", " 1.0.5 ", true)]
    public void ShouldShow_EvaluatesVersionComparison(string? current, string? lastSeen, bool expected)
    {
        Assert.Equal(expected, ChangelogPrompt.ShouldShow(current, lastSeen));
    }

    [Fact]
    public void MarkerRoundTrip_MissingReadsNull_WriteCreatesAndReadsBack()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-changelog-tests-" + Guid.NewGuid().ToString("N"));
        var markerPath = Path.Combine(tempDir, "nested", ChangelogPrompt.MarkerFileName);

        try
        {
            Assert.Null(ChangelogPrompt.ReadLastSeenVersion(markerPath));

            ChangelogPrompt.WriteLastSeenVersion(markerPath, " 1.0.5\n");

            Assert.Equal("1.0.5", ChangelogPrompt.ReadLastSeenVersion(markerPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractVersionSection_ReturnsMatchingSectionOnly()
    {
        var section = ChangelogDigest.ExtractVersionSection(SampleMarkdown.Replace("\n", "\r\n"), "1.0.5");

        Assert.NotNull(section);
        Assert.Contains("## [1.0.5] - 2026-12-07", section, StringComparison.Ordinal);
        Assert.Contains("### Fixed", section, StringComparison.Ordinal);
        Assert.Contains("Fixed startup timing issue", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Unreleased", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Initial", section, StringComparison.Ordinal);
    }

    [Fact]
    public void ExtractVersionSection_AcceptsUnbracketedHeading()
    {
        const string unbracketed = """
            ## [Unreleased]
            - Pending

            ## 1.0.5 - 2026-12-07
            - Unbracketed release note

            ## 1.0.0 - Initial
            - Initial
            """;

        var section = ChangelogDigest.ExtractVersionSection(unbracketed, "1.0.5");

        Assert.NotNull(section);
        Assert.Contains("## 1.0.5 - 2026-12-07", section, StringComparison.Ordinal);
        Assert.Contains("Unbracketed release note", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Unreleased", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Initial", section, StringComparison.Ordinal);

        const string bareHeading = """
            ## 1.0.5
            - Bare heading note
            """;
        var bareSection = ChangelogDigest.ExtractVersionSection(bareHeading, "1.0.5");
        Assert.NotNull(bareSection);
        Assert.Contains("Bare heading note", bareSection, StringComparison.Ordinal);
    }

    [Fact]
    public void ExtractVersionSection_ReturnsNullWhenMissingOrPrefixMismatch()
    {
        Assert.Null(ChangelogDigest.ExtractVersionSection(SampleMarkdown, "1.0.6"));
        Assert.Null(ChangelogDigest.ExtractVersionSection(SampleMarkdown, "1.0.50"));

        const string with1050 = """
            ## [1.0.50] - 2026-12-08
            - Fifty release
            """;
        Assert.Null(ChangelogDigest.ExtractVersionSection(with1050, "1.0.5"));
    }
}
