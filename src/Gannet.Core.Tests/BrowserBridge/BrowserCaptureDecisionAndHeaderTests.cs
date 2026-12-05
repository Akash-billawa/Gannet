using System.Text;
using System.Text.Json;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.BrowserBridge;

public class BrowserCaptureDecisionAndHeaderTests
{
    private static BrowserCaptureConfig Config(bool enabled = true, bool bypass = false)
        => new(enabled, bypass, 1024,
            new[] { "example.com", "*.ads.test" },
            new[] { "zip", "exe" }, new[] { "application/zip" },
            TimeSpan.FromMilliseconds(1500), 50);

    private static CaptureCandidate Candidate(string url = "https://cdn.test/file.zip",
        string? name = "file.zip", string? type = "application/zip", long size = 4096)
        => new(url, name, type, size);

    [Fact]
    public async Task DecisionTree_CoversEveryBranchInPriorityOrder()
    {
        var engine = new BrowserCaptureDecisionEngine();
        Assert.Equal(CaptureDecisionReason.IntegrationDisabled,
            (await engine.EvaluateAsync(Candidate(), Config(enabled: false))).Reason);
        Assert.Equal(CaptureDecisionReason.BypassKeyHeld,
            (await engine.EvaluateAsync(Candidate(), Config(bypass: true))).Reason);
        foreach (var url in new[] { "blob:https://cdn.test/guid", "data:text/plain,hi", "file:///C:/x.zip" })
            Assert.Equal(CaptureDecisionReason.SchemeOrSecurityBlocked,
                (await engine.EvaluateAsync(Candidate(url), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.SchemeOrSecurityBlocked,
            (await engine.EvaluateAsync(Candidate("http://169.254.169.254/latest"), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.HostExcluded,
            (await engine.EvaluateAsync(Candidate("https://example.com/a.zip"), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.HostExcluded,
            (await engine.EvaluateAsync(Candidate("https://sub.ads.test/a.zip"), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.Capture,
            (await engine.EvaluateAsync(Candidate("https://myads.test/a.zip"), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.BelowMinimumSize,
            (await engine.EvaluateAsync(Candidate(size: 10), Config())).Reason);
        Assert.Equal(CaptureDecisionReason.TypeNotCaptured,
            (await engine.EvaluateAsync(Candidate(name: "song.mp3", type: "audio/mpeg"), Config())).Reason);

        Assert.Equal(CaptureDecisionReason.FallbackToBrowser,
            (await engine.EvaluateAsync(Candidate(), Config(), () => Task.FromResult(false))).Reason);
        var slowConfig = Config() with { HandshakeTimeout = TimeSpan.FromMilliseconds(1) };
        Assert.Equal(CaptureDecisionReason.FallbackToBrowser,
            (await engine.EvaluateAsync(Candidate(), slowConfig,
                async () => { await Task.Delay(5000); return true; })).Reason);

        var good = await engine.EvaluateAsync(Candidate(), Config(), () => Task.FromResult(true));
        Assert.Equal(CaptureDecisionReason.Capture, good.Reason);
        Assert.True(good.ShouldCapture);
        Assert.Equal("cdn.test", good.NormalizedUri!.Host);
    }

    [Fact]
    public void HeaderSanitizer_RoutesSecretsOnlyToRamStore()
    {
        using var store = new EphemeralSessionHeaderStore();
        var sanitizer = new BrowserHeaderSanitizerAndHandoff(store);
        var origin = new Uri("https://cdn.test/");
        var id = Guid.NewGuid();
        const string secret = "SUPERSECRET-COOKIE";
        var headers = new Dictionary<string, string>
        {
            ["Cookie"] = "sid=" + secret,
            ["Referer"] = "https://cdn.test/page",
            ["User-Agent"] = "Gannet-Test",
            ["Origin"] = "https://cdn.test",
            ["X-Forwarded-For"] = "1.2.3.4",
            ["X-Tracker"] = "evil",
            ["Authorization"] = "Bearer SUPERSECRET-TOKEN"
        };

        var filtered = sanitizer.Sanitize(id, origin, headers);
        Assert.Equal("https://cdn.test/page", filtered.Referer);
        Assert.Equal("Gannet-Test", filtered.UserAgent);
        Assert.Equal("https://cdn.test", filtered.Origin);
        Assert.True(filtered.HasSessionCookieInRam);

        var json = JsonSerializer.Serialize(filtered);
        Assert.DoesNotContain(secret, json);
        Assert.DoesNotContain("SUPERSECRET-TOKEN", json);
        Assert.DoesNotContain("sid=", json);
        Assert.DoesNotContain("X-Forwarded-For", json);
        Assert.Equal(1, store.ActiveEntryCount);

        string? observed = null;
        Assert.True(store.TryUseOriginHeaders(id, origin,
            (ReadOnlySpan<byte> cookie, ReadOnlySpan<byte> auth) => observed = Encoding.UTF8.GetString(cookie)));
        Assert.Contains(secret, observed);
        Assert.False(store.TryUseOriginHeaders(id, new Uri("https://evil.test/"),
            (ReadOnlySpan<byte> c, ReadOnlySpan<byte> a) => { }));

        Assert.True(store.PurgeDownload(id));
        Assert.Equal(0, store.ActiveEntryCount);
    }

    [Fact]
    public void HeaderSanitizer_StripsCrLfAndOversizedValues()
    {
        using var store = new EphemeralSessionHeaderStore();
        var sanitizer = new BrowserHeaderSanitizerAndHandoff(store);
        var headers = new Dictionary<string, string>
        {
            ["Referer"] = "https://cdn.test/a\r\nSet-Cookie: evil=1",
            ["User-Agent"] = new string('x', 40_000)
        };
        var filtered = sanitizer.Sanitize(Guid.NewGuid(), new Uri("https://cdn.test/"), headers);
        Assert.DoesNotContain("\r", filtered.Referer);
        Assert.DoesNotContain("\n", filtered.Referer);
        Assert.Null(filtered.UserAgent);
        Assert.False(filtered.HasSessionCookieInRam);
    }
}
