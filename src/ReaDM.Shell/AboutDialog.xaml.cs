using System.Windows;

namespace ReaDM.Shell;

// Frameless Obsidian About modal. Replaces the OS MessageBox so the app keeps
// one palette and one type scale even for the smallest informational surface.
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        VersionText.Text = "v" + version;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOk(object sender, RoutedEventArgs e) => Close();
}
