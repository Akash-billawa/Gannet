using Gannet.Core.AppConfiguration;
using Gannet.Core.Errors;
using Gannet.Core.I18n;
using Xunit;

namespace Gannet.Core.Tests.Localization;

public class LocalizationCiGateTests
{
    [Fact]
    public void FullCatalog_PassesPseudolocalizationAndTerminologyGate()
    {
        var entries = CoreStringCatalog.AllStrings();
        Assert.True(entries.Count >= 100, $"keyCount={entries.Count}");
        var report = LocalizationCiAuditor.Audit();
        Assert.Equal(entries.Count, report.KeyCount);
        Assert.True(report.IsClean, string.Join(" | ", report.Issues.Select(i => $"{i.Key}:{i.Code}")));
        Assert.Empty(report.Issues);
        Assert.All(report.ExpansionChecks, check =>
        {
            Assert.True(check.IsSurvivable, check.Key);
            Assert.True(check.ExpansionRatio >= 1.4, check.Key);
            Assert.True(check.PlaceholdersPreserved, check.Key);
            Assert.True(check.FormatSurvived, check.Key);
            Assert.True(check.RtlSurvived, check.Key);
        });
    }

    [Fact]
    public void Auditor_DetectsEmptyDuplicateAndJargonEntries()
    {
        var entries = new[]
        {
            new KeyValuePair<string, string>("A", "Download"),
            new KeyValuePair<string, string>("A", "Resume"),
            new KeyValuePair<string, string>("B", "   "),
            new KeyValuePair<string, string>("C", "Socket timeout")
        };
        var report = LocalizationCiAuditor.Audit(entries);
        Assert.Contains(report.Issues, i => i.Code == "DUPLICATE_KEY");
        Assert.Contains(report.Issues, i => i.Code == "EMPTY_VALUE");
        Assert.Contains(report.Issues, i => i.Code == "INTERNAL_JARGON");
        Assert.False(report.IsClean);
    }

    [Fact]
    public void AllErrorCodesAndCanonicalLabels_ResolveInEveryPseudoCulture()
    {
        var service = new LocalizationService();
        foreach (var tag in new[] { "en-US", "qps-ploc", "qps-plocm" })
        {
            service.SetCulture(tag);
            foreach (var code in Enum.GetValues<GannetErrorCode>())
            {
                foreach (var suffix in new[] { "Title", "Message", "Action" })
                {
                    var value = service.GetString($"Error.{code}.{suffix}");
                    Assert.False(string.IsNullOrWhiteSpace(value), $"{tag}/{code}/{suffix}");
                    Assert.DoesNotContain("(missing text:", value, StringComparison.Ordinal);
                }
            }
            foreach (var label in CanonicalUiTerminology.Labels.Keys)
            {
                var value = service.GetString("UX." + label);
                Assert.False(string.IsNullOrWhiteSpace(value), $"{tag}/{label}");
                Assert.DoesNotContain("(missing text:", value, StringComparison.Ordinal);
            }
        }
    }
}
