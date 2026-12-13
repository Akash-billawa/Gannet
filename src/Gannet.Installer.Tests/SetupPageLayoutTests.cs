#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Xml.Linq;

namespace Gannet.Installer.Tests
{
    public sealed class SetupPageLayoutTests
    {
        private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate Gannet.sln from " + AppContext.BaseDirectory);
        }

        private static string MainWindowXamlPath() =>
            Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "MainWindow.xaml");

        private static string MainWindowCodePath() =>
            Path.Combine(FindRepoRoot(), "src", "Gannet.Installer", "MainWindow.xaml.cs");

        [Fact]
        public void RailStepsFor_NonWorkingPages_ReturnExpectedTuple()
        {
            Assert.Equal(
                (MainWindow.RailStepState.Current, MainWindow.RailStepState.Pending, MainWindow.RailStepState.Pending),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Ready));
            Assert.Equal(
                (MainWindow.RailStepState.Done, MainWindow.RailStepState.Done, MainWindow.RailStepState.Done),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Success));
            Assert.Equal(
                (MainWindow.RailStepState.Failed, MainWindow.RailStepState.Pending, MainWindow.RailStepState.Pending),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Error));
            Assert.Equal(
                (MainWindow.RailStepState.Done, MainWindow.RailStepState.Done, MainWindow.RailStepState.Current),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Restart));
            Assert.Equal(
                (MainWindow.RailStepState.Pending, MainWindow.RailStepState.Current, MainWindow.RailStepState.Pending),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Connector, fromFinished: false));
            Assert.Equal(
                (MainWindow.RailStepState.Done, MainWindow.RailStepState.Current, MainWindow.RailStepState.Pending),
                MainWindow.RailStepsFor(MainWindow.SetupPageKind.Connector, fromFinished: true));
        }

        [Theory]
        [InlineData(null, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.Preparing, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.VerifyingPayload, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.StoppingApps, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.BackingUpState, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.CopyingFiles, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.FinalizingFiles, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.Uninstalling, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.RemovingFiles, "Current", "Pending", "Pending")]
        [InlineData(InstallerStage.RegisteringBrowsers, "Done", "Current", "Pending")]
        [InlineData(InstallerStage.RemovingIntegration, "Done", "Current", "Pending")]
        [InlineData(InstallerStage.VerifyingInstall, "Done", "Done", "Current")]
        [InlineData(InstallerStage.Completed, "Done", "Done", "Current")]
        [InlineData(InstallerStage.Removed, "Done", "Done", "Current")]
        [InlineData(InstallerStage.RollingBack, "Failed", "Pending", "Pending")]
        [InlineData(InstallerStage.Failed, "Failed", "Pending", "Pending")]
        public void RailStepsFor_WorkingStages_MapToExpectedRailStates(
            InstallerStage? stage,
            string expectedInstall,
            string expectedBrowser,
            string expectedFinished)
        {
            var actual = MainWindow.RailStepsFor(MainWindow.SetupPageKind.Working, stage);
            Assert.Equal(
                (Enum.Parse<MainWindow.RailStepState>(expectedInstall),
                 Enum.Parse<MainWindow.RailStepState>(expectedBrowser),
                 Enum.Parse<MainWindow.RailStepState>(expectedFinished)),
                actual);
        }

        [Fact]
        public void ClampWindowSizeToWorkArea_LeavesNormalDesktopUnchangedAndClampsSmallWorkArea()
        {
            var desktop = MainWindow.ClampWindowSizeToWorkArea(new Rect(0, 0, 1920, 1040));
            Assert.Equal((760d, 480d), desktop);

            // 1366x768 at 200% DPI -> 683x384 screen DIPs, ~683x360 work area
            var scaled = MainWindow.ClampWindowSizeToWorkArea(new Rect(0, 0, 683, 360));
            Assert.Equal((667d, 344d), scaled);
        }

        [Fact]
        public void MainWindowXaml_SatisfiesR1LayoutAndRailContract()
        {
            var xamlText = File.ReadAllText(MainWindowXamlPath());
            var doc = XDocument.Parse(xamlText);
            var root = doc.Root!;

            Assert.Equal("760", (string?)root.Attribute("Width"));
            Assert.Equal("480", (string?)root.Attribute("Height"));
            Assert.Equal("None", (string?)root.Attribute("WindowStyle"));
            Assert.Equal("NoResize", (string?)root.Attribute("ResizeMode"));
            Assert.Equal("Transparent", (string?)root.Attribute("Background"));

            var cardBorder = root.Elements(WpfNs + "Border").Single();
            Assert.Equal("0", (string?)cardBorder.Attribute("Margin"));
            Assert.Equal("14", (string?)cardBorder.Attribute("CornerRadius"));
            Assert.Equal("1", (string?)cardBorder.Attribute("BorderThickness"));
            Assert.Null(cardBorder.Descendants(WpfNs + "DropShadowEffect").SingleOrDefault());

            var rootGrid = cardBorder.Element(WpfNs + "Grid")!;
            var firstColumn = rootGrid
                .Element(WpfNs + "Grid.ColumnDefinitions")!
                .Elements(WpfNs + "ColumnDefinition")
                .First();
            Assert.Equal("200", (string?)firstColumn.Attribute("Width"));

            var namedElements = doc.Descendants()
                .Select(e => (string?)e.Attribute(XamlNs + "Name"))
                .Where(n => n is not null)
                .ToList();

            Assert.Equal(1, namedElements.Count(n => n == "SetupVersionText"));
            Assert.Contains("RailInstallRow", namedElements);
            Assert.Contains("RailBrowserRow", namedElements);
            Assert.Contains("RailFinishedRow", namedElements);
            Assert.Contains("RailInstallGlyph", namedElements);
            Assert.Contains("RailBrowserGlyph", namedElements);
            Assert.Contains("RailFinishedGlyph", namedElements);

            Assert.DoesNotContain("Step1Glyph", namedElements);
            Assert.DoesNotContain("Step2Glyph", namedElements);
            Assert.DoesNotContain("Step3Glyph", namedElements);
            Assert.DoesNotContain("Step4Glyph", namedElements);
            Assert.DoesNotContain("Step5Glyph", namedElements);

            Assert.DoesNotContain("Per-user install", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("No administrator rights", xamlText, StringComparison.Ordinal);
            Assert.DoesNotContain("Your settings are kept", xamlText, StringComparison.Ordinal);
        }

        [Fact]
        public void MainWindowCode_HasNoRemainingStep1Through5Identifiers()
        {
            var code = File.ReadAllText(MainWindowCodePath());
            foreach (var name in new[] { "Step1", "Step2", "Step3", "Step4", "Step5" })
            {
                Assert.DoesNotContain(name, code, StringComparison.Ordinal);
            }
        }
    }
}
