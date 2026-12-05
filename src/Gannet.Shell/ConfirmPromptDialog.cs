using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

internal sealed class ConfirmPromptDialog : Window
{
    private readonly CheckBox? _checkBox;

    public bool IsChecked => _checkBox?.IsChecked == true;

    public ConfirmPromptDialog(
        string title,
        string question,
        string? detailText = null,
        string confirmText = "OK",
        string? cancelText = "Cancel",
        string? checkBoxText = null,
        bool isDestructive = false,
        string icon = "warning")
    {
        Title = title;
        Width = 500;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = ThemeBrush("GlassCanvasGradient");
        Foreground = ThemeBrush("TextPrimaryBrush");
        FontFamily = ThemeFont();
        FontSize = 13;

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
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
            Background = isDestructive
                ? new SolidColorBrush(Color.FromArgb(0x2E, 0xEF, 0x44, 0x44))
                : new SolidColorBrush(Color.FromArgb(0x2E, 0xF5, 0x9E, 0x0B)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var glyph = new TextBlock
        {
            Text = isDestructive ? "⚠" : (icon == "info" ? "ℹ" : "⚠"),
            FontSize = 18,
            Foreground = isDestructive ? ThemeBrush("DangerBrush") : ThemeBrush("AmberBrush"),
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

        // Detail
        if (!string.IsNullOrWhiteSpace(detailText))
        {
            var detail = new Border
            {
                Background = ThemeBrush("InputBrush"),
                BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 14, 0, 0)
            };
            detail.Child = new TextBlock
            {
                Text = detailText,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrush("TextSecondaryBrush")
            };
            Grid.SetRow(detail, 1);
            root.Children.Add(detail);
        }

        // Optional CheckBox
        if (!string.IsNullOrWhiteSpace(checkBoxText))
        {
            _checkBox = new CheckBox
            {
                Content = checkBoxText,
                Foreground = ThemeBrush("TextPrimaryBrush"),
                Margin = new Thickness(4, 14, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(_checkBox, 2);
            root.Children.Add(_checkBox);
        }

        // Buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        if (!string.IsNullOrWhiteSpace(cancelText))
        {
            var no = MakeButton(cancelText, "GhostButtonStyle");
            no.IsCancel = true;
            no.Foreground = ThemeBrush("TextPrimaryBrush");
            no.Margin = new Thickness(0, 0, 10, 0);
            buttons.Children.Add(no);
        }

        var yes = MakeButton(confirmText, isDestructive ? "DangerButtonStyle" : "PrimaryButtonStyle");
        yes.IsDefault = true;
        if (string.IsNullOrWhiteSpace(cancelText))
        {
            yes.IsCancel = true;
        }
        yes.Click += (_, _) => { DialogResult = true; };
        buttons.Children.Add(yes);

        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);
        Content = root;
    }

    private static Button MakeButton(string text, string styleKey)
    {
        var style = Application.Current?.TryFindResource(styleKey) as Style;
        var button = new Button
        {
            Content = text,
            MinWidth = 90,
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            Style = style
        };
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
