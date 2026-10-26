using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ReaDM.Shell;

// Modeless completion summary: shows the finished task's destination and
// transfer figures and offers the two reference actions (open, open folder).
public partial class DownloadCompleteDialog : Window
{
    private readonly DownloadRow _row;

    public DownloadCompleteDialog(DownloadRow row)
    {
        InitializeComponent();
        _row = row;
        FileText.Text = row.FileNameText;
        FileText.ToolTip = row.FileNameText;
        PathValue.Text = row.TargetPath;
        CategoryValue.Text = row.Category;
        SizeValue.Text = row.SizeText;
        AverageValue.Text = row.AverageSpeedText;
        TimeValue.Text = row.ElapsedText;
        OpenButton.IsEnabled = File.Exists(row.TargetPath);
    }

    internal string ShownFile => FileText.Text;
    internal string ShownAverage => AverageValue.Text;
    internal string ShownTime => TimeValue.Text;
    internal bool CanOpen => OpenButton.IsEnabled;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(_row.TargetPath)) return;
            Process.Start(new ProcessStartInfo(_row.TargetPath) { UseShellExecute = true });
        }
        catch
        {
            StatusText.Text = "Could not open the file.";
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _row.TargetPath;
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                var dir = Path.GetDirectoryName(path) ?? "";
                if (Directory.Exists(dir))
                {
                    Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
                }
            }
        }
        catch
        {
            StatusText.Text = "Could not open the containing folder.";
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
