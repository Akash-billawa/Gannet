using System;
using System.Linq;
using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.77 (R7): queue view. No auto-fix; every reorder pins.
public partial class QueueView : Window
{
    private readonly QueueViewModel _vm;
    private readonly Gannet.Core.Caps.CapResolver? _caps;

    public QueueView(QueueService service, Gannet.Core.Caps.CapResolver? caps = null)
    {
        InitializeComponent();
        _caps = caps;
        _vm = new QueueViewModel(service);
        Grid.ItemsSource = _vm.Rows;
        SlotBar.Text = _vm.SlotBar;
        StatusText.Text = _vm.Status;
    }

    // TASK 0.81 (DP-81-10): adaptive chip opens the effective-cap popover.
    private void OnShowEffective(object sender, RoutedEventArgs e)
    {
        if (_caps is null) { StatusText.Text = "Cap resolver unavailable."; return; }
        var popover = new EffectiveCapsPopover(_caps.GetEffectiveCaps(), _caps.GetContributions()) { Owner = this };
        popover.Show();
    }

    private string SelectedId => (Grid.SelectedItem as QueueRowViewModel)?.ReaadmId ?? string.Empty;
    private int SelectedPos => (Grid.SelectedItem as QueueRowViewModel)?.Position ?? 0;

    private void OnPin(object sender, RoutedEventArgs e) => StatusText.Text = _vm.Pin(SelectedId);
    private void OnUnpin(object sender, RoutedEventArgs e) => StatusText.Text = _vm.Unpin(SelectedId);
    private void OnUp(object sender, RoutedEventArgs e) => StatusText.Text = _vm.Reorder(SelectedId, Math.Max(0, SelectedPos - 1));
    private void OnDown(object sender, RoutedEventArgs e) => StatusText.Text = _vm.Reorder(SelectedId, SelectedPos + 1);
    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _vm.Refresh(); SlotBar.Text = _vm.SlotBar; StatusText.Text = _vm.Status;
    }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
