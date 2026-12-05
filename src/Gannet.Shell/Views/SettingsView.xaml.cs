using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class SettingsView : Window
{
    private readonly SettingsViewModel _vm;
    private readonly SettingsService _service;

    public SettingsView(SettingsService service)
    {
        InitializeComponent();
        _service = service;
        _vm = new SettingsViewModel(service);
        DataContext = _vm;
        Grid.ItemsSource = _vm.Options;
        _vm.Load();
        StatusText.Text = _vm.Status;
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _vm.Load();
        StatusText.Text = _vm.Status;
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ViewModels.SettingOptionRow row)
        {
            StatusText.Text = "Select an option row first.";
            return;
        }
        StatusText.Text = _vm.ApplyLive(row.Option, row.EditValue);
        Grid.Items.Refresh();
    }

    // TASK 0.81 (DP-81-15): open the read-only effective-cap popover.
    private void OnShowEffective(object sender, RoutedEventArgs e)
    {
        var popover = new EffectiveCapsPopover(_service.CapsResolver.GetEffectiveCaps(),
            _service.CapsResolver.GetContributions()) { Owner = this };
        popover.Show();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
