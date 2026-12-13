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

    [Fact]
    public void RecordExtensionConnection_WritesSignalAndKeepsLatestPerOrigin()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nm-signal-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var t1 = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
            var t2 = new DateTime(2026, 12, 12, 10, 5, 0, DateTimeKind.Utc);
            var tOlder = new DateTime(2026, 12, 12, 9, 55, 0, DateTimeKind.Utc);

            Assert.True(NativeMessagingHost.RecordExtensionConnection(
                dir, NativeMessagingHost.DefaultChromiumExtensionId, "1.0.0", t1));
            Assert.True(NativeMessagingHost.RecordExtensionConnection(
                dir, NativeMessagingHost.DefaultFirefoxExtensionId, "1.0.0", t1));
            Assert.True(NativeMessagingHost.RecordExtensionConnection(
                dir, NativeMessagingHost.DefaultChromiumExtensionId, "1.0.1", t2));
            // Out-of-order older timestamp must not overwrite a newer record for the same origin.
            Assert.True(NativeMessagingHost.RecordExtensionConnection(
                dir, NativeMessagingHost.DefaultChromiumExtensionId, "0.9.9", tOlder));

            var signalPath = Path.Combine(dir, NativeMessagingHost.ExtensionConnectionsFile);
            Assert.True(File.Exists(signalPath));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp.*"));

            using var doc = JsonDocument.Parse(File.ReadAllText(signalPath));
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            var entries = doc.RootElement.EnumerateArray().ToList();
            Assert.Equal(2, entries.Count);

            var chromeEntry = entries.Single(e =>
                e.GetProperty("originId").GetString() == NativeMessagingHost.DefaultChromiumExtensionId);
            Assert.Equal("1.0.1", chromeEntry.GetProperty("version").GetString());
            Assert.Equal(t2, chromeEntry.GetProperty("utc").GetDateTime().ToUniversalTime());

            var firefoxEntry = entries.Single(e =>
                e.GetProperty("originId").GetString() == NativeMessagingHost.DefaultFirefoxExtensionId);
            Assert.Equal("1.0.0", firefoxEntry.GetProperty("version").GetString());
            Assert.Equal(t1, firefoxEntry.GetProperty("utc").GetDateTime().ToUniversalTime());
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RecordExtensionConnection_RecoversFromMalformedJsonAndRejectsEmptyInputs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nm-signal-corrupt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(NativeMessagingHost.RecordExtensionConnection("", "id", "1.0.0", DateTime.UtcNow));
            Assert.False(NativeMessagingHost.RecordExtensionConnection(dir, "  ", "1.0.0", DateTime.UtcNow));

            var signalPath = Path.Combine(dir, NativeMessagingHost.ExtensionConnectionsFile);
            File.WriteAllText(signalPath, "{ not valid json");

            var now = new DateTime(2026, 12, 12, 11, 0, 0, DateTimeKind.Utc);
            Assert.True(NativeMessagingHost.RecordExtensionConnection(
                dir, NativeMessagingHost.DefaultEdgeExtensionId, null, now));

            using var doc = JsonDocument.Parse(File.ReadAllText(signalPath));
            var entry = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(NativeMessagingHost.DefaultEdgeExtensionId, entry.GetProperty("originId").GetString());
            Assert.Equal(string.Empty, entry.GetProperty("version").GetString());
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void TryParseExtensionHello_ExtractsIdAndVersionFromValidHello()
    {
        var frame = Encoding.UTF8.GetBytes(
            """{"type":"hello","extensionId":"haeddpbbkachpmpefgcpcpifedljcicm","version":"1.2.3","reqId":"nb_1_123"}""");

        Assert.True(NativeMessagingHost.TryParseExtensionHello(frame, out var id, out var version));
        Assert.Equal("haeddpbbkachpmpefgcpcpifedljcicm", id);
        Assert.Equal("1.2.3", version);

        var withoutVersion = Encoding.UTF8.GetBytes(
            """{"type":"hello","extensionId":"gannet-connector@example.com"}""");
        Assert.True(NativeMessagingHost.TryParseExtensionHello(withoutVersion, out var id2, out var version2));
        Assert.Equal("gannet-connector@example.com", id2);
        Assert.Equal(string.Empty, version2);
    }

    [Theory]
    [InlineData("""{"type":"hello"}""")]
    [InlineData("""{"type":"hello","extensionId":""}""")]
    [InlineData("""{"type":"hello","extensionId":"   "}""")]
    [InlineData("""{"type":"hello","extensionId":123,"version":"1.0.0"}""")]
    [InlineData("""{"type":"hello","extensionId":"haeddpbbkachpmpefgcpcpifedljcicm","version":123}""")]
    [InlineData("""{"type":"gannet-status","extensionId":"haeddpbbkachpmpefgcpcpifedljcicm","version":"1.0.0"}""")]
    [InlineData("""{"url":"https://example.com/file.zip"}""")]
    [InlineData("""["hello"]""")]
    [InlineData("""{not valid json""")]
    [InlineData("")]
    public void TryParseExtensionHello_RejectsInvalidFrames(string payload)
    {
        var frame = Encoding.UTF8.GetBytes(payload);

        Assert.False(NativeMessagingHost.TryParseExtensionHello(frame, out var id, out var version));
        Assert.Equal(string.Empty, id);
        Assert.Equal(string.Empty, version);
    }
}
