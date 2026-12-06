using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using Gannet.Core.Seeding;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class SeedingPanel : Window
{
    private readonly SeedingViewModel _vm;
    private readonly Func<string, bool>? _pause;
    private readonly Func<string, bool>? _resume;
    private readonly Func<string, bool>? _stop;
    private readonly SeedController? _controller;

    public SeedingPanel(SeedGoalStore goals, RatioLedger ledger, Gannet.Core.Journal.TorrentJournal journal,
        SeedController? controller = null, Func<string, bool>? pause = null,
        Func<string, bool>? resume = null, Func<string, bool>? stop = null)
    {
        InitializeComponent();
        _vm = new SeedingViewModel(goals, ledger, journal);
        _controller = controller;
        _pause = pause; _resume = resume; _stop = stop;
        Grid.ItemsSource = _vm.Rows;
        _vm.Load();
        StatusText.Text = _vm.Status;
    }

    private string SelectedId()
        => (Grid.SelectedItem as SeedingRow)?.ReaadmId ?? TorrentBox.Text.Trim();

    private void RefreshStatus()
    {
        WarningText.Text = _vm.Warning;
        StatusText.Text = _vm.Status;
    }

    private void OnRefresh(object sender, RoutedEventArgs e) { _vm.Load(); RefreshStatus(); }

    // DP-80-08: surface the bt-seed-unverified warning in the panel.
    private void OnUnverifiedChanged(object sender, RoutedEventArgs e)
    {
        if (UnverifiedCheck.IsChecked == true)
        {
            WarningText.Text = SeedUnverifiedGuard.WarningMessage;
            StatusText.Text = "bt-seed-unverified=true; seeding without hash verification.";
        }
        else
        {
            WarningText.Text = "";
            StatusText.Text = "bt-seed-unverified=false; hash verification enabled.";
        }
    }

    private void OnSetGoal(object sender, RoutedEventArgs e)
    {
        var id = SelectedId();
        if (string.IsNullOrEmpty(id)) { StatusText.Text = "Select a torrent or enter a reaadm id."; return; }
        var mode = (ModeCombo.SelectedIndex switch
        {
            1 => SeedGoalMode.Time,
            2 => SeedGoalMode.RatioOrTime,
            3 => SeedGoalMode.UntilIStop,
            _ => SeedGoalMode.Ratio
        });
        double ratio = double.TryParse(RatioBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var rv) ? rv : 1.0;
        int minutes = int.TryParse(TimeBox.Text, out var tv) ? tv : 0;
        StatusText.Text = _vm.SetGoal(id, new SeedGoal(mode, ratio, minutes), DateTimeOffset.UtcNow);
        RefreshStatus();
    }

    private void OnPause(object sender, RoutedEventArgs e)
    {
        var id = SelectedId();
        if (_controller is null || _pause is null) { StatusText.Text = "Engine not wired."; return; }
        var r = _controller.PauseSeed(id, _pause, Gannet.Core.Engine.TorrentAutonomyLevel.Automatic,
            false, DateTimeOffset.UtcNow);
        StatusText.Text = r.Allowed ? "Seed paused." : $"Refused: {r.Reason}";
    }

    private void OnResume(object sender, RoutedEventArgs e)
    {
        var id = SelectedId();
        if (_controller is null || _resume is null) { StatusText.Text = "Engine not wired."; return; }
        var r = _controller.ResumeSeed(id, _resume, _ => true, Gannet.Core.Engine.TorrentAutonomyLevel.Automatic,
            false, DateTimeOffset.UtcNow);
        StatusText.Text = r.Allowed ? $"Seed resumed; position restored={r.PositionRestored}." : $"Refused: {r.Reason}";
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        var id = SelectedId();
        if (_controller is null || _stop is null) { StatusText.Text = "Engine not wired."; return; }
        var r = _controller.ForceStopSeed(id, _stop, Gannet.Core.Engine.TorrentAutonomyLevel.Automatic,
            false, DateTimeOffset.UtcNow);
        StatusText.Text = r.Allowed ? "Seed stopped; payload preserved." : $"Refused: {r.Reason}";
    }

    private void OnEvaluate(object sender, RoutedEventArgs e)
    {
        var id = SelectedId();
        var row = _vm.Rows.FirstOrDefault(r => r.ReaadmId == id);
        var local = double.TryParse(row?.LocalRatio.Replace(" (local)", ""), NumberStyles.Any,
            CultureInfo.InvariantCulture, out var lr) ? lr : 0;
        StatusText.Text = _vm.Evaluate(id, local, TimeSpan.Zero, DateTimeOffset.UtcNow);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
