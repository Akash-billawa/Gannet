#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Networking;
using Gannet.Core.Updates;

namespace Gannet.Installer.Tests
{
    public sealed class EdgeIntegrationTests : IDisposable
    {
        private readonly string _root;
        private readonly string _hostExe;
        private readonly string _manifestPath;

        public EdgeIntegrationTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "gannet-edge-installer-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _hostExe = Path.Combine(_root, "Gannet.Host.exe");
            File.WriteAllBytes(_hostExe, new byte[] { 0x4D, 0x5A, 0x01, 0x02 });
            _manifestPath = Path.Combine(_root, NativeMessagingHost.ChromiumManifestFile);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Fact]
        public void BuildChromiumManifestJson_WithoutIdsFile_ContainsDevAndEdgeOriginsOnce()
        {
            var json = InstallerOps.BuildChromiumManifestJson(_hostExe, null);

            using var doc = JsonDocument.Parse(json);
            var origins = ReadOrigins(doc.RootElement);
            var devOrigin = "chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/";

            Assert.Equal(2, origins.Count);
            Assert.Equal(1, origins.Count(o => o == devOrigin));
            Assert.Equal(1, origins.Count(o => o == NativeMessagingHost.DefaultEdgeOrigin));
            Assert.DoesNotContain(origins, o => o.Contains("*", StringComparison.Ordinal));
            Assert.DoesNotContain(origins, o => o.Contains("0RDCKF9Q5Q5K", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void BuildChromiumManifestJson_WithCustomOrigin_IncludesAllThreeAndRejectsWildcardAndStoreId()
        {
            const string customOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop/";
            var idsJson = JsonSerializer.Serialize(new
            {
                allowed_origins = new[]
                {
                    customOrigin,
                    "chrome-extension://*/",
                    "*",
                    "0RDCKF9Q5Q5K",
                    "chrome-extension://0RDCKF9Q5Q5K/"
                }
            });

            var json = InstallerOps.BuildChromiumManifestJson(_hostExe, idsJson);

            using var doc = JsonDocument.Parse(json);
            var origins = ReadOrigins(doc.RootElement);
            var devOrigin = "chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/";

            Assert.Equal(3, origins.Count);
            Assert.Equal(1, origins.Count(o => o == devOrigin));
            Assert.Equal(1, origins.Count(o => o == NativeMessagingHost.DefaultEdgeOrigin));
            Assert.Equal(1, origins.Count(o => o == customOrigin));
            Assert.DoesNotContain(origins, o => o.Contains("*", StringComparison.Ordinal));
            Assert.DoesNotContain(origins, o => o.Contains("0RDCKF9Q5Q5K", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void RegisterBrowserHosts_RegistersBothAndIsIdempotent()
        {
            File.WriteAllText(_manifestPath, InstallerOps.BuildChromiumManifestJson(_hostExe, null));
            var registry = new FakeRegistry();

            var first = InstallerOps.RegisterBrowserHosts(_manifestPath, new[] { "chrome", "edge" }, registry);
            Assert.True(first.Success);
            Assert.Equal(_manifestPath, registry.GetDefaultValue(InstallerOps.ChromeNmKey));
            Assert.Equal(_manifestPath, registry.GetDefaultValue(InstallerOps.EdgeNmKey));

            var second = InstallerOps.RegisterBrowserHosts(_manifestPath, new[] { "CHROME", "Edge" }, registry);
            Assert.True(second.Success);
            Assert.Equal(_manifestPath, registry.GetDefaultValue(InstallerOps.ChromeNmKey));
            Assert.Equal(_manifestPath, registry.GetDefaultValue(InstallerOps.EdgeNmKey));
        }

        [Fact]
        public void RemoveBrowserHosts_DeletesOwnedChromeAndPreservesForeignEdge()
        {
            const string foreignPath = @"C:\OtherApp\foreign.json";
            var registry = new FakeRegistry();
            registry.SetDefaultValue(InstallerOps.ChromeNmKey, _manifestPath);
            registry.SetDefaultValue(InstallerOps.EdgeNmKey, foreignPath);

            var result = InstallerOps.RemoveBrowserHosts(_manifestPath, registry);

            Assert.True(result.Success);
            Assert.False(registry.KeyExists(InstallerOps.ChromeNmKey));
            Assert.True(registry.KeyExists(InstallerOps.EdgeNmKey));
            Assert.Equal(foreignPath, registry.GetDefaultValue(InstallerOps.EdgeNmKey));
        }

        [Fact]
        public void WindowsInstallerSeams_BuildChromiumManifestJson_IncludesDevEdgeAndCustomOrigin()
        {
            var installDir = Path.Combine(_root, "install");
            var stateDir = Path.Combine(_root, "state");
            var hostDir = Path.Combine(installDir, "host");
            Directory.CreateDirectory(hostDir);
            Directory.CreateDirectory(stateDir);
            File.WriteAllBytes(Path.Combine(hostDir, "Gannet.Host.exe"), new byte[] { 0x4D, 0x5A, 0x01, 0x02 });

            const string customOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop/";
            File.WriteAllText(Path.Combine(stateDir, "extension-ids.json"),
                JsonSerializer.Serialize(new { allowed_origins = new[] { customOrigin } }));

            var json = WindowsInstallerSystemIntegrator.BuildChromiumManifestJson(installDir, stateDir);

            using var doc = JsonDocument.Parse(json);
            var origins = ReadOrigins(doc.RootElement);
            var devOrigin = "chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/";

            Assert.Equal(3, origins.Count);
            Assert.Equal(1, origins.Count(o => o == devOrigin));
            Assert.Equal(1, origins.Count(o => o == NativeMessagingHost.DefaultEdgeOrigin));
            Assert.Equal(1, origins.Count(o => o == customOrigin));
            Assert.DoesNotContain(origins, o => o.Contains("*", StringComparison.Ordinal));
            Assert.DoesNotContain(origins, o => o.Contains("0RDCKF9Q5Q5K", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void TryGetInstalledVersion_ValidAndMissing_ReturnsExpectedResult()
        {
            var installRoot = Path.Combine(_root, "version-check");
            Directory.CreateDirectory(installRoot);

            Assert.False(InstallerOps.TryGetInstalledVersion(installRoot, out var missing));
            Assert.Equal(new SemanticVersion(0, 0, 0), missing);

            File.WriteAllText(Path.Combine(installRoot, "install-version.json"),
                JsonSerializer.Serialize(new { Version = "1.2.3" }));

            Assert.True(InstallerOps.TryGetInstalledVersion(installRoot, out var found));
            Assert.Equal(new SemanticVersion(1, 2, 3), found);
        }

        private static List<string> ReadOrigins(JsonElement root)
        {
            Assert.True(root.TryGetProperty("allowed_origins", out var arr));
            Assert.Equal(JsonValueKind.Array, arr.ValueKind);
            return arr.EnumerateArray().Select(e => e.GetString()!).ToList();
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
}
