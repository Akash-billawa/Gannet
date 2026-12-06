using System.IO;
using System.Reflection;
using Xunit;

namespace Gannet.Shell.Tests;

public class GitHubResumeConversionTests
{
    private static MethodInfo GetPrepareResumeMethod()
    {
        var method = typeof(DownloadManager).GetMethod(
            "PrepareResume",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return method!;
    }

    [Fact]
    public void PrepareResume_GitHubBlobPdf_ConvertsUrlToRaw()
    {
        const string blobUrl = "https://github.com/anthropics/formal-math/blob/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        const string rawUrl = "https://raw.githubusercontent.com/anthropics/formal-math/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        var missingJournal = Path.Combine(Path.GetTempPath(), $"gannet-missing-{Guid.NewGuid():N}.state.json");

        var row = new DownloadRow
        {
            Url = blobUrl,
            JournalPath = missingJournal
        };

        GetPrepareResumeMethod().Invoke(null, new object[] { row });

        Assert.Equal(rawUrl, row.Url);
        Assert.True(row.NeedsFreshProbe);
        Assert.Equal(blobUrl, row.SourceUrl);
    }

    [Fact]
    public void PrepareResume_GitHubBlobPdf_PreservesPresetSourceUrl()
    {
        const string blobUrl = "https://github.com/anthropics/formal-math/blob/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        const string rawUrl = "https://raw.githubusercontent.com/anthropics/formal-math/main/lattices/papers/01-quasi-polynomial-quantum-algorithms.pdf";
        const string presetSourceUrl = "https://example.org/original-page";
        var missingJournal = Path.Combine(Path.GetTempPath(), $"gannet-missing-{Guid.NewGuid():N}.state.json");

        var row = new DownloadRow
        {
            Url = blobUrl,
            SourceUrl = presetSourceUrl,
            JournalPath = missingJournal
        };

        GetPrepareResumeMethod().Invoke(null, new object[] { row });

        Assert.Equal(rawUrl, row.Url);
        Assert.Equal(presetSourceUrl, row.SourceUrl);
    }

    [Fact]
    public void PrepareResume_NonGitHubUrl_LeavesUrlUnchanged()
    {
        const string otherUrl = "https://example.org/files/archive.tar.gz";
        var missingJournal = Path.Combine(Path.GetTempPath(), $"gannet-missing-{Guid.NewGuid():N}.state.json");

        var row = new DownloadRow
        {
            Url = otherUrl,
            JournalPath = missingJournal
        };

        GetPrepareResumeMethod().Invoke(null, new object[] { row });

        Assert.Equal(otherUrl, row.Url);
        Assert.True(row.NeedsFreshProbe);
    }

    [Fact]
    public void BuildClient_DoesNotImposeShortConnectTimeout()
    {
        var shellSource = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", "DownloadManager.cs"));
        var cs = File.ReadAllText(shellSource);

        var start = cs.IndexOf("internal static HttpClient BuildClient(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = cs.IndexOf("var effectiveBindAddress", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var prelude = cs[start..end];
        Assert.DoesNotContain("ConnectTimeout", prelude, StringComparison.Ordinal);
    }
}
