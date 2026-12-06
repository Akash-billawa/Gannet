using System;
using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class WatchdogPanel : Window
{
    private readonly WatchdogPanelViewModel _vm;
    private readonly Action? _openCaps;
    private readonly WatchdogHost? _host;

    public WatchdogPanel(WatchdogPanelViewModel? vm = null, Action? openCaps = null, WatchdogHost? host = null)
    {
        InitializeComponent();
        _vm = vm ?? new WatchdogPanelViewModel();
        _openCaps = openCaps;
        _host = host;
        DataContext = _vm;
        Refresh();
    }

    public void Refresh()
    {
        StatusBadge.Text = _vm.StatusBadge;
        LevelText.Text = "Level: " + _vm.Level;
        SignalGrid.ItemsSource = _vm.Signals;
        AdvisoryText.Text = _vm.OverSubscribed ? _vm.Advisory : "";
        HonestLimitsText.Text = _vm.HonestLimits;
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        var registered = _host.SetMasterEnabled(enabling);
        ToggleMasterButton.Content = enabling ? "Disable protection" : "Enable protection";
        StatusBadge.Text = enabling
            ? $"{(registered ? "Degraded (connection)" : "NotProtecting (connection)")}"
            : "Idle (connection)";
    }

    private void OnEffective(object sender, RoutedEventArgs e) => _openCaps?.Invoke();

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
