using System;
using System.IO;
using System.Threading;
using System.Windows;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Gannet.Shell.ViewModels;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class HealthPanelEmptyStateTests
{
    [Theory]
    [InlineData(null, "Confidence: None")]
    [InlineData("", "Confidence: None")]
    [InlineData("   ", "Confidence: None")]
    [InlineData("Partial", "Confidence: Partial")]
    [InlineData(" Full ", "Confidence: Full")]
    public void ConfidenceLabel_FormatsWithPrefixAndNoneFallback(string? input, string expected)
    {
        var label = HealthPanelText.ConfidenceLabel(input);
        Assert.StartsWith("Confidence:", label, StringComparison.Ordinal);
        Assert.Equal(expected, label);
    }

    [Theory]
    [InlineData("no score", "  |  no score")]
    [InlineData("45 ms ago", "  |  45 ms ago")]
    [InlineData("stale", "  |  stale")]
    public void AgeLabel_NonBlank_IncludesVisibleSeparator(string age, string expected)
    {
        var label = HealthPanelText.AgeLabel(age);
        Assert.Contains("|", label, StringComparison.Ordinal);
        Assert.Equal(expected, label);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AgeLabel_Blank_ReturnsEmptyWithNoSeparator(string? age)
    {
        var label = HealthPanelText.AgeLabel(age);
        Assert.Equal(string.Empty, label);
        Assert.DoesNotContain("|", label, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(5, false)]
    public void ShouldShowFactorsEmpty_ReflectsFactorCount(int count, bool expected)
    {
        Assert.Equal(expected, HealthPanelText.ShouldShowFactorsEmpty(count));
    }

    [Fact]
    public void ViewModel_FreshAndResetWithNull_ReportEmptyState()
    {
        var vm = new HealthPanelViewModel();

        Assert.False(vm.HasFactors);
        Assert.Empty(vm.Factors);
        Assert.Equal("None", vm.Confidence);
        Assert.Equal("no score", vm.Age);
        Assert.False(string.IsNullOrWhiteSpace(vm.FactorsEmptyMessage));
        Assert.True(vm.FactorsEmptyMessage.Length >= 20);
        Assert.True(HealthPanelText.ShouldShowFactorsEmpty(vm.Factors.Count));

        vm.Update(SampleResult());
        Assert.True(vm.HasFactors);

        vm.Update(null);
        Assert.False(vm.HasFactors);
        Assert.Empty(vm.Factors);
        Assert.Equal("None", vm.Confidence);
        Assert.Equal("no score", vm.Age);
        Assert.False(string.IsNullOrWhiteSpace(vm.FactorsEmptyMessage));
    }

    [Fact]
    public void ViewModel_WithRealFactors_MarksHasFactorsTrue_AndGridVisible()
    {
        var vm = new HealthPanelViewModel();

        vm.Update(SampleResult());

        Assert.True(vm.HasFactors);
        Assert.Equal(2, vm.Factors.Count);
        Assert.False(HealthPanelText.ShouldShowFactorsEmpty(vm.Factors.Count));
        Assert.Equal("Partial", vm.Confidence);
        Assert.Equal("45 ms ago", vm.Age);
    }

    [Fact]
    public void HealthPanel_EmptyState_RealFactors_AndMasterDisable_UseSharedFormattingAndToggleVisibility()
    {
        RunSta(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "hl-empty-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var journal = new TorrentJournal(Path.Combine(dir, "journal.db"));
                using var host = new HealthHost(dir, journal);
                var vm = new HealthPanelViewModel();
                var panel = new HealthPanel(vm, host);

                Assert.Equal("Confidence: None", panel.ConfidenceText.Text);
                Assert.Equal("  |  no score", panel.AgeText.Text);
                Assert.Equal(Visibility.Collapsed, panel.FactorGrid.Visibility);
                Assert.Equal(Visibility.Visible, panel.FactorsEmptyText.Visibility);
                Assert.Equal(vm.FactorsEmptyMessage, panel.FactorsEmptyText.Text);

                vm.Update(SampleResult());
                panel.Refresh();

                Assert.Equal("Confidence: Partial", panel.ConfidenceText.Text);
                Assert.Equal("  |  45 ms ago", panel.AgeText.Text);
                Assert.Equal(Visibility.Visible, panel.FactorGrid.Visibility);
                Assert.Equal(Visibility.Collapsed, panel.FactorsEmptyText.Visibility);

                panel.MasterToggleButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                Assert.False(host.Config.MasterEnabled);
                Assert.Equal("Confidence: None", panel.ConfidenceText.Text);
                Assert.Equal("  |  no score", panel.AgeText.Text);
                Assert.Equal(Visibility.Collapsed, panel.FactorGrid.Visibility);
                Assert.Equal(Visibility.Visible, panel.FactorsEmptyText.Visibility);

                panel.Close();
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }

    private static HealthScoreResult SampleResult() => new(
        TorrentId: "t-1",
        Score: 84,
        Band: HealthBand.Good,
        Confidence: Confidence.Partial,
        Factors: new[]
        {
            new HealthFactor(HealthFactorNames.Seed, 0.30, 0.90, 27.0),
            new HealthFactor(HealthFactorNames.Tracker, 0.20, null, 0.0)
        },
        AsOf: DateTimeOffset.UtcNow,
        StaleAfterMs: 30_000,
        Reason: "ok",
        AgeMs: 45,
        IsStale: false,
        UnknownFactors: new[] { HealthFactorNames.Tracker, HealthFactorNames.SwarmAge },
        CoverageScope: new CoverageScope(
            new[] { HealthFactorNames.Seed },
            new[] { HealthFactorNames.Seed },
            new[] { HealthFactorNames.Tracker, HealthFactorNames.SwarmAge }));

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
