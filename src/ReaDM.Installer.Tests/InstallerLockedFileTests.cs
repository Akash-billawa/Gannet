using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReaDM.Installer.Tests
{
    // AT-01 regression pins (TASK 0.64 / v2.0.1): the InstallerOps.Install pass
    // must survive an install root whose payload files are locked by a running
    // engine, and must never wipe the root before the new payload is staged.
    public sealed class InstallerLockedFileTests
    {
        static readonly byte[] ShellExeBytes = { 1, 2, 3, 4 };
        static readonly byte[] ShellDllNewBytes = { 9, 9, 9, 9 };
        static readonly byte[] NewAria2cBytes =
            System.Text.Encoding.ASCII.GetBytes("aria2c-1.37.0-payload");
        static readonly byte[] HostExeBytes = { 7, 6, 5 };

        static readonly byte[] OldAria2cBytes =
            System.Text.Encoding.ASCII.GetBytes("aria2c-0.0.1-old-locked");

        sealed class Layout : IDisposable
        {
            public readonly string Root;
            public readonly string PayloadApp;
            public readonly string PayloadHost;
            public readonly string InstallRoot;
            public readonly string DataRoot;

            public Layout()
            {
                Root = Path.Combine(Path.GetTempPath(),
                    "readm-install-tests-" + Guid.NewGuid().ToString("N"));
                PayloadApp = Path.Combine(Root, "payload", "app");
                PayloadHost = Path.Combine(Root, "payload", "host");
                InstallRoot = Path.Combine(Root, "install");
                DataRoot = Path.Combine(Root, "data");
                Directory.CreateDirectory(PayloadApp);
                Directory.CreateDirectory(PayloadHost);
                File.WriteAllBytes(Path.Combine(PayloadApp, "ReaDM.Shell.exe"), ShellExeBytes);
                File.WriteAllBytes(Path.Combine(PayloadApp, "ReaDM.Core.dll"), new byte[] { 4, 5, 6, 7 });
                File.WriteAllBytes(Path.Combine(PayloadApp, "ReaDM.Shell.dll"), ShellDllNewBytes);
                File.WriteAllBytes(Path.Combine(PayloadApp, "aria2c.exe"), NewAria2cBytes);
                Directory.CreateDirectory(Path.Combine(PayloadApp, "local", "cs"));
                File.WriteAllBytes(Path.Combine(PayloadApp, "local", "cs", "ReaDM.Shell.resources.dll"), new byte[] { 1 });
                File.WriteAllBytes(Path.Combine(PayloadHost, "ReaDM.Host.exe"), HostExeBytes);
            }

            public void SeedExistingInstall(byte[] aria2cBytes)
            {
                var app = Path.Combine(InstallRoot, "app");
                var host = Path.Combine(InstallRoot, "host");
                Directory.CreateDirectory(app);
                Directory.CreateDirectory(host);
                // Stale files that must be upgraded / swept by the new pass.
                File.WriteAllBytes(Path.Combine(app, "ReaDM.Shell.exe"), new byte[] { 0, 0 });
                File.WriteAllBytes(Path.Combine(app, "ReaDM.Shell.dll"), new byte[] { 8, 8, 8 });
                File.WriteAllBytes(Path.Combine(app, "aria2c.exe"), aria2cBytes);
                File.WriteAllBytes(Path.Combine(app, "ObsoleteOldThing.dll"), new byte[] { 1 });
                File.WriteAllBytes(Path.Combine(host, "ReaDM.Host.exe"), new byte[] { 0, 0, 0 });
                File.WriteAllText(Path.Combine(InstallRoot, "README-recovery.md"), "old");
            }

            public void Dispose()
            {
                try { Directory.Delete(Root, true); } catch { }
            }
        }

        static FileStream LockLikeRunningEngine(string path)
            => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        static InstallerOps.InstallOptions Sandbox(Layout l)
            => new InstallerOps.InstallOptions(l.InstallRoot, l.DataRoot,
                SkipProcessKill: true, SkipShellIntegration: true);

        [Fact]
        public void Install_LockedIdenticalBinary_IsSkippedAndUpgradeSucceeds()
        {
            using var l = new Layout();
            l.SeedExistingInstall(NewAria2cBytes); // payload-identical bytes, locked
            using var gate = LockLikeRunningEngine(Path.Combine(l.InstallRoot, "app", "aria2c.exe"));
            var log = new List<string>();

            InstallerOps.Install(l.PayloadApp, l.PayloadHost, log, Sandbox(l));

            Assert.Equal(ShellExeBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "app", "ReaDM.Shell.exe")));
            Assert.Equal(ShellDllNewBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "app", "ReaDM.Shell.dll")));
            Assert.Equal(HostExeBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "host", "ReaDM.Host.exe")));
            Assert.Equal(NewAria2cBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "app", "aria2c.exe")));
            Assert.False(File.Exists(Path.Combine(l.InstallRoot, "app", "ObsoleteOldThing.dll")),
                "obsolete file not in the new payload must be swept");
            Assert.True(File.Exists(Path.Combine(l.InstallRoot, "README-recovery.md")));
            Assert.True(File.Exists(Path.Combine(l.InstallRoot, "app", "local", "cs", "ReaDM.Shell.resources.dll")),
                "nested payload folder must be deployed");
            Assert.Contains(log, line => line.Contains("Skipped locked identical file: app/aria2c.exe (SHA-256 match)"));
        }

        [Fact]
        public void Install_LockedChangedBinary_IsRenameSwapped()
        {
            using var l = new Layout();
            l.SeedExistingInstall(OldAria2cBytes); // bytes differ from payload, locked
            using var gate = LockLikeRunningEngine(Path.Combine(l.InstallRoot, "app", "aria2c.exe"));
            var log = new List<string>();

            InstallerOps.Install(l.PayloadApp, l.PayloadHost, log, Sandbox(l));

            Assert.Equal(NewAria2cBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "app", "aria2c.exe")));
            var strays = Directory.GetFiles(l.InstallRoot, "aria2c.exe.old.*", SearchOption.AllDirectories);
            var stray = Assert.Single(strays);
            Assert.Equal(OldAria2cBytes, File.ReadAllBytes(stray));
            Assert.Contains(log, line => line.Contains("Renamed locked file to pending: app/aria2c.exe.old.<ticks>"));
            Assert.Contains(log, line => line.Contains("Swapped in new file: app/aria2c.exe"));
        }

        [Fact]
        public void Install_SecondPassCollectsPreviousPendingRename()
        {
            using var l = new Layout();
            l.SeedExistingInstall(OldAria2cBytes);
            var log = new List<string>();
            using (var gate = LockLikeRunningEngine(Path.Combine(l.InstallRoot, "app", "aria2c.exe")))
            {
                InstallerOps.Install(l.PayloadApp, l.PayloadHost, log, Sandbox(l));
            }
            var pending = Directory.GetFiles(l.InstallRoot, "aria2c.exe.old.*", SearchOption.AllDirectories);
            Assert.Single(pending);

            // No payload change, no lock: the next pass sweeps the .old stray.
            var log2 = new List<string>();
            InstallerOps.Install(l.PayloadApp, l.PayloadHost, log2, Sandbox(l));
            Assert.Empty(Directory.GetFiles(l.InstallRoot, "aria2c.exe.old.*", SearchOption.AllDirectories));
            Assert.Contains(log2, line => line.Contains("Removed stale file: app/aria2c.exe.old."));
        }

        [Fact]
        public void Install_FreshProfile_InstallsCleanly()
        {
            using var l = new Layout();
            var log = new List<string>();

            InstallerOps.Install(l.PayloadApp, l.PayloadHost, log, Sandbox(l));

            Assert.Equal(ShellExeBytes, File.ReadAllBytes(Path.Combine(l.InstallRoot, "app", "ReaDM.Shell.exe")));
            Assert.True(File.Exists(Path.Combine(l.InstallRoot, "host", "ReaDM.Host.exe")));
            Assert.True(File.Exists(Path.Combine(l.InstallRoot, "README-recovery.md")));
            Assert.DoesNotContain(log, line => line.Contains("Skipped locked"));
        }
    }
}
