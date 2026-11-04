using System.IO;
using System.Windows;

namespace ReaDM.Shell;

// Read-only view of the bundled CHANGELOG.md. The file ships next to the
// executable (see ReaDM.Shell.csproj content include), so release history is
// readable offline and without contacting anything. A missing or empty file
// is stated explicitly instead of showing an empty box.
public partial class ChangelogDigest : Window
{
    // The changelog ships as text; the cap only guards a pathological
    // (corrupt-install) file from being slurped into the UI unbounded.
    private const long MaxChangelogBytes = 1 << 20; // 1 MiB

    public ChangelogDigest()
    {
        InitializeComponent();
        var (text, available) = ReadBundled();
        if (available)
        {
            NotesBox.Text = text;
        }
        else
        {
            NotesBox.Text = "The changelog is not available in this installation.";
            NotesBox.Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush");
        }
    }

    private static (string Text, bool Available) ReadBundled()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
            if (!File.Exists(path)) return (string.Empty, false);
            var length = new FileInfo(path).Length;
            if (length == 0 || length > MaxChangelogBytes) return (string.Empty, false);
            return (File.ReadAllText(path), true);
        }
        catch
        {
            // A missing changelog is a graceful empty state, never a crash.
            return (string.Empty, false);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
