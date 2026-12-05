using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

public partial class ToolbarCustomizationDialog : Window
{
    public static readonly string[] DefaultItems =
        { "resume", "stop", "clear-completed", "grabber", "import", "export", "appearance", "settings" };

    public ToolbarCustomizationDialog(AppSettings settings, Gannet.Core.Ui.DownloadUiMode mode = Gannet.Core.Ui.DownloadUiMode.Normal)
    {
        InitializeComponent();
        // The Grabber button is a normal-download surface. Its checkbox stays
        // editable so the saved layout is preserved, but the dialog says why it
        // is not currently visible.
        if (mode == Gannet.Core.Ui.DownloadUiMode.Torrent)
            ItemGrabber.ToolTip = "Hidden while Torrent mode is active - the setting is kept for Normal and All modes.";
        var items = settings.ToolbarItems ?? new List<string>(DefaultItems);
        ItemResume.IsChecked = items.Contains("resume");
        ItemStop.IsChecked = items.Contains("stop");
        ItemClearCompleted.IsChecked = items.Contains("clear-completed");
        ItemGrabber.IsChecked = items.Contains("grabber");
        ItemImport.IsChecked = items.Contains("import");
        ItemExport.IsChecked = items.Contains("export");
        ItemAppearance.IsChecked = items.Contains("appearance");
        ItemSettings.IsChecked = items.Contains("settings");
        var style = settings.ToolbarStyle;
        switch (style)
        {
            case 0: StyleIcons.IsChecked = true; break;
            case 2: StyleLargeText.IsChecked = true; break;
            case 3: StyleLarge.IsChecked = true; break;
            default: StyleMedium.IsChecked = true; break;
        }
    }

    public bool Commit(AppSettings settings)
    {
        settings.ToolbarStyle =
            StyleIcons.IsChecked == true ? 0
            : StyleMedium.IsChecked == true ? 1
            : StyleLargeText.IsChecked == true ? 2
            : StyleLarge.IsChecked == true ? 3
            : 1;
        settings.ToolbarItems = new List<string>();
        if (ItemResume.IsChecked == true) settings.ToolbarItems.Add("resume");
        if (ItemStop.IsChecked == true) settings.ToolbarItems.Add("stop");
        if (ItemClearCompleted.IsChecked == true) settings.ToolbarItems.Add("clear-completed");
        if (ItemGrabber.IsChecked == true) settings.ToolbarItems.Add("grabber");
        if (ItemImport.IsChecked == true) settings.ToolbarItems.Add("import");
        if (ItemExport.IsChecked == true) settings.ToolbarItems.Add("export");
        if (ItemAppearance.IsChecked == true) settings.ToolbarItems.Add("appearance");
        if (ItemSettings.IsChecked == true) settings.ToolbarItems.Add("settings");
        return true;
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        StyleMedium.IsChecked = true;
        ItemResume.IsChecked = true;
        ItemStop.IsChecked = true;
        ItemClearCompleted.IsChecked = true;
        ItemGrabber.IsChecked = true;
        ItemImport.IsChecked = true;
        ItemExport.IsChecked = true;
        ItemAppearance.IsChecked = true;
        ItemSettings.IsChecked = true;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
