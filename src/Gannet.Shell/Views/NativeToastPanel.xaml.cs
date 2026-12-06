using System.Windows;
using Gannet.Core.NativeToast;

namespace Gannet.Shell.Views;

// TASK 0.99 (F29) — opt-in UI over the shipped setting. No action on load beyond
// displaying the persisted state; toggling publishes user intent to the host.
public partial class NativeToastPanel : Window
{
    private readonly NativeToastHost _host;

    public NativeToastPanel(NativeToastHost host)
    {
        InitializeComponent();
        _host = host;
        NativeToastEnableToggle.IsChecked = _host.Config.EnableNativeWindowsToasts;
        NativeToastHonestLimits.Text = NativeToastFacts.HonestLimitsDisclosure;
    }

    private void OnEnableChanged(object sender, RoutedEventArgs e)
        => _host.TrySave(_host.Config with { EnableNativeWindowsToasts = NativeToastEnableToggle.IsChecked == true });

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
