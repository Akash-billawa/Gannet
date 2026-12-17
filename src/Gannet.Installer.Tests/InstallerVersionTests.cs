using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Gannet.Installer.Tests
{
    public sealed class InstallerVersionTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate Gannet.sln from " + AppContext.BaseDirectory);
        }

        [Fact]
        public void VersionText_MatchesReleaseVersion()
        {
            var assemblyVersion = typeof(InstallerOps).Assembly.GetName().Version?.ToString(3);
            Assert.Equal(assemblyVersion, InstallerOps.VersionText);
            Assert.True(Gannet.Core.Updates.SemanticVersion.TryParse(InstallerOps.VersionText, out _));
        }

        [Fact]
        public void InstallerCsproj_VersionMatchesReleaseVersion()
        {
            var csprojPath = Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "Gannet.Installer.csproj");
            var doc = XDocument.Load(csprojPath);
            var version = doc.Descendants("Version").Single().Value.Trim();
            Assert.Equal(InstallerOps.VersionText, version);
        }

        [Fact]
        public void ShellCsproj_VersionMatchesReleaseVersion()
        {
            var csprojPath = Path.Combine(FindRepoRoot(), "src", "Gannet.Shell", "Gannet.Shell.csproj");
            var doc = XDocument.Load(csprojPath);
            var version = doc.Descendants("Version").Single().Value.Trim();
            Assert.Equal(InstallerOps.VersionText, version);
        }

        [Fact]
        public void CrashReporterCsproj_VersionMatchesReleaseVersion()
        {
            var csprojPath = Path.Combine(FindRepoRoot(), "src", "Gannet.CrashReporter", "Gannet.CrashReporter.csproj");
            var doc = XDocument.Load(csprojPath);
            var version = doc.Descendants("Version").Single().Value.Trim();
            Assert.Equal(InstallerOps.VersionText, version);
        }

        [Fact]
        public void WindowsInstallerSeams_DisplayVersionUsesReleaseVersion()
        {
            var seamsPath = Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "WindowsInstallerSeams.cs");
            var content = File.ReadAllText(seamsPath);
            Assert.DoesNotContain("0.5.11", content, StringComparison.Ordinal);
            Assert.True(
                content.Contains("SetValue(\"DisplayVersion\", InstallerOps.VersionText)", StringComparison.Ordinal),
                "WindowsInstallerSeams.cs must set DisplayVersion to InstallerOps.VersionText.");
        }

        [Fact]
        public void SetupVersionLabel_IsVersionBoundAndNotHardcoded()
        {
            var root = FindRepoRoot();
            var xamlPath = Path.Combine(root, "src", "Gannet.Installer", "MainWindow.xaml");
            var codeBehindPath = Path.Combine(root, "src", "Gannet.Installer", "MainWindow.xaml.cs");
            var xaml = File.ReadAllText(xamlPath);
            var codeBehind = File.ReadAllText(codeBehindPath);

            Assert.False(
                Regex.IsMatch(xaml, @"Text=""Version [0-9]+\.[0-9]+\.[0-9]+"""),
                "MainWindow.xaml must not contain a hardcoded version label.");
            Assert.Contains("x:Name=\"SetupVersionText\"", xaml, StringComparison.Ordinal);
            Assert.Contains(
                "SetupVersionText.Text = \"Version \" + InstallerOps.VersionText;",
                codeBehind,
                StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("1.0.1", true, 1, 0, 1)]
        [InlineData("v2.3.4", true, 2, 3, 4)]
        [InlineData(null, false, 0, 0, 0)]
        [InlineData("", false, 0, 0, 0)]
        [InlineData("1.0", false, 0, 0, 0)]
        [InlineData("not-a-version", false, 0, 0, 0)]
        public void TryParseVersion_ParsesValidAndRejectsInvalid(
            string input, bool expectedOk, int major, int minor, int patch)
        {
            var ok = InstallerOps.TryParseVersion(input, out var version);
            Assert.Equal(expectedOk, ok);
            if (expectedOk)
                Assert.Equal(new Gannet.Core.Updates.SemanticVersion(major, minor, patch), version);
        }
    }
}
