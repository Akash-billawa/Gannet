using ReaDM.Core.CommandLine;
using Xunit;

namespace ReaDM.Core.Tests;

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
}
