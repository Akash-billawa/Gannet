using System;
using System.Linq;
using System.Windows;
using Gannet.Core.SwarmRecovery;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.88 (F2 / PANEL-SWARM): panel code-behind. Display-only; recovery
// actions are Gate-routed by the host, never triggered by a UI click here.
public partial class SwarmPanel : Window
{
    private readonly SwarmPanelViewModel _vm;
    private readonly SwarmRecoveryHost? _host;
    private readonly string? _gid;

    public SwarmPanel(SwarmPanelViewModel? vm = null, SwarmRecoveryHost? host = null, string? gid = null)
    {
        InitializeComponent();
        _vm = vm ?? new SwarmPanelViewModel();
        _host = host;
        _gid = gid;
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        StallIndicatorText.Text = _vm.StallIndicator;
        RecoveryStatusText.Text = _vm.RecoveryStatus;
        PrivacyRestrictionText.Text = "Private and Unknown-privacy torrents are never auto-recovered.";
        HistoryGrid.ItemsSource = _vm.History;
        HonestLimitsText.Text = _vm.HonestLimits;
        if (_host is not null)
            MasterToggleButton.Content = _host.Config.MasterEnabled
                ? "Disable swarm recovery" : "Enable swarm recovery";
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        // Re-read the last Gate-attributed result; never triggers a recovery.
        var last = _host?.Service.LastResult;
        if (last is null) { RecoveryStatusText.Text = "no recovery"; return; }
        RecoveryStatusText.Text = $"{last.Action} — {last.GateReason} ({(last.Applied ? "applied" : "blocked")})";
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        _host.SetMasterEnabled(enabling);
        MasterToggleButton.Content = enabling ? "Disable swarm recovery" : "Enable swarm recovery";
        if (!enabling)
        {
            StallIndicatorText.Text = "cannot determine";
            RecoveryStatusText.Text = "disabled";
        }
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
