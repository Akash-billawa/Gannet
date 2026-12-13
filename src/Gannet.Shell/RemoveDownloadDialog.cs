using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

/// <summary>
/// Small confirmation dialog shown when clicking the row trash action.
/// Defaults to keeping the downloaded file on disk unless the user opts in.
/// </summary>
internal sealed class RemoveDownloadDialog : Window
{
    private readonly CheckBox _deleteBox;
    private readonly CheckBox? _torrentStateBox;

    public RemoveDownloadDialog(string fileName, int count, bool includeTorrentOptions = false, bool deleteFromDiskDefault = false)
    {
        Title = count > 1 ? "Remove downloads" : "Remove download";
        AutomationProperties.SetAutomationId(this, "RemoveDownloadDialog");
        AutomationProperties.SetName(this, "Remove download");

        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var canvasBrush = ThemeManager.GetBrush("ModalCanvasBrush");
        Background = ReferenceEquals(canvasBrush, Brushes.Gray)
            ? new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1A))
            : canvasBrush;
        Foreground = ThemeManager.GetBrush("TextPrimaryBrush");

        SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(this, ThemeManager.CurrentTheme);

        var prompt = new TextBlock
        {
            Text = count == 1
                ? $"Remove {fileName} from the list?"
                : $"Remove {count} downloads from the list?",
            TextWrapping = TextWrapping.Wrap
        };

        _deleteBox = new CheckBox
        {
            Content = deleteFromDiskDefault ? "Also delete the file from disk" : "Delete file from disk",
            IsChecked = deleteFromDiskDefault,
            Margin = new Thickness(0, 12, 0, 0)
        };
        AutomationProperties.SetAutomationId(_deleteBox, "RemoveDownload_DeleteFromDisk");
        AutomationProperties.SetName(_deleteBox, deleteFromDiskDefault ? "Also delete the file from disk" : "Delete file from disk");

        if (includeTorrentOptions)
        {
            _torrentStateBox = new CheckBox
            {
                Content = "Delete .torrent & resume state",
                IsChecked = false,
                Margin = new Thickness(0, 8, 0, 0)
            };
            AutomationProperties.SetAutomationId(_torrentStateBox, "RemoveDownload_TorrentState");
            AutomationProperties.SetName(_torrentStateBox, "Delete .torrent & resume state");
        }

        var cancelButton = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            MinWidth = 84,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetAutomationId(cancelButton, "RemoveDownload_Cancel");
        AutomationProperties.SetName(cancelButton, "Cancel");
        DialogButtonStyles.TryApply(this, cancelButton, "DialogSecondaryButtonStyle");

        var removeButton = new Button
        {
            Content = "Remove",
            MinWidth = 84,
            Padding = new Thickness(14, 6, 14, 6)
        };
        AutomationProperties.SetAutomationId(removeButton, "RemoveDownload_Remove");
        AutomationProperties.SetName(removeButton, "Remove");
        DialogButtonStyles.TryApply(this, removeButton, "DialogPrimaryButtonStyle");
        removeButton.Click += (_, _) => { DialogResult = true; };

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttonRow.Children.Add(cancelButton);
        buttonRow.Children.Add(removeButton);

        var root = new StackPanel
        {
            Margin = new Thickness(20)
        };
        root.Children.Add(prompt);
        root.Children.Add(_deleteBox);
        if (_torrentStateBox is not null)
        {
            root.Children.Add(_torrentStateBox);
        }
        root.Children.Add(buttonRow);

        CodeDialogFrame.Apply(this, root);
    }

    public bool DeleteFromDisk => _deleteBox.IsChecked == true;

    public bool DeleteTorrentState => _torrentStateBox?.IsChecked == true;

    public Gannet.Core.Engine.RowDeleteCleanupMode CleanupMode =>
        DeleteFromDisk
            ? Gannet.Core.Engine.RowDeleteCleanupMode.PayloadAndControlFile
            : (DeleteTorrentState
                ? Gannet.Core.Engine.RowDeleteCleanupMode.ControlFileOnly
                : Gannet.Core.Engine.RowDeleteCleanupMode.NeitherKeepAllFiles);
}
