using Gannet.Core.I18n;
using Xunit;

namespace Gannet.Core.Tests.Localization;

public class PseudolocalizerAndRtlTests
{
    [Fact]
    public void Pseudolocalization_ExpandsBy40PercentFramesAndAccents()
    {
        const string source = "Download";
        var pseudo = Pseudolocalizer.Pseudolocalize(source);
        Assert.StartsWith("[", pseudo);
        Assert.EndsWith("]", pseudo);
        Assert.Contains('å', pseudo);
        Assert.NotEqual(source, pseudo);
        Assert.True(pseudo.Length >= source.Length * 1.4, $"len={pseudo.Length}");
    }

    [Fact]
    public void Placeholders_SurviveVerbatimAndStringFormatStillWorks()
    {
        const string source = "Downloading {0} of {1:N1}";
        var pseudo = Pseudolocalizer.Pseudolocalize(source);
        Assert.Contains("{0}", pseudo);
        Assert.Contains("{1:N1}", pseudo);
        Assert.True(Pseudolocalizer.PlaceholdersPreserved(source, pseudo));
        var formatted = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            pseudo, "file.bin", 1.5d);
        Assert.Contains("file.bin", formatted);

        // Named tokens are preserved byte-for-byte even though string.Format is positional.
        const string named = "Saved to {fileName}";
        Assert.Contains("{fileName}", Pseudolocalizer.Pseudolocalize(named));
    }

    [Fact]
    public void LocalizationService_ResolvesDirectionsForRtlAndPseudoCultures()
    {
        var service = new LocalizationService();
        service.SetCulture("en-US");
        Assert.Equal(TextDirection.LeftToRight, service.CurrentDirection);
        Assert.False(service.IsRightToLeft);

        service.SetCulture("qps-ploc");
        Assert.Equal(TextDirection.LeftToRight, service.CurrentDirection);
        Assert.NotEqual("Download", service.GetString("UX.Download"));

        foreach (var tag in new[] { "ar-SA", "he-IL", "ur-PK", "qps-plocm" })
        {
            service.SetCulture(tag);
            Assert.Equal(TextDirection.RightToLeft, service.CurrentDirection);
            Assert.True(service.IsRightToLeft);
            Assert.StartsWith("\u200F", service.GetString("UX.Download"));
        }
        Assert.Equal(10, service.GetSupportedLocales().Count);
    }
}
