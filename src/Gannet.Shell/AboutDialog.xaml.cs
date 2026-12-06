using System.Windows;

namespace Gannet.Shell;

// Frameless Obsidian About modal. Replaces the OS MessageBox so the app keeps
// one palette and one type scale even for the smallest informational surface.
// Update checks route to the signed Updates page (FF-0012); nothing is
// downloaded or checked from this dialog.
public partial class AboutDialog : Window
{
    public event Action? OpenUpdatesRequested;

    public AboutDialog(AppSettings settings)
    {
        InitializeComponent();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        VersionText.Text = "v" + version;
        UpdateStatusText.Text = Strings.GetOr("upd-about-hint",
            "Press Check updates to open the signed Updates page. Nothing is downloaded until you ask.");
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOk(object sender, RoutedEventArgs e) => Close();

    private void OnViewChangelog(object sender, RoutedEventArgs e)
    {
        new ChangelogDigest { Owner = this }.ShowDialog();
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        OpenUpdatesRequested?.Invoke();
        Close();
    }

    internal void SimulateCheckUpdatesClick() => OnCheckUpdates(this, new RoutedEventArgs());
}
