using System;
using System.Windows;
using ReaDM.Core.Rules;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

public partial class RulesPanel : Window
{
    private readonly RulesPanelViewModel _vm;
    private readonly RulesService? _service;
    private readonly Action? _openCaps;

    public RulesPanel(RulesService? service = null, Action? openCaps = null)
    {
        InitializeComponent();
        _service = service;
        _openCaps = openCaps;
        _vm = new RulesPanelViewModel(service?.Store.Load());
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        RuleGrid.ItemsSource = _vm.Rows;
        SafetyText.Text = _vm.SafetyBanner;
        ToggleMasterButton.Content = _vm.MasterEnabled ? "Disable rules" : "Enable rules";
        DryRunCheck.IsChecked = _vm.DryRun;
        HelpText.Text = "Rules are authored by editing the ruleset store file (no in-app editor in this slice). "
                      + "Rules never delete files. An absent or stale fact is Unknown (never a permission). "
                      + "Private-torrent and unknown-privacy rules require Ask-first.";
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        _service.SetEnabled(!_service.Enabled);
        _vm.SetMaster(_service.Enabled);
        Refresh();
    }

    private void OnDryRunChanged(object sender, RoutedEventArgs e)
    {
        _vm.SetDryRun(DryRunCheck.IsChecked == true);
    }

    private void OnEffective(object sender, RoutedEventArgs e) => _openCaps?.Invoke();
}
