using System;
using System.Linq;
using System.Text.Json;
using ReaDM.Core.Networking;
using Xunit;

namespace ReaDM.Core.Tests;

public class NativeMessagingHostTests
{
    private const string Exe = @"C:\REA\ReaDM\host\ReaDM.Host.exe";

    [Fact]
    public void ChromiumManifestUsesAllowedOrigins()
    {
        var json = new NativeMessagingHost { HostExePath = Exe }.ChromiumManifestJson();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("com.readm.host", root.GetProperty("name").GetString());
        Assert.Equal("stdio", root.GetProperty("type").GetString());
        Assert.Equal(Exe, root.GetProperty("path").GetString());
        // Chromium shape: origins, and no Firefox key.
        var origins = root.GetProperty("allowed_origins").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        Assert.Contains("chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/", origins);
        Assert.False(root.TryGetProperty("allowed_extensions", out _));
    }

    [Fact]
    public void FirefoxManifestUsesAllowedExtensions()
    {
        var json = new NativeMessagingHost { HostExePath = Exe }.FirefoxManifestJson();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("com.readm.host", root.GetProperty("name").GetString());
        Assert.Equal(Exe, root.GetProperty("path").GetString());
        var ids = root.GetProperty("allowed_extensions").EnumerateArray()
            .Select(e => e.GetString()).ToList();
        Assert.Contains("readm-connector@example.com", ids);
        // The Firefox build never carries the Chromium allow-list key.
        Assert.False(root.TryGetProperty("allowed_origins", out _));
    }

    [Fact]
    public void BackslashPathSurvivesSerialization()
    {
        var host = new NativeMessagingHost { HostExePath = @"C:\Program Files\ReaDM\host\ReaDM.Host.exe" };
        using var doc = JsonDocument.Parse(host.FirefoxManifestJson());
        Assert.Equal(@"C:\Program Files\ReaDM\host\ReaDM.Host.exe",
            doc.RootElement.GetProperty("path").GetString());
    }

    [Fact]
    public void BareChromiumIdsAreExpandedToOrigins()
    {
        var origins = NativeMessagingHost.ChromiumOrigins(new[] { "abcd1234abcd1234abcd1234abcd1234" });
        Assert.Equal("chrome-extension://abcd1234abcd1234abcd1234abcd1234/", Assert.Single(origins));
    }

    [Fact]
    public void FullOriginsAreLeftAlone()
    {
        var origins = NativeMessagingHost.ChromiumOrigins(new[] { "chrome-extension://abc/" });
        Assert.Equal("chrome-extension://abc/", Assert.Single(origins));
    }

    [Fact]
    public void IdsFileOverridesBothShapes()
    {
        var host = NativeMessagingHost.Load(Exe,
            "{\"allowed_origins\":[\"chrome-extension://storeid123/\"],\"allowed_extensions\":[\"owner@id.example\"]}");
        using var chromium = JsonDocument.Parse(host.ChromiumManifestJson());
        Assert.Equal("chrome-extension://storeid123/",
            Assert.Single(chromium.RootElement.GetProperty("allowed_origins").EnumerateArray()).GetString());
        using var firefox = JsonDocument.Parse(host.FirefoxManifestJson());
        Assert.Equal("owner@id.example",
            Assert.Single(firefox.RootElement.GetProperty("allowed_extensions").EnumerateArray()).GetString());
    }

    [Fact]
    public void BrokenOrEmptyIdsFileFallsBackToDefaults()
    {
        foreach (var text in new[] { "", "   ", "{ not json", "{\"allowed_origins\":[],\"allowed_extensions\":[]}" })
        {
            var host = NativeMessagingHost.Load(Exe, text);
            Assert.Contains("readm-connector@example.com", host.FirefoxExtensionIds);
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
        Assert.Equal("com.readm.host.json", NativeMessagingHost.ChromiumManifestFile);
        Assert.Equal("com.readm.host.firefox.json", NativeMessagingHost.FirefoxManifestFile);
    }

    [Fact]
    public void PrimaryFirefoxIdIsFirstOrDefault()
    {
        Assert.Equal("readm-connector@example.com",
            new NativeMessagingHost { HostExePath = Exe }.PrimaryFirefoxExtensionId);
        Assert.Equal("first@id", new NativeMessagingHost
        {
            HostExePath = Exe,
            FirefoxExtensionIds = new[] { "first@id", "second@id" }
        }.PrimaryFirefoxExtensionId);
    }
}
