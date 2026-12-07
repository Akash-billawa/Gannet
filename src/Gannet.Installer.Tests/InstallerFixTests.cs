#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.Core.Networking;

namespace Gannet.Installer.Tests
{
    public sealed class InstallerFixTests : IDisposable
    {
        private readonly string _root;

        public InstallerFixTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "gannet-installer-fix-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Fact]
        public void IsPathUnder_MatchesOnlyInsideRoot()
        {
            var root = Path.Combine(_root, "Gannet");
            var siblingRoot = root + "2";

            Assert.True(InstallerOps.IsPathUnder(Path.Combine(root, "Gannet.Installer.exe"), root));
            Assert.False(InstallerOps.IsPathUnder(Path.Combine(siblingRoot, "Gannet.Installer.exe"), root));
            Assert.True(InstallerOps.IsPathUnder(
                Path.Combine(root, "Gannet.Installer.exe"),
                root + Path.DirectorySeparatorChar));
            Assert.False(InstallerOps.IsPathUnder(null!, root));
            Assert.False(InstallerOps.IsPathUnder(string.Empty, root));
            Assert.False(InstallerOps.IsPathUnder(Path.Combine(root, "Gannet.Installer.exe"), null!));
            Assert.False(InstallerOps.IsPathUnder(Path.Combine(root, "Gannet.Installer.exe"), string.Empty));
        }

        [Fact]
        public void TryCopyInstallerLauncher_CopiesLauncher()
        {
            var payloadRoot = Path.Combine(_root, "payload");
            var installerDir = Path.Combine(payloadRoot, "installer");
            var installRoot = Path.Combine(_root, "install");
            Directory.CreateDirectory(installerDir);
            Directory.CreateDirectory(installRoot);

            var expectedBytes = new byte[] { 0x4D, 0x5A, 0x10, 0x20, 0x30 };
            File.WriteAllBytes(Path.Combine(installerDir, "Gannet.Installer.exe"), expectedBytes);
            var runningExe = Path.Combine(_root, "setup", "Gannet.Installer.exe");
            var log = new List<string>();

            var copied = InstallerOps.TryCopyInstallerLauncher(payloadRoot, installRoot, runningExe, log);

            var destination = Path.Combine(installRoot, "Gannet.Installer.exe");
            Assert.True(copied);
            Assert.True(File.Exists(destination));
            Assert.Equal(expectedBytes, File.ReadAllBytes(destination));
            Assert.Contains(log, entry => entry.Contains("deployed", StringComparison.Ordinal));
        }

        [Fact]
        public void TryCopyInstallerLauncher_SkipsWhenSourceIsDestination()
        {
            var payloadRoot = Path.Combine(_root, "same-root");
            var installRoot = Path.Combine(payloadRoot, "installer");
            Directory.CreateDirectory(installRoot);

            var bytes = new byte[] { 0x4D, 0x5A, 0x42, 0x43 };
            var launcher = Path.Combine(installRoot, "Gannet.Installer.exe");
            File.WriteAllBytes(launcher, bytes);
            var log = new List<string>();

            var ok = InstallerOps.TryCopyInstallerLauncher(payloadRoot, installRoot, Path.Combine(_root, "other.exe"), log);

            Assert.True(ok);
            Assert.Equal(bytes, File.ReadAllBytes(launcher));
            Assert.Contains(log, entry => entry.Contains("already in place", StringComparison.Ordinal));
        }

        [Fact]
        public void TryCopyInstallerLauncher_SkipsRunningSetup()
        {
            var payloadRoot = Path.Combine(_root, "payload-running");
            var installerDir = Path.Combine(payloadRoot, "installer");
            var installRoot = Path.Combine(_root, "install-running");
            Directory.CreateDirectory(installerDir);
            Directory.CreateDirectory(installRoot);

            var bytesA = new byte[] { 0x4D, 0x5A, 0xAA, 0xBB };
            var bytesB = new byte[] { 0x4D, 0x5A, 0xCC, 0xDD };
            File.WriteAllBytes(Path.Combine(installerDir, "Gannet.Installer.exe"), bytesB);
            var destination = Path.Combine(installRoot, "Gannet.Installer.exe");
            File.WriteAllBytes(destination, bytesA);
            var log = new List<string>();

            var ok = InstallerOps.TryCopyInstallerLauncher(payloadRoot, installRoot, destination, log);

            Assert.True(ok);
            Assert.Equal(bytesA, File.ReadAllBytes(destination));
        }

