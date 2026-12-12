#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Gannet.Installer.Tests
{
    public sealed class SilentInstallTests
    {
        private sealed class FakeLayout : IDisposable
        {
            public string Root { get; }
            public string PayloadApp { get; }
            public string PayloadHost { get; }
            public string InstallRoot { get; }
            public string DataRoot { get; }

            public FakeLayout()
            {
                Root = Path.Combine(Path.GetTempPath(), "gannet-silent-install-tests-" + Guid.NewGuid().ToString("N"));
                var payloadRoot = Path.Combine(Root, "payload");
                PayloadApp = Path.Combine(payloadRoot, "app");
                PayloadHost = Path.Combine(payloadRoot, "host");
                InstallRoot = Path.Combine(Root, "install");
                DataRoot = Path.Combine(Root, "data");

                WriteDummyFile(Path.Combine(PayloadApp, "Gannet.Shell.exe"), new byte[] { 0x4D, 0x5A, 0x01 });
                WriteDummyFile(Path.Combine(PayloadHost, "Gannet.Host.exe"), new byte[] { 0x4D, 0x5A, 0x02 });
                WriteDummyFile(Path.Combine(payloadRoot, "runtime", "dotnet.exe"), new byte[] { 0x4D, 0x5A, 0x03 });
                WriteDummyFile(
                    Path.Combine(payloadRoot, "runtime", "shared", "Microsoft.NETCore.App", "10.0.15", "System.Private.CoreLib.dll"),
                    new byte[] { 0x4D, 0x5A, 0x04 });
                WriteDummyFile(
                    Path.Combine(payloadRoot, "runtime", "shared", "Microsoft.WindowsDesktop.App", "10.0.15", "PresentationFramework.dll"),
                    new byte[] { 0x4D, 0x5A, 0x05 });
            }

            private static void WriteDummyFile(string path, byte[] bytes)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }

            public void Dispose()
            {
                try { Directory.Delete(Root, recursive: true); } catch { }
            }
        }

        private sealed class SyncProgress : IProgress<InstallerProgress>
        {
            public List<InstallerProgress> Items { get; } = new();

            public void Report(InstallerProgress value) => Items.Add(value);
        }

        [Theory]
        [InlineData("--silent", "Silent")]
        [InlineData("/SILENT", "Silent")]
        [InlineData("/S", "Silent")]
        [InlineData("-s", "Silent")]
        [InlineData("--install", "Silent")]
        [InlineData("--silent-with-progress", "SilentWithProgress")]
        [InlineData("/silent-with-progress", "SilentWithProgress")]
        [InlineData("--uninstall", "None")]
        [InlineData("--report", "None")]
        [InlineData("", "None")]
        public void GetSilentMode_SingleToken_MapsMode(string token, string expectedName)
        {
            var expected = Enum.Parse<InstallerSilentMode>(expectedName);
            Assert.Equal(expected, InstallerCommandLine.GetSilentMode(new[] { token }));
        }

        [Fact]
        public void GetSilentMode_NoArgs_IsNone()
        {
            Assert.Equal(InstallerSilentMode.None, InstallerCommandLine.GetSilentMode(Array.Empty<string>()));
        }

        [Fact]
        public void GetSilentMode_BothModes_ProgressWinsRegardlessOfOrder()
        {
            Assert.Equal(
                InstallerSilentMode.SilentWithProgress,
                InstallerCommandLine.GetSilentMode(new[] { "--silent", "--silent-with-progress" }));
            Assert.Equal(
                InstallerSilentMode.SilentWithProgress,
                InstallerCommandLine.GetSilentMode(new[] { "--silent-with-progress", "--silent" }));
            Assert.Equal(InstallerSilentMode.None, InstallerCommandLine.GetSilentMode(null!));
        }

        [Fact]
        public void Install_ReportsMeaningfulStages()
        {
            using var layout = new FakeLayout();
            var options = new InstallerOps.InstallOptions(
                InstallRoot: layout.InstallRoot,
                DataRoot: layout.DataRoot,
                SkipProcessKill: true,
                SkipShellIntegration: true);
            var log = new List<string>();
            var collector = new SyncProgress();

            InstallerOps.Install(layout.PayloadApp, layout.PayloadHost, log, options, collector);

            int FirstIndex(InstallerStage stage) => collector.Items.FindIndex(p => p.Stage == stage);
            var preparing = FirstIndex(InstallerStage.Preparing);
            var copying = FirstIndex(InstallerStage.CopyingFiles);
            var verifyingPayload = FirstIndex(InstallerStage.VerifyingPayload);
            var finalizing = FirstIndex(InstallerStage.FinalizingFiles);
            var verifyingInstall = FirstIndex(InstallerStage.VerifyingInstall);

            Assert.True(preparing >= 0, "Expected Preparing stage.");
            Assert.True(preparing < copying, $"Expected Preparing ({preparing}) < CopyingFiles ({copying}).");
            Assert.True(copying < verifyingPayload, $"Expected CopyingFiles ({copying}) < VerifyingPayload ({verifyingPayload}).");
            Assert.True(verifyingPayload < finalizing, $"Expected VerifyingPayload ({verifyingPayload}) < FinalizingFiles ({finalizing}).");
            Assert.True(finalizing < verifyingInstall, $"Expected FinalizingFiles ({finalizing}) < VerifyingInstall ({verifyingInstall}).");

            for (var i = 1; i < collector.Items.Count; i++)
            {
                Assert.True(
                    collector.Items[i].Percent >= collector.Items[i - 1].Percent,
                    $"Percent decreased at index {i}: {collector.Items[i - 1].Percent} -> {collector.Items[i].Percent}");
            }

            Assert.Contains(collector.Items, p => p.Message.Contains("Checking .NET runtime", StringComparison.Ordinal));
            Assert.Contains(collector.Items, p => p.Message.Contains("Installing Gannet", StringComparison.Ordinal));

            InstallerOps.VerifyInstall(log, options);
            Assert.DoesNotContain(log, line => line.StartsWith("FAIL", StringComparison.Ordinal));
        }

        [Fact]
        public void ProgressWindow_SetProgress_UpdatesStageAndBar()
        {
            string? firstStage = null;
            double firstPercent = -1;
            bool? firstIndeterminate = null;
            string? secondStage = null;
            bool? secondIndeterminate = null;
            Exception? threadException = null;

            var thread = new Thread(() =>
            {
                try
                {
                    var window = new InstallerProgressWindow();
                    try
                    {
                        window.SetProgress(new InstallerProgress(
                            InstallerStage.CopyingFiles,
                            42,
                            "Installing Gannet",
                            "Copying application files"));
                        firstStage = window.StageMessage;
                        firstPercent = window.ProgressPercent;
                        firstIndeterminate = window.ProgressIsIndeterminate;

                        window.SetProgress(new InstallerProgress(
                            InstallerStage.Preparing,
                            0,
                            "Extracting files..."));
                        secondStage = window.StageMessage;
                        secondIndeterminate = window.ProgressIsIndeterminate;
                    }
                    finally
                    {
                        window.CompleteAndClose();
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            var finished = thread.Join(TimeSpan.FromSeconds(30));

            Assert.True(finished, "STA thread did not finish within 30s.");
            Assert.Null(threadException);
            Assert.Equal("Installing Gannet", firstStage);
            Assert.Equal(42, firstPercent);
            Assert.False(firstIndeterminate);
            Assert.Equal("Extracting files...", secondStage);
            Assert.True(secondIndeterminate);
        }

        private static string? FindSetupExe()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                {
                    var exe = Path.Combine(dir.FullName, "dist", "SetupGannet.exe");
                    return File.Exists(exe) ? exe : null;
                }
                dir = dir.Parent;
            }
            return null;
        }

        private static string QuoteArg(string arg)
            => "\"" + arg.Replace("\"", "\\\"") + "\"";

        private static int RunSetup(string exe, string[] args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = string.Join(" ", args.Select(QuoteArg)),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start " + exe);
            if (!process.WaitForExit(180_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                Assert.Fail("SetupGannet.exe did not exit within 180s (progress window must close automatically)");
            }
            return process.ExitCode;
        }

        [Theory]
        [Trait("Category", "Process")]
        [InlineData("--silent")]
        [InlineData("--silent-with-progress")]
        public void SetupExe_AutomatedModes_InstallToSandbox(string mode)
        {
            var exe = FindSetupExe();
            if (exe is null) return;

            var sandbox = Path.Combine(Path.GetTempPath(), "gannet-setup-sandbox-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            var report = Path.Combine(sandbox, "report.txt");

            try
            {
                var exitCode = RunSetup(exe, new[] { mode, "--sandbox-root", sandbox, "--report", report });
                var reportText = File.Exists(report) ? File.ReadAllText(report) : string.Empty;
                Assert.True(exitCode == 0, $"SetupGannet.exe exited with {exitCode}.{(reportText.Length > 0 ? "\n" + reportText : string.Empty)}");
                Assert.Contains("INSTALL-OK (sandbox)", reportText, StringComparison.Ordinal);

                var installRoot = Path.Combine(sandbox, "install");
                Assert.True(File.Exists(Path.Combine(installRoot, "app", "Gannet.Shell.exe")));
                Assert.True(File.Exists(Path.Combine(installRoot, "host", "Gannet.Host.exe")));
                var desktopRuntimeDir = Path.Combine(installRoot, "runtime", "shared", "Microsoft.WindowsDesktop.App");
                Assert.True(
                    Directory.Exists(desktopRuntimeDir) &&
                    Directory.GetDirectories(desktopRuntimeDir, "10.0.*").Any(d =>
                        File.Exists(Path.Combine(d, "PresentationFramework.dll"))),
                    "Expected a staged 10.0.x WindowsDesktop runtime containing PresentationFramework.dll");

                var desktopShared = Path.Combine(installRoot, "runtime", "shared", "Microsoft.WindowsDesktop.App");
                var coreShared = Path.Combine(installRoot, "runtime", "shared", "Microsoft.NETCore.App");
                Assert.Empty(Directory.GetDirectories(desktopShared, "8.*"));
                Assert.True(Directory.Exists(coreShared));
                Assert.Empty(Directory.GetDirectories(coreShared, "8.*"));
            }
            finally
            {
                try { Directory.Delete(sandbox, recursive: true); } catch { }
            }
        }

        [Theory]
        [Trait("Category", "Process")]
        [InlineData("--silent")]
        [InlineData("--silent-with-progress")]
        public void SetupExe_AutomatedModes_FailureExitsNonZero(string mode)
        {
            var exe = FindSetupExe();
            if (exe is null) return;

            var tempDir = Path.Combine(Path.GetTempPath(), "gannet-setup-fail-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var filePath = Path.Combine(tempDir, "not-a-directory");
            File.WriteAllText(filePath, "blocking-file");
            var report = Path.Combine(tempDir, "report.txt");

            try
            {
                var exitCode = RunSetup(exe, new[] { mode, "--sandbox-root", filePath, "--report", report });
                var reportText = File.Exists(report) ? File.ReadAllText(report) : string.Empty;
                Assert.True(exitCode != 0, $"Expected non-zero exit code.{(reportText.Length > 0 ? "\n" + reportText : string.Empty)}");
                Assert.Contains("INSTALL-FAIL", reportText, StringComparison.Ordinal);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
