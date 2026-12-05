using System;
using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.74 (R6): per-torrent override panel. No global surface and no bulk
// apply. Engine apply/read-back uses the documented verification seam in
// OverrideService; production per-GID wiring lands with F7 Live Settings.
public partial class OverridePanelWindow : Window
{
    private readonly OverridePanelViewModel _vm;

    public OverridePanelWindow(OverrideService service, string identityKey, string gid)
    {
        InitializeComponent();
        _vm = new OverridePanelViewModel(service, identityKey, gid);
        Grid.ItemsSource = _vm.Rows;
        StatusText.Text = "Identity: " + (_vm.IdentityKey.Length > 30 ? _vm.IdentityKey[..30] + "…" : _vm.IdentityKey);
    }

    private void OnSet(object sender, RoutedEventArgs e)
        => StatusText.Text = _vm.Set(OptionBox.Text.Trim(), ValueBox.Text.Trim());

    private void OnLock(object sender, RoutedEventArgs e)
        => StatusText.Text = _vm.Lock(OptionBox.Text.Trim());

    private void OnUnlock(object sender, RoutedEventArgs e)
        => StatusText.Text = _vm.Unlock(OptionBox.Text.Trim());

    private void OnApply(object sender, RoutedEventArgs e)
        => StatusText.Text = _vm.Apply(OptionBox.Text.Trim(), ValueBox.Text.Trim(),
            ActiveCheck.IsChecked == true, isPrivate: false);

    private void OnDriftPoll(object sender, RoutedEventArgs e) => StatusText.Text = _vm.RunDriftPoll();

    private void OnRefresh(object sender, RoutedEventArgs e) { _vm.Refresh(); StatusText.Text = "Refreshed."; }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
