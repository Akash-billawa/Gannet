using Gannet.Core.CommandLine;
using Xunit;

namespace Gannet.Core.Tests;

public class IdmCliArgsTests
{
    [Fact]
    public void Parse_EmptyArgs_ReturnsNoCli()
    {
        var cli = IdmCliArgs.Parse(Array.Empty<string>());
        Assert.False(cli.HasCli);
        Assert.Null(cli.DownloadUrl);
        Assert.Null(cli.LocalPath);
        Assert.Null(cli.LocalFileName);
        Assert.False(cli.Silent);
        Assert.False(cli.AddToQueue);
        Assert.False(cli.StartQueue);
        Assert.False(cli.ExitOnSuccess);
        Assert.False(cli.HangUp);
    }

    [Fact]
    public void Parse_StandardDownloadUrl_ParsedCorrectly()
    {
        var args = new[] { "/d", "https://example.com/file.zip" };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.Equal("https://example.com/file.zip", cli.DownloadUrl);
        Assert.Null(cli.LocalPath);
        Assert.Null(cli.LocalFileName);
        Assert.False(cli.Silent);
        Assert.False(cli.AddToQueue);
    }

    [Fact]
    public void Parse_FullIdmOptions_ParsedCorrectly()
    {
        var args = new[]
        {
            "/d", "https://example.com/archive.tar.gz",
            "/p", @"C:\Downloads\Archives",
            "/f", "custom_name.tar.gz",
            "/q",
            "/h",
            "/n",
            "/a"
        };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.Equal("https://example.com/archive.tar.gz", cli.DownloadUrl);
        Assert.Equal(@"C:\Downloads\Archives", cli.LocalPath);
        Assert.Equal("custom_name.tar.gz", cli.LocalFileName);
        Assert.True(cli.ExitOnSuccess);
        Assert.True(cli.HangUp);
        Assert.True(cli.Silent);
        Assert.True(cli.AddToQueue);
        Assert.False(cli.StartQueue);
    }

    [Fact]
    public void Parse_DashPrefixAndColonSyntax_ParsedCorrectly()
    {
        var args = new[]
        {
            "-d:https://mirror.org/linux.iso",
            "-p:D:\\ISOs",
            "-f=ubuntu.iso",
            "-n",
            "-a",
            "-s"
        };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.Equal("https://mirror.org/linux.iso", cli.DownloadUrl);
        Assert.Equal(@"D:\ISOs", cli.LocalPath);
        Assert.Equal("ubuntu.iso", cli.LocalFileName);
        Assert.True(cli.Silent);
        Assert.True(cli.AddToQueue);
        Assert.True(cli.StartQueue);
    }

    [Fact]
    public void Parse_StartQueueOnly_ParsedCorrectly()
    {
        var args = new[] { "/s" };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.True(cli.StartQueue);
        Assert.Null(cli.DownloadUrl);
    }

    [Fact]
    public void Parse_CaseInsensitivity_Supported()
    {
        var args = new[] { "/D", "https://foo.bar/baz.mp4", "/P", "C:\\Video", "/F", "baz.mp4", "/Q", "/N" };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.Equal("https://foo.bar/baz.mp4", cli.DownloadUrl);
        Assert.Equal("C:\\Video", cli.LocalPath);
        Assert.Equal("baz.mp4", cli.LocalFileName);
        Assert.True(cli.ExitOnSuccess);
        Assert.True(cli.Silent);
    }

    [Fact]
    public void Parse_QuotedArguments_QuotesStripped()
    {
        var args = new[] { "/d", "\"https://foo.bar/test.bin\"", "/p", "\"C:\\My Downloads\"", "/f", "\"My File.bin\"" };
        var cli = IdmCliArgs.Parse(args);
        Assert.True(cli.HasCli);
        Assert.Equal("https://foo.bar/test.bin", cli.DownloadUrl);
        Assert.Equal("C:\\My Downloads", cli.LocalPath);
        Assert.Equal("My File.bin", cli.LocalFileName);
    }

    [Fact]
    public void Parse_SmokeArgs_DoNotCollide()
    {
        var args = new[] { "--smoke-url", "https://example.com/test", "--smoke-dir", "C:\\temp" };
        var cli = IdmCliArgs.Parse(args);
        Assert.False(cli.HasCli);
        Assert.Null(cli.DownloadUrl);
        Assert.Null(cli.LocalPath);
    }

    [Fact]
    public void Parse_StandaloneCommands_AreValid()
    {
        var download = IdmCliArgs.Parse(new[] { "/d", "https://example.com/a.zip" });
        Assert.True(download.IsValid);
        Assert.Empty(download.Errors);

        var start = IdmCliArgs.Parse(new[] { "/s" });
        Assert.True(start.IsValid);
        Assert.Empty(start.Errors);

        var both = IdmCliArgs.Parse(new[] { "/d", "https://example.com/a.zip", "/s" });
        Assert.True(both.IsValid);
        Assert.True(both.StartQueue);
    }

    [Fact]
    public void Parse_DependentFlagsWithoutDownload_AreInvalid()
    {
        var cases = new (string[] Args, string Flag)[]
        {
            (new[] { "/a" }, "/a"),
            (new[] { "/h" }, "/h"),
            (new[] { "/n" }, "/n"),
            (new[] { "/q" }, "/q"),
            (new[] { "/f", "name.bin" }, "/f"),
            (new[] { "/p", @"C:\temp" }, "/p")
        };

        foreach (var (args, flag) in cases)
        {
            var cli = IdmCliArgs.Parse(args);
            Assert.True(cli.HasCli);
            Assert.False(cli.IsValid);
            Assert.Contains(cli.Errors, error => error.Contains(flag, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Parse_MissingValues_AreInvalid()
    {
        var noUrl = IdmCliArgs.Parse(new[] { "/d" });
        Assert.False(noUrl.IsValid);
        Assert.Contains(noUrl.Errors, error => error.Contains("/d", StringComparison.Ordinal));

        var switchAfterD = IdmCliArgs.Parse(new[] { "/d", "/q" });
        Assert.False(switchAfterD.IsValid);
        Assert.Null(switchAfterD.DownloadUrl);
        Assert.True(switchAfterD.ExitOnSuccess);
        Assert.Contains(switchAfterD.Errors, error => error.Contains("/d", StringComparison.Ordinal));

        var noPath = IdmCliArgs.Parse(new[] { "/d", "https://example.com/a.zip", "/p" });
        Assert.False(noPath.IsValid);
        Assert.Contains(noPath.Errors, error => error.Contains("/p", StringComparison.Ordinal));

        var noName = IdmCliArgs.Parse(new[] { "/d", "https://example.com/a.zip", "/f" });
        Assert.False(noName.IsValid);
        Assert.Contains(noName.Errors, error => error.Contains("/f", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_UnknownSwitch_IsInvalid_AndSmokeArgsAreIgnored()
    {
        var unknown = IdmCliArgs.Parse(new[] { "/x" });
        Assert.True(unknown.HasCli);
        Assert.False(unknown.IsValid);
        Assert.Contains(unknown.Errors, error => error.Contains("Unknown option '/x'", StringComparison.Ordinal));

        var smoke = IdmCliArgs.Parse(new[] { "--smoke-url", "https://example.com/a.zip", "--smoke-dir", "C:\\temp" });
        Assert.False(smoke.HasCli);
        Assert.True(smoke.IsValid);
        Assert.Empty(smoke.Errors);

        var hangUp = IdmCliArgs.Parse(new[] { "/d", "https://example.com/a.zip", "/h" });
        Assert.True(hangUp.IsValid);
        Assert.True(hangUp.HangUp);
    }
}
