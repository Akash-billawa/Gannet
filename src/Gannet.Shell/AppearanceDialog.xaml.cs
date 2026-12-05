using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

// Independent appearance dialog: task-table font family/size plus a dark or
// light color scheme for the named chrome surfaces. Commit() is the single
// mapping from the dialog fields into AppSettings (also driven headlessly by
// the smoke hook).
public partial class AppearanceDialog : Window
{
    public string Family => ((ComboBoxItem?)FamilyBox.SelectedItem)?.Content as string ?? "Segoe UI";

    public double Size => double.TryParse(SizeBox.Text, out var size) && size >= 8 && size <= 32
        ? size : 0;

    public string Theme => ((ComboBoxItem?)ThemeBox.SelectedItem)?.Content as string ?? "dark";

    private string? _settingsFontFamily;
    private double _settingsFontSize;
    private string? _settingsTheme;

    public AppearanceDialog(AppSettings settings)
    {
        InitializeComponent();
        _settingsFontFamily = settings.AppearanceFontFamily;
        _settingsFontSize = settings.AppearanceFontSize;
        _settingsTheme = settings.AppearanceTheme;
        TryPick(FamilyBox, settings.AppearanceFontFamily ?? "Segoe UI");
        SizeBox.Text = settings.AppearanceFontSize > 0 ? settings.AppearanceFontSize.ToString() : "12";
        TryPick(ThemeBox, settings.AppearanceTheme ?? "dark");

        FamilyBox.SelectionChanged += (_, _) => UpdatePreview();
        SizeBox.TextChanged += (_, _) => UpdatePreview();
        ThemeBox.SelectionChanged += (_, _) => UpdatePreview();

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (PreviewFilenameText is null || PreviewMetricsText is null) return;
        var familyName = Family;
        var fontSize = Size > 0 ? Size : 12;
        try
        {
            PreviewFilenameText.FontFamily = new FontFamily(familyName);
            PreviewFilenameText.FontSize = Math.Clamp(fontSize, 9, 20);
            PreviewMetricsText.Text = $"{familyName} · {fontSize:0.#} pt";
        }
        catch
        {
            // Fallback gracefully if font family is unrecognized
        }
    }

    private void OnPresetSize(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string val })
        {
            SizeBox.Text = val;
            UpdatePreview();
        }
    }

    private void OnResetDefaults(object sender, RoutedEventArgs e)
    {
        TryPick(FamilyBox, "Segoe UI");
        SizeBox.Text = "12";
        TryPick(ThemeBox, "Dark");
        UpdatePreview();
    }

    private static void TryPick(ComboBox box, string value)
    {
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem cb && string.Equals(cb.Content as string, value, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    // True when the dialog fields can be mapped into the settings instance.
    public bool Commit(AppSettings settings)
    {
        if (Size < 0) return false;
        settings.AppearanceFontFamily = Family;
        settings.AppearanceFontSize = Size;
        settings.AppearanceTheme = Theme;
        return true;
    }

    // Smoke path: seed the fields as if the user picked them, then run the
    // same Commit the OK handler uses.
    internal void SmokeFill(string family, double size, string theme)
    {
        TryPick(FamilyBox, family);
        SizeBox.Text = size.ToString();
        TryPick(ThemeBox, theme);
        UpdatePreview();
    }

    internal string DebugView()
        => $"sel={(FamilyBox.SelectedItem as ComboBoxItem)?.Content}|{Family}|{Size}|{Theme}";

    private void OnOk(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
