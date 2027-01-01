using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using Gannet.Core.Processes;

namespace Gannet.Shell;

// Modeless completion summary: shows the finished task's destination and
// transfer figures and offers the two reference actions (open, open folder).
public partial class DownloadCompleteDialog : Window
{
    private readonly DownloadRow _row;
    private readonly AppSettings? _settings;

    public DownloadCompleteDialog(DownloadRow row, AppSettings? settings = null)
    {
        InitializeComponent();
        _row = row;
        _settings = settings;
        FileText.Text = row.FileNameText;
        FileText.ToolTip = row.FileNameText;
        PathValue.Text = row.TargetPath;
        CategoryValue.Text = row.Category;
        SizeValue.Text = row.SizeText;
        AverageValue.Text = row.AverageSpeedText;
        TimeValue.Text = row.ElapsedText;
        ResolveExistingTargetPath();
        OpenButton.IsEnabled = true;
        if (_settings is not null)
        {
            DontShowAgainCheck.IsChecked = !_settings.ShowDownloadCompleteDialog;
        }
    }

    private static string CleanStem(string nameWithoutExt)
    {
        var stem = nameWithoutExt;
        while (Regex.IsMatch(stem, @"\s*\(\d+\)$"))
        {
            stem = Regex.Replace(stem, @"\s*\(\d+\)$", "").TrimEnd();
        }
        return stem;
    }

    private string ResolveExistingTargetPath()
    {
        if (File.Exists(_row.TargetPath)) return _row.TargetPath;

        var path = _row.TargetPath;
        var dir = Path.GetDirectoryName(path);
        var nameWithoutExt = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        var dirsToCheck = new List<string>();
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            dirsToCheck.Add(dir);
        if (!string.IsNullOrEmpty(_settings?.DefaultDirectory) && Directory.Exists(_settings.DefaultDirectory) && !dirsToCheck.Contains(_settings.DefaultDirectory, StringComparer.OrdinalIgnoreCase))
            dirsToCheck.Add(_settings.DefaultDirectory);

        var clean = CleanStem(nameWithoutExt);

        foreach (var d in dirsToCheck)
        {
            // 1. Direct candidate without (N)
            var directCandidate = Path.Combine(d, clean + ext);
            if (File.Exists(directCandidate))
            {
                _row.TargetPath = directCandidate;
                PathValue.Text = directCandidate;
                FileText.Text = Path.GetFileName(directCandidate);
                return directCandidate;
            }

            // 2. Any collision suffix matching candidate
            try
            {
                var pattern = $"{clean}*{ext}";
                var matching = Directory.GetFiles(d, pattern);
                if (matching.Length > 0)
                {
                    var latest = matching.Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).First();
                    _row.TargetPath = latest.FullName;
                    PathValue.Text = latest.FullName;
                    FileText.Text = latest.Name;
                    return latest.FullName;
                }
            }
            catch { }
        }

        return _row.TargetPath;
    }

    private void OnDontShowAgainClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null) return;
        _settings.ShowDownloadCompleteDialog = DontShowAgainCheck.IsChecked != true;
        _settings.Save();
    }

    internal string ShownFile => FileText.Text;
    internal string ShownAverage => AverageValue.Text;
    internal string ShownTime => TimeValue.Text;
    internal bool CanOpen => OpenButton.IsEnabled;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = ResolveExistingTargetPath();
            // WP-M4 / REQ-UX-107: explicit confirmation before launching any
            // downloaded executable; Cancel is the safe default.
            if (Services.CompletionSafetyGuard.RequiresExecutableWarning(path))
            {
                var confirm = MessageBox.Show(this,
                    Services.CompletionSafetyGuard.ExecutableWarning,
                    "Open this file?", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (confirm != MessageBoxResult.Yes) return;
            }
            if (!File.Exists(path))
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(dir) { UseShellExecute = true }, dir));
                    Close();
                    return;
                }
                StatusText.Text = "Could not locate the downloaded file.";
                StatusText.Visibility = Visibility.Visible;
                return;
            }
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(path) { UseShellExecute = true }, Path.GetDirectoryName(path)));
            Close();
        }
        catch
        {
            try
            {
                var path = ResolveExistingTargetPath();
                if (File.Exists(path))
                {
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }, Path.GetDirectoryName(path)));
                    Close();
                    return;
                }
            }
            catch { }

            StatusText.Text = "Could not open the file.";
            StatusText.Visibility = Visibility.Visible;
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = ResolveExistingTargetPath();
            if (File.Exists(path))
            {
                Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }, Path.GetDirectoryName(path)));
            }
            else
            {
                var dir = Path.GetDirectoryName(path) ?? "";
                if (Directory.Exists(dir))
                {
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(dir) { UseShellExecute = true }, dir));
                }
                else if (!string.IsNullOrEmpty(_settings?.DefaultDirectory) && Directory.Exists(_settings.DefaultDirectory))
                {
                    Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(_settings.DefaultDirectory) { UseShellExecute = true }, _settings.DefaultDirectory));
                }
            }
        }
        catch
        {
            StatusText.Text = "Could not open the containing folder.";
            StatusText.Visibility = Visibility.Visible;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
