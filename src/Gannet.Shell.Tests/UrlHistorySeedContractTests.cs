using System.IO;
using Xunit;

namespace Gannet.Shell.Tests;

public class UrlHistorySeedContractTests
{
    private static string ShellSourcePath(string relative) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ExtractSeedBlock(string appSource)
    {
        const string anchor = "base.OnStartup(e);";
        const string nextSection = "if (catReport is not null)";
        var start = appSource.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(start >= 0, "Expected base.OnStartup(e); in App.xaml.cs.");

        var end = appSource.IndexOf(nextSection, start, StringComparison.Ordinal);
        Assert.True(end > start, "Expected catReport block after base.OnStartup(e); in App.xaml.cs.");

        return appSource[start..end];
    }

    [Fact]
    public void App_DeclaresSmokeUrlHistoryFileSwitch()
    {
        var cs = File.ReadAllText(ShellSourcePath("App.xaml.cs"));

        Assert.Contains("string? smokeUrlHistoryFile = null;", cs, StringComparison.Ordinal);
        Assert.Contains("case \"--smoke-url-history-file\" when i + 1 < e.Args.Length: smokeUrlHistoryFile = e.Args[++i]; break;", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void App_UrlHistorySeedBlock_IsGatedAndReadsBoundedTrimmedDeduplicatedLines()
    {
        var cs = File.ReadAllText(ShellSourcePath("App.xaml.cs"));
        var seedBlock = ExtractSeedBlock(cs);

        Assert.Contains("ProfileRoot.TestModeEnabled", seedBlock, StringComparison.Ordinal);
        Assert.Contains("smokeUrlHistoryFile", seedBlock, StringComparison.Ordinal);
        Assert.Contains("File.ReadLines(smokeUrlHistoryFile", seedBlock, StringComparison.Ordinal);
        Assert.Contains("Encoding.UTF8", seedBlock, StringComparison.Ordinal);
        Assert.Contains(".Trim()", seedBlock, StringComparison.Ordinal);
        Assert.Contains("StringComparer.OrdinalIgnoreCase", seedBlock, StringComparison.Ordinal);
        Assert.Contains(".Take(20)", seedBlock, StringComparison.Ordinal);
        Assert.Contains("AppSettings.Load()", seedBlock, StringComparison.Ordinal);
        Assert.Contains(".UrlHistory =", seedBlock, StringComparison.Ordinal);
        Assert.Contains(".Save()", seedBlock, StringComparison.Ordinal);
        Assert.Contains("try", seedBlock, StringComparison.Ordinal);
        Assert.Contains("catch", seedBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void App_UrlHistorySeedBlock_DoesNotLeaveProductionPathUngated()
    {
        var cs = File.ReadAllText(ShellSourcePath("App.xaml.cs"));
        var seedBlock = ExtractSeedBlock(cs);

        var gateIndex = seedBlock.IndexOf("ProfileRoot.TestModeEnabled", StringComparison.Ordinal);
        var readIndex = seedBlock.IndexOf("File.ReadLines(", StringComparison.Ordinal);
        var historyIndex = seedBlock.IndexOf(".UrlHistory", StringComparison.Ordinal);

        Assert.True(gateIndex >= 0, "Expected ProfileRoot.TestModeEnabled gate in seed block.");
        Assert.True(readIndex > gateIndex, "File.ReadLines must execute only after ProfileRoot.TestModeEnabled check.");
        Assert.True(historyIndex > gateIndex, "UrlHistory assignment must execute only after ProfileRoot.TestModeEnabled check.");

        var outsideSeedBlock = cs.Replace(seedBlock, string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(".UrlHistory", outsideSeedBlock, StringComparison.Ordinal);
    }
}
