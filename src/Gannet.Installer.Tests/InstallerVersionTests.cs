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
            Assert.Equal("1.0.1", InstallerOps.VersionText);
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
        public void WindowsInstallerSeams_DisplayVersionUsesReleaseVersion()
        {
            var seamsPath = Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "WindowsInstallerSeams.cs");
            var content = File.ReadAllText(seamsPath);
            Assert.DoesNotContain("0.5.11", content, StringComparison.Ordinal);
            Assert.True(
                content.Contains("SetValue(\"DisplayVersion\", InstallerOps.VersionText)", StringComparison.Ordinal) ||
                content.Contains("SetValue(\"DisplayVersion\", \"1.0.1\")", StringComparison.Ordinal),
                "WindowsInstallerSeams.cs must set DisplayVersion to InstallerOps.VersionText or 1.0.1.");
        }
    }
}
