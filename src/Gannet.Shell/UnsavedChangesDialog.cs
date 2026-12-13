using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

public enum UnsavedChangesChoice
{
    Save,
    DontSave,
    Cancel
}

public sealed class UnsavedChangesDialog : Window
{
    /// <summary>
    /// Authoritative user choice. Save and Don't save also set <see cref="Window.DialogResult"/>
    /// to <c>true</c> so modal callers see <c>true</c> for those choices and <c>false</c> for
    /// Cancel, Escape, or the window close button, while reading <see cref="Choice"/> directly.
    /// </summary>
    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    public UnsavedChangesDialog(string title, string question)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = ThemeBrush("GlassCanvasGradient");
        Foreground = ThemeBrush("TextPrimaryBrush");
        FontFamily = ThemeFont();
        FontSize = 13;
        AutomationProperties.SetName(this, "Unsaved changes");

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xF5, 0x9E, 0x0B)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var glyph = new TextBlock
        {
            Text = "⚠",
            FontSize = 18,
            Foreground = ThemeBrush("AmberBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        badge.Child = glyph;
        Grid.SetColumn(badge, 0);
        header.Children.Add(badge);

        var qText = new TextBlock
        {
            Text = question,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };
        Grid.SetColumn(qText, 1);
        header.Children.Add(qText);
        root.Children.Add(header);

        // Buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancel = MakeButton(Strings.GetOr("unsaved-keep-editing", "Keep editing"), "DialogSecondaryButtonStyle");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetName(cancel, "Keep editing");
        cancel.Click += (_, _) =>
        {
            Choice = UnsavedChangesChoice.Cancel;
            Close();
        };
        buttons.Children.Add(cancel);

        var dontSave = MakeButton(Strings.GetOr("unsaved-discard", "Discard"), "DialogSecondaryButtonStyle");
        dontSave.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetName(dontSave, "Discard");
        dontSave.Click += (_, _) =>
        {
            Choice = UnsavedChangesChoice.DontSave;
            DialogResult = true;
        };
        buttons.Children.Add(dontSave);

        var save = MakeButton(Strings.GetOr("save", "Save"), "PrimaryButtonStyle");
        save.IsDefault = true;
        AutomationProperties.SetName(save, "Save changes");
        save.Click += (_, _) =>
        {
            Choice = UnsavedChangesChoice.Save;
            DialogResult = true;
        };
        buttons.Children.Add(save);

        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);
        CodeDialogFrame.Apply(this, root);
    }

    private static Button MakeButton(string text, string styleKey)
    {
        var style = Application.Current?.TryFindResource(styleKey) as Style;
        var button = new Button
        {
            Content = text,
            MinWidth = 90,
            Style = style
        };
        if (style is null)
        {
            button.Height = 34;
            button.Padding = new Thickness(16, 0, 16, 0);
            button.Background = ThemeBrush("Surface2Brush");
            button.Foreground = ThemeBrush("TextPrimaryBrush");
            button.BorderBrush = ThemeBrush("ModalSecondaryBorderBrush");
            button.BorderThickness = new Thickness(1);
        }
        return button;
    }

    private static Brush ThemeBrush(string key) => ThemeManager.GetBrush(key);

    private static FontFamily ThemeFont() =>
        Application.Current?.TryFindResource("UiFontFamily") as FontFamily ?? new FontFamily("Segoe UI");
}
