using System.Windows;
using ReaDM.Core.Scanner;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

// TASK 0.90 (F24 / PANEL-SCANNER): display + explicit user actions only. The
// real scan process and MOVE are performed by the shipped hooks; this panel
// never deletes a file and never auto-approves quarantine.
public partial class ScannerPanel : Window
{
    private readonly ScannerPanelViewModel _vm;
    private readonly ScannerHost? _host;
    private readonly string? _torrentId;

    public ScannerPanel(ScannerPanelViewModel? vm = null, ScannerHost? host = null, string? torrentId = null)
    {
        InitializeComponent();
        _vm = vm ?? new ScannerPanelViewModel();
        _host = host;
        _torrentId = torrentId;
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        ScanStatusText.Text = _vm.ScanStatus;
        QuarantineStatusText.Text = _vm.QuarantineStatus;
        CustomCommandBox.Text = _host?.Config.CustomCommandTemplate ?? "";
        QuarantineDirBox.Text = _host?.Config.QuarantineDirectory ?? "";
        HonestLimitsText.Text = _vm.HonestLimits;
        if (_host is not null)
            MasterToggleButton.Content = _host.Config.MasterEnabled ? "Disable scanner" : "Enable scanner";
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabling });
        MasterToggleButton.Content = enabling ? "Disable scanner" : "Enable scanner";
        if (!enabling) ScanStatusText.Text = "disabled";
    }

    private void OnApprove(object sender, RoutedEventArgs e)
    {
        if (_host is null || string.IsNullOrEmpty(_torrentId)) return;
        _host.RecordOptIn(_torrentId); // AD-90-03: recorded opt-in, no auto-approval
        ApproveButton.Content = "Quarantine approved (opt-in recorded)";
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_host is null || string.IsNullOrEmpty(_torrentId)) return;
        _host.RequestRestore(_torrentId, QuarantineStatusText.Text == "none" ? "" : QuarantineStatusText.Text);
        QuarantineStatusText.Text = "restore requested";
    }
}
