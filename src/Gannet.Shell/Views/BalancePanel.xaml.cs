using System;
using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class BalancePanel : Window
{
    private readonly BalancePanelViewModel _vm;
    private readonly Action? _openCaps;
    private readonly BalanceHost? _host;

    public BalancePanel(BalancePanelViewModel? vm = null, Action? openCaps = null, BalanceHost? host = null)
    {
        InitializeComponent();
        _vm = vm ?? new BalancePanelViewModel();
        _openCaps = openCaps;
        _host = host;
        DataContext = _vm;
        Refresh();
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        var registered = _host.SetMasterEnabled(enabling);
        MasterToggleButton.Content = enabling ? "Disable protection" : "Enable protection";
        StatusBadge.Text = enabling
            ? $"{(registered ? "Degraded" : "NotMonitoring")} (seed + upload balance + active count)"
            : "Idle (seed + upload balance + active count)";
    }

    public void Refresh()
    {
        StatusBadge.Text = _vm.StatusBadge;
        LevelText.Text = "Level: " + _vm.Level;
        SignalGrid.ItemsSource = _vm.Signals;
        AdvisoryText.Text = _vm.Advisory;
        HonestLimitsText.Text = _vm.HonestLimits;
    }

    private void OnEffective(object sender, RoutedEventArgs e) => _openCaps?.Invoke();

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
