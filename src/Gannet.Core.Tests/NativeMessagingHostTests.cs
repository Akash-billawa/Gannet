using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests;

public class NativeMessagingHostTests
{
    private const string Exe = @"C:\Program Files\Gannet\host\Gannet.Host.exe";

    [Fact]
    public void ChromiumManifestUsesAllowedOrigins()
    {
        var json = new NativeMessagingHost { HostExePath = Exe }.ChromiumManifestJson();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("com.gannet.host", root.GetProperty("name").GetString());
        Assert.Equal("stdio", root.GetProperty("type").GetString());
        Assert.Equal(Exe, root.GetProperty("path").GetString());
        // Chromium shape: origins, and no Firefox key.
        var origins = root.GetProperty("allowed_origins").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        Assert.Contains("chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/", origins);
        Assert.Equal(1, origins.Count(o => o == NativeMessagingHost.DefaultEdgeOrigin));
        Assert.Equal(2, origins.Count);
        Assert.False(root.TryGetProperty("allowed_extensions", out _));
        Assert.Equal("Gannet native messaging host", root.GetProperty("description").GetString());
    }

    [Fact]
    public void FirefoxManifestUsesAllowedExtensions()
    {
        var json = new NativeMessagingHost { HostExePath = Exe }.FirefoxManifestJson();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("com.gannet.host", root.GetProperty("name").GetString());
        Assert.Equal(Exe, root.GetProperty("path").GetString());
        var ids = root.GetProperty("allowed_extensions").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        Assert.Contains("gannet-connector@example.com", ids);
        // The Firefox build never carries the Chromium allow-list key.
        Assert.False(root.TryGetProperty("allowed_origins", out _));
    }

