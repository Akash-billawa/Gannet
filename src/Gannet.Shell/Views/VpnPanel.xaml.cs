using System;
using System.Linq;
using System.Windows;
using Gannet.Core.Engine;
using Gannet.Core.VpnGuard;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.89 (F23 / PANEL-VPN): display + explicit user actions only. Adapter
// monitoring is event-driven in the host; no polling is added here.
public partial class VpnPanel : Window
{
    private readonly VpnPanelViewModel _vm;
    private readonly VpnGuardHost? _host;
    private readonly Action<NetworkAdapterInfo>? _bindAdapter;

    public VpnPanel(
        VpnPanelViewModel? vm = null,
        VpnGuardHost? host = null,
        Action<NetworkAdapterInfo>? bindAdapter = null)
    {
        InitializeComponent();
        _vm = vm ?? new VpnPanelViewModel();
        _host = host;
        _bindAdapter = bindAdapter;
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        try
        {
            var adapters = new SystemNetworkAdapterInspector().GetAdapters();
            _vm.Adapters = adapters;
            AdapterCombo.ItemsSource = adapters;
            var configuredId = _host?.Config.BoundAdapterGuid;
            var match = string.IsNullOrWhiteSpace(configuredId)
                ? null
                : adapters.FirstOrDefault(a =>
                    string.Equals(a.Id, configuredId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                AdapterCombo.SelectedValue = match.Id;
                _vm.SelectedAdapterId = match.Id;
            }
            else if (adapters.Count > 0)
            {
                AdapterCombo.SelectedIndex = 0;
                _vm.SelectedAdapterId = adapters[0].Id;
            }
            else
            {
                _vm.SelectedAdapterId = null;
            }
        }
        catch
        {
            _vm.Adapters = Array.Empty<NetworkAdapterInfo>();
            _vm.SelectedAdapterId = null;
            AdapterCombo.ItemsSource = Array.Empty<NetworkAdapterInfo>();
        }
        BoundStatusText.Text = _vm.BoundStatus;
        HistoryGrid.ItemsSource = _vm.History;
        KillswitchBadge.Text = VpnFacts.ShortDisclosure;
        HonestLimitsText.Text = _vm.HonestLimits;
        if (_host is not null)
            MasterToggleButton.Content = _host.Config.MasterEnabled
                ? "Disable VPN guard" : "Enable VPN guard";
    }

    private void OnSaveBinding(object sender, RoutedEventArgs e)
    {
        if (AdapterCombo.SelectedItem is not NetworkAdapterInfo selected)
        {
            _vm.BoundStatus = "cannot determine";
            BoundStatusText.Text = _vm.BoundStatus;
            return;
        }
        _vm.SelectedAdapterId = selected.Id;
        if (_host is not null)
        {
            _host.ApplyConfigNow(_host.Config with { BoundAdapterGuid = selected.Id });
        }
        _bindAdapter?.Invoke(selected);
        var eval = _host?.Service.LastEvaluation;
        var addr = _host?.BoundLocalAddress;
        var status = eval is not null
            ? (addr is not null ? $"{eval.State} ({selected.Name} - {addr})" : $"{eval.State} ({selected.Name})")
            : $"saved ({selected.Name}) - restart engine to apply";
        _vm.BoundStatus = status;
        BoundStatusText.Text = status;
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

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
