using System;
using System.Linq;
using System.Windows;
using Gannet.Core.Rules;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class RulesPanel : Window
{
    private readonly RulesPanelViewModel _vm;
    private readonly RulesService? _service;
    private readonly Action? _openCaps;
    private bool _isRefreshing;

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
        _isRefreshing = true;
        try
        {
            RuleGrid.ItemsSource = null;
            RuleGrid.ItemsSource = _vm.Rows;
            SafetyText.Text = _vm.SafetyBanner;
            ToggleMasterButton.Content = _vm.MasterEnabled ? "Disable rules" : "Enable rules";
            DryRunCheck.IsChecked = _vm.DryRun;
            HelpText.Text = "Rules evaluate over an immutable snapshot and route actions through the Gate or C1. "
                          + "Rules never delete files. An absent or stale fact is Unknown (never a permission). "
                          + "Private-torrent and unknown-privacy rules require Ask-first.";
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        ValidationText.Text = "";
        var editor = new RuleEditorWindow(_service.Store);
        if (IsVisible) editor.Owner = this;
        if (editor.ShowDialog() != true) return;
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnEditRule(object sender, RoutedEventArgs e)
    {
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        if (RuleGrid.SelectedItem is not RuleRow row)
        {
            ValidationText.Text = "Select a rule first.";
            return;
        }
        var existing = _vm.FindById(row.Id);
        if (existing is null)
        {
            ValidationText.Text = "Selected rule was not found.";
            return;
        }
        ValidationText.Text = "";
        var editor = new RuleEditorWindow(_service.Store, existing);
        if (IsVisible) editor.Owner = this;
        if (editor.ShowDialog() != true) return;
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnDeleteRule(object sender, RoutedEventArgs e)
    {
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        if (RuleGrid.SelectedItem is not RuleRow row)
        {
            ValidationText.Text = "Select a rule first.";
            return;
        }
        var doc = _service.Store.Load();
        var remaining = doc.Rules.Where(r => !string.Equals(r.Id, row.Id, StringComparison.Ordinal)).ToList();
        if (remaining.Count == doc.Rules.Count)
        {
            ValidationText.Text = "Selected rule was not found.";
            return;
        }
        var updated = doc with { Rules = remaining };
        if (!_service.Store.TrySave(updated))
        {
            ValidationText.Text = "Could not delete rule.";
            return;
        }
        ValidationText.Text = "";
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnRuleEnabledToggled(object sender, RoutedEventArgs e)
    {
        if (_isRefreshing) return;
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        if (sender is not FrameworkElement fe || fe.DataContext is not RuleRow row) return;

        var doc = _service.Store.Load();
        var list = doc.Rules.ToList();
        var idx = list.FindIndex(r => string.Equals(r.Id, row.Id, StringComparison.Ordinal));
        if (idx < 0)
        {
            ValidationText.Text = "Selected rule was not found.";
            return;
        }
        list[idx] = list[idx] with { Enabled = !row.Enabled };
        var updated = doc with { Rules = list };
        if (!_service.Store.TrySave(updated))
        {
            ValidationText.Text = "Could not save rule change.";
            Refresh();
            return;
        }
        ValidationText.Text = "";
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_service is null) { ValidationText.Text = "Rules service unavailable."; return; }
        var nextMaster = !_vm.MasterEnabled;
        if (!_service.SetMasterEnabled(nextMaster))
        {
            ValidationText.Text = "Could not save master toggle.";
            return;
        }
        _service.SetEnabled(nextMaster);
        ValidationText.Text = "";
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnDryRunChanged(object sender, RoutedEventArgs e)
    {
        if (_isRefreshing) return;
        var dryRun = DryRunCheck.IsChecked == true;
        if (_service is null)
        {
            _vm.SetDryRun(dryRun);
            return;
        }
        if (!_service.SetDryRun(dryRun))
        {
            ValidationText.Text = "Could not save dry-run toggle.";
            Refresh();
            return;
        }
        ValidationText.Text = "";
        _vm.Reload(_service.Store.Load());
        Refresh();
    }

    private void OnEffective(object sender, RoutedEventArgs e) => _openCaps?.Invoke();

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