    [Fact]
    public void BackslashPathSurvivesSerialization()
    {
        var host = new NativeMessagingHost { HostExePath = @"C:\Program Files\Gannet\host\Gannet.Host.exe" };
        using var doc = JsonDocument.Parse(host.FirefoxManifestJson());
        Assert.Equal(@"C:\Program Files\Gannet\host\Gannet.Host.exe",
            doc.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void BareChromiumIdsAreExpandedToOrigins()
    {
        var origins = NativeMessagingHost.ChromiumOrigins(new[] { "abcdefghijklmnopabcdefghijklmnop" });
        Assert.Equal("chrome-extension://abcdefghijklmnopabcdefghijklmnop/", Assert.Single(origins));
    }

    [Fact]
    public void FullOriginsAreLeftAlone()
    {
        var origins = NativeMessagingHost.ChromiumOrigins(new[] { "chrome-extension://abcdefghijklmnopabcdefghijklmnop/" });
        Assert.Equal("chrome-extension://abcdefghijklmnopabcdefghijklmnop/", Assert.Single(origins));
    }

    [Fact]
    public void IdsFileMergesChromiumOriginsAndOverridesFirefox()
    {
        const string customId = "abcdefghijklmnopabcdefghijklmnop";
        var host = NativeMessagingHost.Load(Exe,
            $"{{\"allowed_origins\":[\"chrome-extension://{customId}/\",\"{NativeMessagingHost.DefaultEdgeOrigin}\",\"0RDCKF9Q5Q5K\",\"*\"],\"allowed_extensions\":[\"owner@id.example\"]}}");
        using var chromium = JsonDocument.Parse(host.ChromiumManifestJson());
        var origins = chromium.RootElement.GetProperty("allowed_origins").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        Assert.Equal(3, origins.Count);
        Assert.Contains("chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/", origins);
        Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, origins);
        Assert.Contains($"chrome-extension://{customId}/", origins);

        using var firefox = JsonDocument.Parse(host.FirefoxManifestJson());
        Assert.Equal("owner@id.example",
            Assert.Single(firefox.RootElement.GetProperty("allowed_extensions").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("chrome-extension://*")]
    [InlineData("chrome-extension://*/")]
    [InlineData("0RDCKF9Q5Q5K")]
    [InlineData("http://evil.example/")]
    [InlineData("https://lipeffkghnaemgfdccaemgnkngoimglj/")]
    [InlineData("chrome-extension://<extension-id>/")]
    [InlineData("lipeffkghnaemgfdccaemgnkngoimgl")]   // 31 chars
    [InlineData("lipeffkghnaemgfdccaemgnkngoimglja")] // 33 chars
    [InlineData("LIPEFFKGHNAEMGFDCCAEMGNKNGOIMGLJ")]  // uppercase
    [InlineData("lipeffkghnaemgfdccaemgnkngoimgqz")]  // non-a-p chars q,z
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/background.html")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/?q=1")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/#frag")]
    [InlineData(" lipeffkghnaemgfdccaemgnkngoimglj ")]
    public void TryNormalizeChromiumOriginRejectsInvalidInputs(string? raw)
    {
        Assert.False(NativeMessagingHost.TryNormalizeChromiumOrigin(raw, out var origin));
        Assert.Equal(string.Empty, origin);
    }

    [Fact]
    public void TryNormalizeChromiumOriginAcceptsBareAndCanonicalAndNoTrailingSlash()
    {
        Assert.True(NativeMessagingHost.TryNormalizeChromiumOrigin(
            NativeMessagingHost.DefaultEdgeExtensionId, out var fromBare));
        Assert.Equal(NativeMessagingHost.DefaultEdgeOrigin, fromBare);

        Assert.True(NativeMessagingHost.TryNormalizeChromiumOrigin(
            "chrome-extension://" + NativeMessagingHost.DefaultEdgeExtensionId, out var fromNoSlash));
        Assert.Equal(NativeMessagingHost.DefaultEdgeOrigin, fromNoSlash);

        Assert.True(NativeMessagingHost.TryNormalizeChromiumOrigin(
            NativeMessagingHost.DefaultEdgeOrigin, out var fromCanonical));
        Assert.Equal(NativeMessagingHost.DefaultEdgeOrigin, fromCanonical);
    }

    [Fact]
    public void ChromiumOriginsFallsBackToBuiltInsOnlyWhenNothingValidRemains()
    {
        var fallback = NativeMessagingHost.ChromiumOrigins(new[] { "*", "0RDCKF9Q5Q5K", "http://evil" });
        Assert.Equal(2, fallback.Count);
        Assert.Contains("chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/", fallback);
        Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, fallback);

        const string custom = "abcdefghijklmnopabcdefghijklmnop";
        var configured = NativeMessagingHost.ChromiumOrigins(new[] { "*", custom, $"chrome-extension://{custom}" });
        Assert.Equal($"chrome-extension://{custom}/", Assert.Single(configured));
    }

    [Fact]
    public void TryWriteManifestAtomicReplacesContentAndHandlesLockedDestination()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nm-atomic-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, NativeMessagingHost.ChromiumManifestFile);
            Assert.True(NativeMessagingHost.TryWriteManifestAtomic(target, "{\"v\":1}"));
            Assert.Equal("{\"v\":1}", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp.*"));

            Assert.True(NativeMessagingHost.TryWriteManifestAtomic(target, "{\"v\":2}"));
            Assert.Equal("{\"v\":2}", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp.*"));

            using (var lockStream = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.False(NativeMessagingHost.TryWriteManifestAtomic(target, "{\"v\":3}"));
            }

            Assert.Equal("{\"v\":2}", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp.*"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void BrokenOrEmptyIdsFileFallsBackToDefaults()
    {
        foreach (var text in new[] { "", "   ", "{ not json", "{\"allowed_origins\":[],\"allowed_extensions\":[]}" })
        {
            var host = NativeMessagingHost.Load(Exe, text);
            Assert.Contains("gannet-connector@example.com", host.FirefoxExtensionIds);
            Assert.Contains(NativeMessagingHost.DefaultChromiumExtensionId, host.ChromiumExtensionIds);
        }
    }

    [Fact]
    public void EmptyHostExeThrows()
    {
        Assert.Throws<ArgumentException>(() => NativeMessagingHost.Load("  ", null));
    }

    [Fact]
    public void ManifestFileNamesAreDistinct()
    {
        Assert.NotEqual(NativeMessagingHost.ChromiumManifestFile, NativeMessagingHost.FirefoxManifestFile);
        Assert.Equal("com.gannet.host.json", NativeMessagingHost.ChromiumManifestFile);
        Assert.Equal("com.gannet.host.firefox.json", NativeMessagingHost.FirefoxManifestFile);
    }

    [Fact]
    public void PrimaryFirefoxIdIsFirstOrDefault()
    {
        Assert.Equal("gannet-connector@example.com",
            new NativeMessagingHost { HostExePath = Exe }.PrimaryFirefoxExtensionId);
        Assert.Equal("first@id", new NativeMessagingHost
        {
            HostExePath = Exe,
            FirefoxExtensionIds = new[] { "first@id", "second@id" }
        }.PrimaryFirefoxExtensionId);
    }
}
