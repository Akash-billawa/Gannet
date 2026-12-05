using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.75 (R3): Linter findings panel. No auto-fix control by design.
public partial class LinterPanelWindow : Window
{
    private readonly LinterPanelViewModel _vm;

    public LinterPanelWindow(LinterService service)
    {
        InitializeComponent();
        _vm = new LinterPanelViewModel(service);
        Grid.ItemsSource = _vm.Findings;
        _vm.Run();
        BadgeText.Text = _vm.Badge;
        StatusText.Text = _vm.Status;
    }

    private void OnRun(object sender, RoutedEventArgs e)
    {
        _vm.Run();
        BadgeText.Text = _vm.Badge;
        StatusText.Text = _vm.Status;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