        [Fact]
        public void TryCopyInstallerLauncher_MissingPayload_ReturnsFalseWithWarning()
        {
            var payloadRoot = Path.Combine(_root, "empty-payload");
            var installRoot = Path.Combine(_root, "empty-install");
            Directory.CreateDirectory(payloadRoot);
            Directory.CreateDirectory(installRoot);
            var log = new List<string>();

            var ok = InstallerOps.TryCopyInstallerLauncher(payloadRoot, installRoot, Path.Combine(_root, "setup.exe"), log);

            Assert.False(ok);
            Assert.Contains(log, entry => entry.Contains("WARN installer launcher missing", StringComparison.Ordinal));
        }

        [Fact]
        public void WriteValidatedHostManifest_WritesAtomically()
        {
            var dir = Path.Combine(_root, "manifest-ok");
            Directory.CreateDirectory(dir);
            var json = InstallerOps.BuildChromiumManifestJson(Path.Combine(_root, "Gannet.Host.exe"), null);

            WindowsInstallerSystemIntegrator.WriteValidatedHostManifest(
                dir,
                "com.gannet.host.json",
                json,
                NativeHostTargetBrowser.Chromium);

            var manifestPath = Path.Combine(dir, "com.gannet.host.json");
            Assert.True(File.Exists(manifestPath));
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var origins = doc.RootElement.GetProperty("allowed_origins")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToList();
            Assert.Contains(NativeMessagingHost.DefaultEdgeOrigin, origins);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp.*"));
        }

        [Fact]
        public void WriteValidatedHostManifest_InvalidJsonDoesNotClobber()
        {
            var dir = Path.Combine(_root, "manifest-invalid");
            Directory.CreateDirectory(dir);
            var manifestPath = Path.Combine(dir, "com.gannet.host.json");
            File.WriteAllText(manifestPath, "OLD");

            const string invalidJson = "{\"name\":\"com.gannet.host\",\"type\":\"stdio\",\"path\":\"C:\\\\x\\\\Gannet.Host.exe\",\"allowed_origins\":[\"chrome-extension://*/\"]}";

            Assert.Throws<InvalidOperationException>(() =>
                WindowsInstallerSystemIntegrator.WriteValidatedHostManifest(
                    dir,
                    "com.gannet.host.json",
                    invalidJson,
                    NativeHostTargetBrowser.Chromium));

            Assert.Equal("OLD", File.ReadAllText(manifestPath));
        }

        [Fact]
        public void BuildDeferredDeleteCommand_RetriesUntilFolderGone()
        {
            var root = Path.Combine(_root, "Program Files", "Gannet");

            var cmd = InstallerOps.BuildDeferredDeleteCommand(root);

            Assert.Contains("for /L %i in (1,1,60)", cmd, StringComparison.Ordinal);
            Assert.Contains("rd /s /q", cmd, StringComparison.Ordinal);
            Assert.Contains("\"" + root + "\"", cmd, StringComparison.Ordinal);
            Assert.Contains("if not exist", cmd, StringComparison.Ordinal);
            Assert.Contains("exit /b 0", cmd, StringComparison.Ordinal);
            Assert.Contains("ping -n 3", cmd, StringComparison.Ordinal);
            Assert.True(cmd.IndexOf("ping -n 2", StringComparison.Ordinal) < cmd.IndexOf("rd /s /q", StringComparison.Ordinal), "delay must precede rd inside the loop");
        }

