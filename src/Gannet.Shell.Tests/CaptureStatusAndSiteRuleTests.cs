using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using Gannet.Core.Models;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Shell.Tests;

public class CaptureStatusAndSiteRuleTests
{
    [Fact]
    public async Task GetStatus_WithProvider_ReturnsAcceptedWithSnapshotPayload()
    {
        var snapshot = new CaptureStatusSnapshot(
            4096,
            3,
            new Dictionary<string, bool>
            {
                ["liveSpeed"] = true,
                ["bad-key!"] = true
            });
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            statusSnapshot: () => snapshot);

        var env = CaptureIpcProtocol.CreateEnvelope("GetStatus", "chromium", new { });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Accepted", status);
        Assert.Null(reason);
        Assert.True(payload.HasValue);
        Assert.Equal(4096L, payload.Value.GetProperty("totalSpeedBytesPerSec").GetInt64());
        Assert.Equal(3, payload.Value.GetProperty("activeCount").GetInt32());
        var caps = payload.Value.GetProperty("capabilities");
        Assert.True(caps.GetProperty("liveSpeed").GetBoolean());
        Assert.False(caps.TryGetProperty("bad-key!", out _));
    }

    [Fact]
    public async Task GetStatus_WithoutProvider_ReturnsAcceptedWithNullPayload()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask);

        var env = CaptureIpcProtocol.CreateEnvelope("GetStatus", "chromium", new { });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Accepted", status);
        Assert.Null(reason);
        Assert.Null(payload);
    }

    [Fact]
    public async Task GetStatus_WhenProviderThrows_ReturnsAcceptedWithNullPayload()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            statusSnapshot: () => throw new InvalidOperationException("boom"));

        var env = CaptureIpcProtocol.CreateEnvelope("GetStatus", "chromium", new { });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Accepted", status);
        Assert.Null(reason);
        Assert.Null(payload);
    }

    [Fact]
    public async Task GetStatus_WhenDispatcherUnpumped_TimesOutBoundedAndReturnsNullPayload()
    {
        var uiDispatcher = Dispatcher.CurrentDispatcher;
        using var service = new CaptureService(
            uiDispatcher,
            _ => Task.CompletedTask,
            statusSnapshot: () => new CaptureStatusSnapshot(99, 1, new Dictionary<string, bool> { ["liveSpeed"] = true }))
        {
            StatusSnapshotTimeout = TimeSpan.FromMilliseconds(80)
        };

        var env = CaptureIpcProtocol.CreateEnvelope("GetStatus", "chromium", new { });
        var sw = new Stopwatch();
        var (status, reason, payload) = await Task.Factory.StartNew(
            async () =>
            {
                sw.Start();
                try
                {
                    return await service.ProcessEnvelopeAsync(env);
                }
                finally
                {
                    sw.Stop();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        Assert.Equal("Accepted", status);
        Assert.Null(reason);
        Assert.Null(payload);
        // Allow 20 s: parallel-suite thread-pool starvation can delay continuations by seconds on CI (observed 2.09 s on PR #24).
        // This catches a real hang without failing on scheduler noise.
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"GetStatus timed out slowly: {sw.Elapsed}");
    }

    [Theory]
    [InlineData("Example.COM.", "Block ", "example.com", "block", true)]
    [InlineData("SUB.example.org", "ALLOW", "sub.example.org", "allow", false)]
    public async Task SetSiteRule_ValidPayload_InvokesHandlerAndReturnsPayload(
        string rawSite, string rawRule, string expectedSite, string expectedRule, bool expectedBlock)
    {
        string? observedSite = null;
        bool? observedBlock = null;
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            siteRuleHandler: (site, block) =>
            {
                observedSite = site;
                observedBlock = block;
                return new CaptureSiteRuleResult(true, block);
            });

        var env = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = rawSite,
            rule = rawRule
        });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Accepted", status);
        Assert.Null(reason);
        Assert.Equal(expectedSite, observedSite);
        Assert.Equal(expectedBlock, observedBlock);
        Assert.True(payload.HasValue);
        Assert.Equal(expectedSite, payload.Value.GetProperty("site").GetString());
        Assert.Equal(expectedRule, payload.Value.GetProperty("rule").GetString());
        Assert.Equal(expectedBlock, payload.Value.GetProperty("blocked").GetBoolean());
    }

    [Fact]
    public async Task SetSiteRule_InvalidPayloads_AreRejectedWithoutCallingHandler()
    {
        var calls = 0;
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            siteRuleHandler: (_, block) =>
            {
                calls++;
                return new CaptureSiteRuleResult(true, block);
            });

        var tooLongSite = $"{new string('a', 63)}.{new string('b', 63)}.{new string('c', 63)}.{new string('d', 62)}";
        var invalidPayloads = new[]
        {
            JsonSerializer.SerializeToElement(new { site = "https://example.com", rule = "block" }),
            JsonSerializer.SerializeToElement(new { site = "example.com/path", rule = "block" }),
            JsonSerializer.SerializeToElement(new { site = "example.com:8443", rule = "block" }),
            JsonSerializer.SerializeToElement(new { site = "example.com", rule = "block", extra = true }),
            JsonSerializer.SerializeToElement(new { site = "example.com" }),
            JsonSerializer.SerializeToElement(new { site = "example.com", rule = "deny" }),
            JsonSerializer.SerializeToElement(new[] { "example.com" }),
            JsonSerializer.SerializeToElement(new { site = tooLongSite, rule = "block" }),
            JsonSerializer.SerializeToElement(new { site = 123, rule = "block" })
        };

        foreach (var badPayload in invalidPayloads)
        {
            var env = new CaptureEnvelope
            {
                ProtocolVersion = CaptureIpcProtocol.ProtocolVersion,
                MessageId = Guid.NewGuid(),
                TimestampUtc = DateTimeOffset.UtcNow,
                Type = "SetSiteRule",
                SourceBrowser = "chromium",
                Payload = badPayload
            };
            var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);
            Assert.Equal("Rejected", status);
            Assert.Equal("ERR_INVALID_PAYLOAD", reason);
            Assert.Null(payload);
        }

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task SetSiteRule_WithoutHandler_ReturnsUnsupportedMessageType()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask);

        var env = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = "example.com",
            rule = "block"
        });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Rejected", status);
        Assert.Equal("ERR_UNSUPPORTED_MESSAGE_TYPE", reason);
        Assert.Null(payload);
    }

    [Fact]
    public async Task SetSiteRule_WhenHandlerReturnsFailure_PropagatesErrorCode()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            siteRuleHandler: (_, block) => new CaptureSiteRuleResult(false, block, "ERR_SETTINGS_SAVE_FAILED"));

        var env = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = "example.com",
            rule = "block"
        });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Rejected", status);
        Assert.Equal("ERR_SETTINGS_SAVE_FAILED", reason);
        Assert.Null(payload);
    }

    [Fact]
    public async Task SetSiteRule_WhenHandlerThrows_ReturnsSiteRuleFailed()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            siteRuleHandler: (_, _) => throw new InvalidOperationException("boom"));

        var env = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = "example.com",
            rule = "block"
        });
        var (status, reason, payload) = await service.ProcessEnvelopeAsync(env);

        Assert.Equal("Rejected", status);
        Assert.Equal("ERR_SITE_RULE_FAILED", reason);
        Assert.Null(payload);
    }

    [Fact]
    public async Task SetSiteRule_WhenDispatcherUnpumped_ReturnsSiteRuleTimeout()
    {
        using var service = new CaptureService(
            Dispatcher.CurrentDispatcher,
            _ => Task.CompletedTask,
            siteRuleHandler: (_, block) => new CaptureSiteRuleResult(true, block))
        {
            SiteRuleTimeout = TimeSpan.FromMilliseconds(80)
        };

        var env = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = "example.com",
            rule = "block"
        });
        var sw = new Stopwatch();
        var (status, reason, payload) = await Task.Factory.StartNew(
            async () =>
            {
                sw.Start();
                try
                {
                    return await service.ProcessEnvelopeAsync(env);
                }
                finally
                {
                    sw.Stop();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        Assert.Equal("Rejected", status);
        Assert.Equal("ERR_SITE_RULE_TIMEOUT", reason);
        Assert.Null(payload);
        // Allow 20 s: parallel-suite thread-pool starvation can delay continuations by seconds on CI (observed 2.09 s on PR #24).
        // This catches a real hang without failing on scheduler noise.
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"SetSiteRule timed out slowly: {sw.Elapsed}");
    }

    [Fact]
    public void CaptureSiteRulePolicy_Apply_IsCaseInsensitiveIdempotentAndPreservesOtherLists()
    {
        var rules = new CaptureRuleSet
        {
            FileTypes = new List<string> { "zip", "mp4" },
            ExcludedSites = new List<string> { "Other.Test", "EXAMPLE.COM" },
            ExcludedAddresses = new List<string> { "https://private.example/secret/*" }
        };

        var blocked = CaptureSiteRulePolicy.Apply(rules, "example.com", block: true);
        Assert.True(blocked);
        Assert.Equal(2, rules.ExcludedSites.Count);

        var addedSecond = CaptureSiteRulePolicy.Apply(rules, "new.example", block: true);
        Assert.True(addedSecond);
        Assert.Contains("new.example", rules.ExcludedSites);

        rules.ExcludedSites.Add("example.com");
        var allowed = CaptureSiteRulePolicy.Apply(rules, "example.com", block: false);
        Assert.False(allowed);
        Assert.DoesNotContain(rules.ExcludedSites, s => string.Equals(s, "example.com", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Other.Test", rules.ExcludedSites);
        Assert.Contains("new.example", rules.ExcludedSites);
        Assert.Equal(new[] { "zip", "mp4" }, rules.FileTypes);
        Assert.Equal(new[] { "https://private.example/secret/*" }, rules.ExcludedAddresses);
    }

    [Fact]
    public void CaptureSiteRulePolicy_Apply_HandlesNullExcludedSites()
    {
        var rules = new CaptureRuleSet { ExcludedSites = null! };

        Assert.False(CaptureSiteRulePolicy.Apply(rules, "example.com", block: false));
        Assert.True(CaptureSiteRulePolicy.Apply(rules, "example.com", block: true));
        Assert.Equal(new[] { "example.com" }, rules.ExcludedSites);
    }
}
