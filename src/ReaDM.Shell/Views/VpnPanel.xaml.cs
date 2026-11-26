using System;
using System.Linq;
using System.Windows;
using ReaDM.Core.Engine;
using ReaDM.Core.VpnGuard;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

// TASK 0.89 (F23 / PANEL-VPN): display + explicit user actions only. Adapter
// monitoring is event-driven in the host; no polling is added here.
public partial class VpnPanel : Window
{
    private readonly VpnPanelViewModel _vm;
    private readonly VpnGuardHost? _host;

    public VpnPanel(VpnPanelViewModel? vm = null, VpnGuardHost? host = null)
    {
        InitializeComponent();
        _vm = vm ?? new VpnPanelViewModel();
        _host = host;
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        try
        {
            var adapters = new SystemNetworkAdapterInspector().GetAdapters();
            AdapterCombo.ItemsSource = adapters.Select(a => a.Name).ToList();
            if (adapters.Count > 0) AdapterCombo.SelectedIndex = 0;
        }
        catch { AdapterCombo.ItemsSource = Array.Empty<string>(); }
        BoundStatusText.Text = _vm.BoundStatus;
        HistoryGrid.ItemsSource = _vm.History;
        HonestLimitsText.Text = _vm.HonestLimits;
        if (_host is not null)
            MasterToggleButton.Content = _host.Config.MasterEnabled
                ? "Disable VPN guard" : "Enable VPN guard";
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabling });
        MasterToggleButton.Content = enabling ? "Disable VPN guard" : "Enable VPN guard";
        if (!enabling) BoundStatusText.Text = "disabled";
    }

    private void OnEngineRestart(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var pid = SharedAria2Engine.TryGet(Aria2EngineRole.Torrent)?.ProcessId ?? -1;
        var r = _host.RequestEngineRestart(pid);
        BoundStatusText.Text = r.Applied
            ? "binding applied — engine restart in progress (>1 s)"
            : $"blocked: {r.GateReason}";
    }
}
