using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Gannet.Shell;

public partial class BatchWizardDialog : Window
{
    private static readonly Regex UrlShape = new(@"^(?:(?:https?|ftp)://[^\s]+)$", RegexOptions.IgnoreCase);
    private string[] _committed = Array.Empty<string>();
    private DispatcherTimer? _smokeTimer;

    // Committed selection: every URL listed in the preview when Add all was
    // clicked (template expansion first, then manual/imported lines).
    public IReadOnlyList<string> BatchUrls => _committed;

    public BatchWizardDialog(string template = "", int from = 1, int to = 5, int pad = 0, bool smokeAutoCommit = false)
    {
        InitializeComponent();
        TemplateBox.Text = template;
        FromBox.Text = from.ToString();
        ToBox.Text = to.ToString();
        PadCheck.IsChecked = pad > 0;
        PadBox.Text = pad.ToString();
        PadBox.IsEnabled = pad > 0;
        RefreshPreview();
        TemplateBox.TextChanged += OnPreviewDirty;
        FromBox.TextChanged += OnPreviewDirty;
        ToBox.TextChanged += OnPreviewDirty;
        PadCheck.Checked += OnPreviewDirty;
        PadCheck.Unchecked += OnPreviewDirty;
        PadBox.TextChanged += OnPreviewDirty;
        if (smokeAutoCommit)
        {
            // Scripted walks need the same commit path as a click: let the
            // preview settle, then press Add all programmatically.
            _smokeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _smokeTimer.Tick += (_, _) =>
            {
                _smokeTimer?.Stop();
                CommitAndClose();
            };
            _smokeTimer.Start();
        }
    }

    private void OnPreviewDirty(object sender, EventArgs e)
    {
        PadBox.IsEnabled = PadCheck.IsChecked == true;
        RefreshPreview();
    }

    private void OnImportClipboard(object sender, RoutedEventArgs e)
    {
        var text = Clipboard.GetText();
        if (string.IsNullOrWhiteSpace(text))
        {
            ErrorLabel.Text = "Clipboard holds no text.";
            return;
        }
        AppendImportLines(text);
    }

    private void OnImportFile(object sender, RoutedEventArgs e)
    {
        var open = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Text files|*.txt;*.csv;*.lk;*.lst|All files|*.*",
            Title = "Import URL list"
        };
        if (open.ShowDialog(this) != true) return;
        try
        {
            var text = File.ReadAllText(open.FileName);
            if (string.IsNullOrWhiteSpace(text))
            {
                ErrorLabel.Text = "File holds no lines.";
                return;
            }
            AppendImportLines(text);
        }
        catch (Exception ex)
        {
            ErrorLabel.Text = $"Import failed: {ex.Message}";
        }
    }

    private void AppendImportLines(string text)
    {
        var fresh = text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0);
        var existing = ImportBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = fresh.Where(l => !existing.Contains(l)).ToList();
        if (added.Count == 0)
        {
            ErrorLabel.Text = "Nothing new to import.";
            return;
        }
        ImportBox.Text = ImportBox.Text.TrimEnd() is { Length: > 0 } prev ? prev + Environment.NewLine + string.Join(Environment.NewLine, added) : string.Join(Environment.NewLine, added);
        ErrorLabel.Text = string.Empty;
    }

    private List<string> ComputeUrls()
    {
        var urls = new List<string>();
        var template = TemplateBox.Text.Trim();
        if (template.Length > 0 && template.Contains('*') &&
            UrlShape.IsMatch(template.Replace('*', 'x')) &&
            int.TryParse(FromBox.Text, out var from) &&
            int.TryParse(ToBox.Text, out var to) &&
            from <= to && from >= 0 && to <= 9_999_999)
        {
            var pad = PadCheck.IsChecked == true
                ? Math.Clamp(int.TryParse(PadBox.Text, out var p) ? p : 0, 0, 7)
                : 0;
            for (var n = from; n <= to && urls.Count < 1000; n++)
            {
                urls.Add(template.Replace("*", n.ToString(new string('0', Math.Max(pad, 1)))));
            }
        }
        foreach (var line in ImportBox.Text
                     .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(l => l.Trim()))
        {
            if (UrlShape.IsMatch(line) && urls.Count < 1000) urls.Add(line);
        }
        return urls;
    }

    private void RefreshPreview()
    {
        var urls = ComputeUrls();
        PreviewList.ItemsSource = urls;
        CountLabel.Text = $"{urls.Count} downloads";
        ErrorLabel.Text = string.Empty;
        AddAllButton.IsEnabled = urls.Count > 0;
    }

    private void OnAddAll(object sender, RoutedEventArgs e)
    {
        CommitAndClose();
    }

    private void CommitAndClose()
    {
        var urls = ComputeUrls();
        if (urls.Count == 0)
        {
            ErrorLabel.Text = "Nothing to add: URL template with * (range) or valid http(s) lines.";
            return;
        }
        _committed = urls.ToArray();
        DialogResult = true;
    }
}
