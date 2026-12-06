using System;
using System.Collections.Generic;
using System.IO;

namespace Gannet.Installer.Tests
{
    public sealed class ConnectorDeploymentTests
    {
        sealed class TempLayout : IDisposable
        {
            public readonly string Root;
            public readonly string PayloadApp;
            public readonly string PayloadHost;
            public readonly string PayloadConnector;
            public readonly string InstallRoot;
            public readonly string DataRoot;

            public TempLayout()
            {
                Root = Path.Combine(Path.GetTempPath(),
                    "gannet-connector-tests-" + Guid.NewGuid().ToString("N"));
                PayloadApp = Path.Combine(Root, "payload", "app");
                PayloadHost = Path.Combine(Root, "payload", "host");
                PayloadConnector = Path.Combine(Root, "payload", "connector");
                InstallRoot = Path.Combine(Root, "install");
                DataRoot = Path.Combine(Root, "data");

                Directory.CreateDirectory(PayloadApp);
                Directory.CreateDirectory(PayloadHost);
                Directory.CreateDirectory(Path.Combine(PayloadConnector, "chromium"));
                Directory.CreateDirectory(Path.Combine(PayloadConnector, "firefox"));

                File.WriteAllBytes(Path.Combine(PayloadApp, "Gannet.Shell.exe"), new byte[] { 1, 2, 3, 4 });
                File.WriteAllBytes(Path.Combine(PayloadHost, "Gannet.Host.exe"), new byte[] { 5, 6, 7, 8 });
                File.WriteAllText(Path.Combine(PayloadConnector, "chromium", "manifest.json"), "{\"manifest_version\":3}");
                File.WriteAllText(Path.Combine(PayloadConnector, "firefox", "manifest.json"), "{\"manifest_version\":2}");
                File.WriteAllText(Path.Combine(PayloadConnector, "links.json"), "{\"chromium\":\"\",\"edge\":\"\",\"firefox\":\"\"}");
            }

            public void Dispose()
            {
                try { Directory.Delete(Root, true); } catch { }
            }
        }

        [Fact]
        public void Install_DeploysConnector_AndSweepsStaleConnectorWhenPayloadDropsIt()
        {
            using var layout = new TempLayout();
            var options = new InstallerOps.InstallOptions(
                InstallRoot: layout.InstallRoot,
                DataRoot: layout.DataRoot,
                SkipProcessKill: true,
                SkipShellIntegration: true);

            var log = new List<string>();
            InstallerOps.Install(layout.PayloadApp, layout.PayloadHost, log, options);

            var deployedChromiumManifest = Path.Combine(layout.InstallRoot, "connector", "chromium", "manifest.json");
            var deployedFirefoxManifest = Path.Combine(layout.InstallRoot, "connector", "firefox", "manifest.json");
            var deployedLinks = Path.Combine(layout.InstallRoot, "connector", "links.json");

            Assert.True(File.Exists(deployedChromiumManifest));
            Assert.True(File.Exists(deployedFirefoxManifest));
            Assert.True(File.Exists(deployedLinks));

            InstallerOps.VerifyInstall(log, options);
            Assert.DoesNotContain(log, line => line.StartsWith("FAIL", StringComparison.Ordinal));

            Directory.Delete(layout.PayloadConnector, true);

            var log2 = new List<string>();
            InstallerOps.Install(layout.PayloadApp, layout.PayloadHost, log2, options);

            Assert.False(File.Exists(deployedChromiumManifest));
            Assert.False(File.Exists(deployedFirefoxManifest));
            Assert.False(File.Exists(deployedLinks));
        }
    }
}
