using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("TestModeIsolation")]
public sealed class BrowserIntegrationRepairTests : IDisposable
{
    private const string CustomOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop/";

    private readonly string _root;
    private readonly string _dataRoot;
    private readonly string _hostExe;
    private readonly string _chromeExe;
    private readonly string _edgeExe;

    public BrowserIntegrationRepairTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gannet-shell-repair-tests-" + Guid.NewGuid().ToString("N"));
        _dataRoot = Path.Combine(_root, "data");
        Directory.CreateDirectory(_dataRoot);

        _hostExe = Path.Combine(_root, "Gannet.Host.exe");
        _chromeExe = Path.Combine(_root, "chrome.exe");
        _edgeExe = Path.Combine(_root, "msedge.exe");
        File.WriteAllBytes(_hostExe, new byte[] { 0x4D, 0x5A, 0x01, 0x02 });
        File.WriteAllBytes(_chromeExe, new byte[] { 0x4D, 0x5A, 0x03, 0x04 });
        File.WriteAllBytes(_edgeExe, new byte[] { 0x4D, 0x5A, 0x05, 0x06 });

        File.WriteAllText(
            Path.Combine(_dataRoot, "extension-ids.json"),
            JsonSerializer.Serialize(new { allowed_origins = new[] { CustomOrigin } }));

