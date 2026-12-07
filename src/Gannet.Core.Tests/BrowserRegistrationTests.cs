using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.8 (D-021 / S-016): REG-01..REG-12. Production browser-registration
// wiring is never exercised against the real manifests or the real registry;
// every test injects a temporary manifest directory and never reuses the
// user's real files.
[Collection("CompletionOutbox")]
public sealed class BrowserRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "browser-registration-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _manifestDir;
    private readonly string _hostExe;
    private readonly string _productionChromium;
    private readonly string _productionFirefox;

    public BrowserRegistrationTests()
    {
        Directory.CreateDirectory(_root);
        _manifestDir = Path.Combine(_root, "production-data");
        Directory.CreateDirectory(_manifestDir);
        _hostExe = Path.Combine(_root, "installed-host.exe");
        File.WriteAllBytes(_hostExe, new byte[] { 0x4D, 0x5A, 0x01, 0x02, 0x03 }); // fake but present
        _productionChromium = Path.Combine(_manifestDir, NativeMessagingHost.ChromiumManifestFile);
        _productionFirefox = Path.Combine(_manifestDir, NativeMessagingHost.FirefoxManifestFile);

        BrowserRegistrationService.DataRootResolver = () => _manifestDir;
        BrowserRegistrationService.HostExeResolver = () => _hostExe;
        BrowserRegistrationService.IdsFileReader = () => null;
        ProfileRoot.ResetForTesting();
    }

    public void Dispose()
    {
        ProfileRoot.ResetForTesting();
        BrowserRegistrationService.ResetResolversForTests();
        foreach (var root in _isolationRoots)
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string ManifestChromium(string hostPath) =>
        "{\n  \"name\": \"com.gannet.host\",\n  \"description\": \"Gannet native messaging host\",\n  \"path\": \"" + hostPath + "\",\n  \"type\": \"stdio\",\n  \"allowed_origins\": [\n    \"chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/\"\n  ]\n}";

    private string ManifestFirefox(string hostPath) =>
        "{\n  \"name\": \"com.gannet.host\",\n  \"description\": \"Gannet native messaging host\",\n  \"path\": \"" + hostPath + "\",\n  \"type\": \"stdio\",\n  \"allowed_extensions\": [\n    \"gannet-connector@example.com\"\n  ]\n}";

    private void SeedManifestProduction(string hostPath)
    {
        File.WriteAllText(_productionChromium, ManifestChromium(hostPath));
        File.WriteAllText(_productionFirefox, ManifestFirefox(hostPath));
    }

    private readonly List<string> _isolationRoots = new();

    private TestIsolationContext ValidContext()
    {
        var ctx = IsolationGuard.CreateIsolatedProfile(Guid.NewGuid().ToString("N"), "browser-registration-tests");
        _isolationRoots.Add(ctx.ProfileRoot);
        ProfileRoot.EnableTestModeForTests(ctx);
        return ctx;
    }

    [Fact] // REG-01: test-mode startup with a valid sentinel -> no production manifest write
    public void Reg01_TestMode_ValidSentinel_NoManifestWrite()
    {
        // D-021 precondition: development host path referenced by the manifest.
        const string devPath = @"C:\repo\src\Gannet.Host\bin\Debug\net10.0\Gannet.Host.exe";
        File.WriteAllText(_productionChromium,
            "{\"name\":\"com.gannet.host\",\"description\":\"Gannet native messaging host\",\"path\":\"" + devPath + "\",\"type\":\"stdio\",\"allowed_origins\":[\"chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/\"]}");
        File.WriteAllText(_productionFirefox,
            "{\"name\":\"com.gannet.host\",\"description\":\"Gannet native messaging host\",\"path\":\"" + devPath + "\",\"type\":\"stdio\",\"allowed_extensions\":[\"gannet-connector@example.com\"]}");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        ValidContext();
        var outcome = BrowserRegistrationService.WriteManifests();

        Assert.False(outcome.Applied);
        Assert.Equal(BrowserRegistrationService.TestModeSkipDiagnostic, outcome.Diagnostic);
        Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
        Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
    }

    [Fact] // REG-02: missing sentinel -> launch refused; no production manifest write
    public void Reg02_MissingSentinel_LaunchRefused_NoManifestWrite()
    {
        SeedManifestProduction(@"C:\Programs\Gannet\host\Gannet.Host.exe");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        var ok = ProfileRoot.TryEnableFromCommandLine(new[] { ProfileRoot.TestModeSwitch }, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        // The application refuses before any registration code runs; the
        // injected production directory is untouched.
        Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
        Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
    }

    [Fact] // REG-03: malformed sentinel -> launch refused; no registration side effect
    public void Reg03_MalformedSentinel_LaunchRefused_NoManifestWrite()
    {
        SeedManifestProduction(@"C:\Programs\Gannet\host\Gannet.Host.exe");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        var badRoot = Path.Combine(Path.GetTempPath(), "Gannet-TestRuns", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(badRoot);
        try
        {
            File.WriteAllText(Path.Combine(badRoot, "test-run.json"), "{ not: valid json !!");
            var ok = ProfileRoot.TryEnableFromCommandLine(
                new[] { ProfileRoot.TestModeSwitch, ProfileRoot.TestProfileSwitch, badRoot },
                out var context, out var diagnostic);
            Assert.False(ok);
            Assert.Null(context);
            Assert.NotNull(diagnostic);
            Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
            Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
        }
        finally
        {
            try { Directory.Delete(badRoot, recursive: true); } catch { }
        }
    }

    [Fact] // REG-04: existing development host manifest -> preserved unchanged in test mode
    public void Reg04_DevHostManifest_Preserved_InTestMode()
    {
        const string devPath = @"C:\dev\Gannet\src\Gannet.Host\bin\Debug\net10.0\Gannet.Host.exe";
        File.WriteAllText(_productionChromium,
            "{\"name\":\"com.gannet.host\",\"description\":\"Gannet native messaging host\",\"path\":\"" + devPath + "\",\"type\":\"stdio\",\"allowed_origins\":[\"chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/\"]}");
        File.WriteAllText(_productionFirefox,
            "{\"name\":\"com.gannet.host\",\"description\":\"Gannet native messaging host\",\"path\":\"" + devPath + "\",\"type\":\"stdio\",\"allowed_extensions\":[\"gannet-connector@example.com\"]}");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        ValidContext();
        var outcome = BrowserRegistrationService.WriteManifests();

        Assert.False(outcome.Applied);
        Assert.Equal(BrowserRegistrationService.TestModeSkipDiagnostic, outcome.Diagnostic);
        Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
        Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
    }

    [Fact] // REG-05: test-mode startup with production registration files -> byte-identical
    public void Reg05_ProductionFiles_Unchanged_InTestMode()
    {
        SeedManifestProduction(@"C:\Programs\Gannet\host\Gannet.Host.exe");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        ValidContext();
        var outcome = BrowserRegistrationService.WriteManifests();

        Assert.False(outcome.Applied);
        Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
        Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
    }

    [Fact] // REG-06: browser registry entries -> no registry mutation (gate + read-only)
    public void Reg06_TestMode_RegistrationGate_BlocksRegistryAndManifestWrites()
    {
        // The Shell-side registration bodies share the same gate; the Core service
        // is the single authority and is what this test drives.
        ValidContext();
        Assert.True(BrowserRegistrationService.RegistrationSkipped);
        var outcome = BrowserRegistrationService.WriteManifests();
        Assert.False(outcome.Applied);
        Assert.Equal(BrowserRegistrationService.TestModeSkipDiagnostic, outcome.Diagnostic);
        Assert.False(File.Exists(_productionChromium));   // nothing was ever created
        Assert.False(File.Exists(_productionFirefox));
    }

    [Fact] // REG-07: production registration service, injected manifest directory -> correct generation + host path
    public void Reg07_Production_InjectedDir_GeneratesManifestsWithHostPath()
    {
        // Production mode (no test context): writes go to the injected directory.
        ProfileRoot.ResetForTesting();
        var outcome = BrowserRegistrationService.WriteManifests();

        Assert.True(outcome.Applied);
        Assert.True(outcome.Changed);
        using var c = JsonDocument.Parse(File.ReadAllText(_productionChromium));
        using var f = JsonDocument.Parse(File.ReadAllText(_productionFirefox));
        Assert.Equal("com.gannet.host", c.RootElement.GetProperty("name").GetString());
        Assert.Equal("com.gannet.host", f.RootElement.GetProperty("name").GetString());
        Assert.Equal(_hostExe, c.RootElement.GetProperty("path").GetString());
        Assert.Equal(_hostExe, f.RootElement.GetProperty("path").GetString());
        Assert.Equal("stdio", c.RootElement.GetProperty("type").GetString());
        Assert.Equal("stdio", f.RootElement.GetProperty("type").GetString());
    }

    [Fact] // REG-08: Chromium/Chrome/Edge manifest behaviour (origin + config)
    public void Reg08_ChromiumManifest_AllowedOriginsAndConfig()
    {
        ProfileRoot.ResetForTesting();
        BrowserRegistrationService.WriteManifests();

        using var c = JsonDocument.Parse(File.ReadAllText(_productionChromium));
        var origins = c.RootElement.GetProperty("allowed_origins").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/", origins);
        Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, origins);
        Assert.True(origins.All(o => o!.StartsWith("chrome-extension://", StringComparison.Ordinal)));
        Assert.Equal("Gannet native messaging host", c.RootElement.GetProperty("description").GetString());
        Assert.False(c.RootElement.TryGetProperty("allowed_extensions", out _));
        Assert.Empty(Directory.GetFiles(_manifestDir, "*.tmp.*"));
    }

    [Fact] // REG-09: Firefox manifest behaviour (allowed_extensions, no Chromium key)
    public void Reg09_FirefoxManifest_AllowedExtensionsAndConfig()
    {
        ProfileRoot.ResetForTesting();
        BrowserRegistrationService.WriteManifests();

        using var f = JsonDocument.Parse(File.ReadAllText(_productionFirefox));
        var exts = f.RootElement.GetProperty("allowed_extensions").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("gannet-connector@example.com", exts);
        Assert.False(f.RootElement.TryGetProperty("allowed_origins", out _));
        Assert.Equal("stdio", f.RootElement.GetProperty("type").GetString());
        Assert.Equal("Gannet native messaging host", f.RootElement.GetProperty("description").GetString());
    }

    [Fact] // REG-10: malformed existing manifest -> safe handling; test mode never modifies
    public void Reg10_MalformedManifest_TestModeUnchanged_ProductionRepaired()
    {
        File.WriteAllText(_productionChromium, "{ this is not json at all !@#$%");
        File.WriteAllText(_productionFirefox, "");

        ValidContext();
        var skipped = BrowserRegistrationService.WriteManifests();
        Assert.False(skipped.Applied);
        Assert.Equal("{ this is not json at all !@#$%", File.ReadAllText(_productionChromium));
        Assert.Equal("", File.ReadAllText(_productionFirefox));

        // Production mode repairs the same malformed files without throwing.
        ProfileRoot.ResetForTesting();
        var repaired = BrowserRegistrationService.WriteManifests();
        Assert.True(repaired.Applied);
        using var c = JsonDocument.Parse(File.ReadAllText(_productionChromium));
        using var f = JsonDocument.Parse(File.ReadAllText(_productionFirefox));
        Assert.Equal(_hostExe, c.RootElement.GetProperty("path").GetString());
        Assert.Equal(_hostExe, f.RootElement.GetProperty("path").GetString());
    }

    [Fact] // REG-11: repeated startup -> no unnecessary rewrite when already correct
    public void Reg11_RepeatedStartup_NoUnnecessaryRewrite()
    {
        ProfileRoot.ResetForTesting();
        BrowserRegistrationService.WriteManifests();
        var c1 = File.ReadAllBytes(_productionChromium);
        var f1 = File.ReadAllBytes(_productionFirefox);

        var second = BrowserRegistrationService.WriteManifests();

        Assert.True(second.Applied);
        Assert.False(second.Changed);
        Assert.Equal(c1, File.ReadAllBytes(_productionChromium));
        Assert.Equal(f1, File.ReadAllBytes(_productionFirefox));
    }

    [Fact] // REG-12: application shutdown -> nothing deletes/changes the manifests
    public void Reg12_ShutdownPath_ManifestsRemainIntact()
    {
        SeedManifestProduction(@"C:\Programs\Gannet\host\Gannet.Host.exe");
        var beforeC = File.ReadAllBytes(_productionChromium);
        var beforeF = File.ReadAllBytes(_productionFirefox);

        ValidContext();
        // Startup in test mode: repair skipped.
        BrowserRegistrationService.WriteManifests();
        // Simulate repeated repair attempts as an app may issue them across a run.
        BrowserRegistrationService.WriteManifests();
        BrowserRegistrationService.WriteManifests();
        // Simulated shutdown ordering: nothing in this service deletes manifests.
        Assert.True(File.Exists(_productionChromium));
        Assert.True(File.Exists(_productionFirefox));
        Assert.Equal(beforeC, File.ReadAllBytes(_productionChromium));
        Assert.Equal(beforeF, File.ReadAllBytes(_productionFirefox));
    }

    [Fact]
    public void Reg13_Repair_IncludesPublishedEdgeAndPreservesCustomOriginAcrossUpgrade()
    {
        ProfileRoot.ResetForTesting();
        const string customOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop/";
        File.WriteAllText(BrowserRegistrationService.IdsFile,
            $"{{\"allowed_origins\":[\"{customOrigin}\"]}}");
        BrowserRegistrationService.IdsFileReader = BrowserRegistrationService.DefaultIdsFile;

        var fakeRegistry = new FakeRegistry();
        var targets = new[]
        {
            new NativeMessagingTarget("chrome", "Google Chrome", NativeMessagingRegistration.ChromeKeyPath,
                _productionChromium, Installed: true, Enabled: true),
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                _productionChromium, Installed: true, Enabled: true)
        };

        var first = BrowserRegistrationService.Repair(targets, fakeRegistry);
        Assert.True(first.Success);
        Assert.Equal(_productionChromium, first.ManifestPath);
        Assert.Equal(_hostExe, first.HostExePath);
        Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, first.AllowedOrigins);
        Assert.Contains("chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/", first.AllowedOrigins);
        Assert.Contains(customOrigin, first.AllowedOrigins);
        Assert.True(first.Registration.Success);
        Assert.Equal(_productionChromium, fakeRegistry.GetDefaultValue(NativeMessagingRegistration.EdgeKeyPath));
        Assert.Equal(_productionChromium, fakeRegistry.GetDefaultValue(NativeMessagingRegistration.ChromeKeyPath));

        // Simulate an upgrade rewrite: seed an older manifest lacking Edge/custom origins.
        SeedManifestProduction(_hostExe);
        var upgrade = BrowserRegistrationService.Repair(targets, fakeRegistry);
        Assert.True(upgrade.Success);
        Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, upgrade.AllowedOrigins);
        Assert.Contains(customOrigin, upgrade.AllowedOrigins);
        Assert.Empty(Directory.GetFiles(_manifestDir, "*.tmp.*"));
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
