using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReaDM.Shell;

// Themed destructive-confirmation dialog (replaces the raw MessageBox for
// "Delete file from disk"). Follows the app's dialog language: dark modal
// canvas, amber warning tile, detail card, and a destructive crimson Yes
// beside a safe No. Enter and Escape both answer No - a destructive action
// must never be the keyboard default.
internal sealed class ConfirmDeleteDialog : Window
{
    public ConfirmDeleteDialog(int taskCount)
    {
        Title = "Delete file from disk";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = ThemeBrush("ModalCanvasBrush");
        Foreground = ThemeBrush("TextPrimaryBrush");
        FontFamily = ThemeFont();
        FontSize = 13;

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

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
        var warning = new Path
        {
            Data = Geometry.Parse(
                "M 12,2 L 22,19 H 2 Z M 12,9 V 14 M 12,15.6 V 16.4"),
            Stroke = ThemeBrush("AmberBrush"),
            StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        badge.Child = warning;
        Grid.SetColumn(badge, 0);
        header.Children.Add(badge);

        var question = new TextBlock
        {
            Text = $"Delete the downloaded data for {taskCount} task(s) and remove them from the list?",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };
        Grid.SetColumn(question, 1);
        header.Children.Add(question);
        root.Children.Add(header);

        var detail = new Border
        {
            Background = ThemeBrush("InputBrush"),
            BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 14, 0, 0)
        };
        detail.Child = new TextBlock
        {
            Text = "This permanently deletes the file (or partial file) from disk and cannot be undone.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush("TextSecondaryBrush")
        };
        Grid.SetRow(detail, 1);
        root.Children.Add(detail);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var no = MakeButton("No", "GhostButtonStyle");
        no.IsCancel = true;
        no.IsDefault = true;
        no.Foreground = ThemeBrush("TextPrimaryBrush");
        no.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(no);

        // Crimson destructive action uses the shared DangerButtonStyle so the
        // rounded geometry and hover treatment match the rest of the app.
        var yes = MakeButton("Yes", "DangerButtonStyle");
        yes.Margin = new Thickness(4, 0, 0, 0);
        yes.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(yes);

        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);
        Content = root;
    }

    private static Button MakeButton(string text, string styleKey)
    {
        var style = Application.Current?.TryFindResource(styleKey) as Style;
        var button = new Button
        {
            Content = text,
            MinWidth = 88,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            Style = style
        };
        // The bare-host smoke harness may not have the theme dictionary; keep
        // a usable fallback rather than rendering an unstyled transparent box.
        if (style is null)
        {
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