        BrowserRegistrationService.DataRootResolver = () => _dataRoot;
        BrowserRegistrationService.HostExeResolver = () => _hostExe;
        BrowserRegistrationService.IdsFileReader = () =>
        {
            var idsPath = BrowserRegistrationService.IdsFile;
            return File.Exists(idsPath) ? File.ReadAllText(idsPath) : null;
        };
        ProfileRoot.ResetForTesting();
    }

    public void Dispose()
    {
        ProfileRoot.ResetForTesting();
        BrowserRegistrationService.ResetResolversForTests();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void RepairTargets_WritesManifestWithAllThreeOrigins_RegistersBoth_AndIsIdempotent()
    {
        var targets = BuildFakeTargets();
        var chromeTarget = targets[0];
        var edgeTarget = targets[1];
        var fakeRegistry = new FakeRegistry();

        var first = BrowserIntegration.RepairTargets(targets, _ => true, fakeRegistry);

        Assert.True(first.Success, first.Diagnostic);
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, first.ManifestPath);
        Assert.Equal(_hostExe, first.HostExePath);
        AssertManifestHasExpectedOrigins(BrowserIntegration.ChromiumManifestPath);
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, fakeRegistry.GetDefaultValue(chromeTarget.HostKeyPath));
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, fakeRegistry.GetDefaultValue(edgeTarget.HostKeyPath));
        Assert.Empty(Directory.GetFiles(_dataRoot, "*.tmp.*"));

        var logPath = Path.Combine(_dataRoot, "logs", "browser-integration.log");
        Assert.True(File.Exists(logPath));
        var logLines = File.ReadAllLines(logPath);
        Assert.Single(logLines);
        Assert.Contains("success=True", logLines[0], StringComparison.Ordinal);

        // Second call is idempotent: same registry keys, no duplicate origins.
        var second = BrowserIntegration.RepairTargets(targets, _ => true, fakeRegistry);

        Assert.True(second.Success, second.Diagnostic);
        AssertManifestHasExpectedOrigins(BrowserIntegration.ChromiumManifestPath);
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, fakeRegistry.GetDefaultValue(chromeTarget.HostKeyPath));
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, fakeRegistry.GetDefaultValue(edgeTarget.HostKeyPath));
        Assert.Empty(Directory.GetFiles(_dataRoot, "*.tmp.*"));
    }

    [Fact]
    public void RepairTargets_WhenEdgeDisabled_RemovesOwnedEdgeKeyAndKeepsChrome()
    {
        var targets = BuildFakeTargets();
        var chromeTarget = targets[0];
        var edgeTarget = targets[1];
        var fakeRegistry = new FakeRegistry();

        var initial = BrowserIntegration.RepairTargets(targets, _ => true, fakeRegistry);
        Assert.True(initial.Success, initial.Diagnostic);

        var updated = BrowserIntegration.RepairTargets(targets, t => t.Id != "edge", fakeRegistry);

        Assert.True(updated.Success, updated.Diagnostic);
        Assert.False(fakeRegistry.KeyExists(edgeTarget.HostKeyPath));
        Assert.Equal(BrowserIntegration.ChromiumManifestPath, fakeRegistry.GetDefaultValue(chromeTarget.HostKeyPath));
    }

    [Fact]
    public void RepairTargets_WhenDisabled_PreservesForeignRegistryKey()
    {
        const string foreignManifest = @"C:\OtherApp\foreign.json";
        var targets = BuildFakeTargets();
        var chromeTarget = targets[0];
        var fakeRegistry = new FakeRegistry();
        fakeRegistry.SetDefaultValue(chromeTarget.HostKeyPath, foreignManifest);

        var outcome = BrowserIntegration.RepairTargets(targets, t => t.Id != "chrome", fakeRegistry);

        Assert.True(outcome.Success, outcome.Diagnostic);
        Assert.True(fakeRegistry.KeyExists(chromeTarget.HostKeyPath));
        Assert.Equal(foreignManifest, fakeRegistry.GetDefaultValue(chromeTarget.HostKeyPath));
    }

    [Fact]
    public void RepairTargets_NullArguments_ThrowsArgumentNullException()
    {
        var targets = BuildFakeTargets();
        var fakeRegistry = new FakeRegistry();

        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.RepairTargets(null!, _ => true, fakeRegistry));
        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.RepairTargets(targets, null!, fakeRegistry));
        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.RepairTargets(targets, _ => true, null!));
        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.Repair(null!, Array.Empty<string>(), fakeRegistry));
        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.Repair(new AppSettings(), null!, fakeRegistry));
        Assert.Throws<ArgumentNullException>(() => BrowserIntegration.Repair(new AppSettings(), Array.Empty<string>(), null!));
    }

    [Fact]
    public void Repair_WithAppSettingsAndFakeRegistry_WritesManifestAndPreservesForeignKeys()
    {
        const string foreignManifest = @"C:\OtherApp\foreign.json";
        var fakeRegistry = new FakeRegistry();
        fakeRegistry.SetDefaultValue(BrowserIntegration.ChromeKey, foreignManifest);

        var outcome = BrowserIntegration.Repair(new AppSettings(), Array.Empty<string>(), fakeRegistry);

        Assert.True(outcome.Success, outcome.Diagnostic);
        AssertManifestHasExpectedOrigins(BrowserIntegration.ChromiumManifestPath);
        Assert.Equal(foreignManifest, fakeRegistry.GetDefaultValue(BrowserIntegration.ChromeKey));
    }

    private BrowserTarget[] BuildFakeTargets() => new[]
    {
        new BrowserTarget("chrome", "Google Chrome", _chromeExe, Chromium: true, IsCustom: false)
        {
            VendorPath = @"Google\Chrome"
        },
        new BrowserTarget("edge", "Microsoft Edge", _edgeExe, Chromium: true, IsCustom: false)
        {
            VendorPath = @"Microsoft\Edge"
        }
    };

    private static void AssertManifestHasExpectedOrigins(string manifestPath)
    {
        Assert.True(File.Exists(manifestPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        Assert.True(doc.RootElement.TryGetProperty("allowed_origins", out var arr));
        Assert.Equal(JsonValueKind.Array, arr.ValueKind);

        var origins = arr.EnumerateArray().Select(e => e.GetString()!).ToList();
        var devOrigin = "chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/";

        Assert.Equal(3, origins.Count);
        Assert.Equal(1, origins.Count(o => o == devOrigin));
        Assert.Equal(1, origins.Count(o => o == NativeMessagingHost.DefaultEdgeOrigin));
        Assert.Equal(1, origins.Count(o => o == CustomOrigin));
        Assert.DoesNotContain(origins, o => o.Contains("*", StringComparison.Ordinal));
        Assert.DoesNotContain(origins, o => o.Contains("0RDCKF9Q5Q5K", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FakeRegistry : INativeMessagingRegistry
    {
        private readonly Dictionary<string, string?> _keys = new(StringComparer.OrdinalIgnoreCase);

        public string? GetDefaultValue(string keyPath) => _keys.TryGetValue(keyPath, out var value) ? value : null;

        public void SetDefaultValue(string keyPath, string value) => _keys[keyPath] = value;

        public bool KeyExists(string keyPath) => _keys.ContainsKey(keyPath);

        public void DeleteKeyTree(string keyPath) => _keys.Remove(keyPath);
    }
}