        [Fact]
        public void TryMarkPreviousSessionClean_MarksAbnormalSessionClean()
        {
            var root = Path.Combine(Path.GetTempPath(), "gannet-crash-session-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var sessionDir = Path.Combine(root, "crash");
                var store = new CrashSessionStore(sessionDir);
                store.Begin("1.0.1", 1234, DateTimeOffset.UtcNow);

                Assert.True(CrashSessionStore.IsAbnormalExit(store.ReadPrevious()));

                Assert.True(InstallerOps.TryMarkPreviousSessionClean(root, new List<string>()));

                var after = new CrashSessionStore(sessionDir).ReadPrevious();
                Assert.NotNull(after);
                Assert.True(after.CleanExit);
                Assert.False(CrashSessionStore.IsAbnormalExit(after));
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
            }
        }

        [Fact]
        public void CleanFailureReason_StripsLogPrefixesAndCodeToken()
        {
            Assert.Equal(
                "Payload file 'app/x.dll' is missing or tampered.",
                MainWindow.CleanFailureReason("INSTALL-FAIL: Payload file 'app/x.dll' is missing or tampered."));
            Assert.Equal(
                "Payload file missing",
                MainWindow.CleanFailureReason("UPDATE-FAIL: ERR_INSTALL_PAYLOAD_TAMPERED Payload file missing"));
            Assert.Equal(
                "manifest allowed_origins",
                MainWindow.CleanFailureReason("FAIL manifest allowed_origins"));
            Assert.Equal(
                "The update was rolled back safely. boom",
                MainWindow.CleanFailureReason("TRANSACTION-ERR_INTERRUPTED_UPGRADE: The update was rolled back safely. boom"));
            Assert.Equal(string.Empty, MainWindow.CleanFailureReason(null));
            Assert.Equal(string.Empty, MainWindow.CleanFailureReason("   "));
        }

        [Fact]
        public void ExtractErrorCode_FindsTokenAnywhere()
        {
            Assert.Equal(
                "ERR_INSTALL_APP_RUNNING",
                MainWindow.ExtractErrorCode("TRANSACTION-ERR_INSTALL_APP_RUNNING: Please close Gannet"));
            Assert.Equal(string.Empty, MainWindow.ExtractErrorCode("no code here"));
        }

        [Fact]
        public void BuildFailureDetails_ShowsReasonCodeThenLog()
        {
            var log = new[]
            {
                "line one",
                "INSTALL-FAIL: Payload file 'app/x.dll' is missing or tampered."
            };

            var result = MainWindow.BuildFailureDetails(
                "Installation failed",
                "Payload file 'app/x.dll' is missing or tampered.",
                "ERR_INSTALL_PAYLOAD_TAMPERED",
                log);

            Assert.StartsWith("Installation failed" + Environment.NewLine, result, StringComparison.Ordinal);
            Assert.Contains("Reason: Payload file", result, StringComparison.Ordinal);
            Assert.Contains("Error code: ERR_INSTALL_PAYLOAD_TAMPERED", result, StringComparison.Ordinal);
            Assert.Contains("--- Details log ---", result, StringComparison.Ordinal);
            Assert.Contains("line one", result, StringComparison.Ordinal);
            Assert.Contains("INSTALL-FAIL: Payload file 'app/x.dll' is missing or tampered.", result, StringComparison.Ordinal);
            Assert.True(
                result.IndexOf("Reason:", StringComparison.Ordinal) < result.IndexOf("--- Details log ---", StringComparison.Ordinal),
                "Reason must appear before the log section.");
        }

        [Fact]
        public void BuildFailureDetails_EmptyLogAndNoCode()
        {
            var result = MainWindow.BuildFailureDetails("Installation failed", string.Empty, null, Array.Empty<string>());

            Assert.Contains("Reason: The operation did not complete.", result, StringComparison.Ordinal);
            Assert.DoesNotContain("Error code:", result, StringComparison.Ordinal);
            Assert.Contains("(no log lines were recorded)", result, StringComparison.Ordinal);
        }
    }
}
