using System.Windows;

namespace Gannet.Shell;

// Export scope chooser for "Export URL list...": All / Selected / Queued.
// The selection feeds MainWindow.RunExport, which writes one URL per line.
public partial class ExportScopeDialog : Window
{
    public ExportScopeDialog()
    {
        InitializeComponent();
    }

    public string Scope =>
        QueuedRadio.IsChecked == true ? "queued"
        : SelectedRadio.IsChecked == true ? "selected"
        : "all";

    private void OnOk(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
