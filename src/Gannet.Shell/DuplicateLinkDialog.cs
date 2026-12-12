using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

internal sealed class DuplicateLinkDialog : Window
{
    public DuplicateLinkAction Action { get; private set; } = DuplicateLinkAction.Skip;

    public DuplicateLinkDialog(DownloadRow duplicate)
    {
        Title = "Duplicate download link";
        Width = 480;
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

        var title = new TextBlock
        {
            Text = "This link is already in the download list.",
            FontSize = 17,
            FontFamily = Application.Current?.TryFindResource("UiDisplayFontFamily") as FontFamily ?? ThemeFont(),
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("TextPrimaryBrush")
        };
        root.Children.Add(title);

        var detail = new Border
        {
            Background = ThemeBrush("InputBrush"),
            BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 12, 0, 0)
        };
        var detailText = new StackPanel();
        detailText.Children.Add(new TextBlock
        {
            Text = duplicate.FileNameText,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("TextPrimaryBrush")
        });
        detailText.Children.Add(new TextBlock
        {
            Text = duplicate.Url,
            Foreground = ThemeBrush("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        detail.Child = detailText;
        Grid.SetRow(detail, 1);
        root.Children.Add(detail);

        var prompt = new TextBlock
        {
            Text = "What should Gannet do with the new link?",
            Foreground = ThemeBrush("TextPrimaryBrush"),
            Margin = new Thickness(0, 14, 0, 0)
        };
        Grid.SetRow(prompt, 2);
        root.Children.Add(prompt);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var cancel = MakeButton("Cancel", DuplicateLinkAction.Skip, primary: false);
        cancel.IsCancel = true;
        // An IsCancel button is closed by WPF itself with DialogResult=false;
        // setting DialogResult again after WPF closed the dialog throws
        // InvalidOperationException (crashed the shell on every Cancel click).
        cancel.Click += (_, _) => Action = DuplicateLinkAction.Skip;
        buttons.Children.Add(cancel);
        buttons.Children.Add(MakeButton("Skip", DuplicateLinkAction.Skip, primary: false));
        buttons.Children.Add(MakeButton("Rename", DuplicateLinkAction.Rename, primary: false));
        buttons.Children.Add(MakeButton("Overwrite", DuplicateLinkAction.Overwrite, primary: true));
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        CodeDialogFrame.Apply(this, root);
    }

    private Button MakeButton(string text, DuplicateLinkAction action, bool primary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 96,
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Background = primary ? ThemeBrush("PrimaryCtaBrush") : ThemeBrush("Surface2Brush"),
            Foreground = primary ? ThemeBrush("PrimaryCtaTextBrush") : ThemeBrush("TextPrimaryBrush"),
            BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
            BorderThickness = new Thickness(1),
            IsDefault = primary
        };
        button.Click += (_, _) =>
        {
            Action = action;
            DialogResult = true;
        };
        return button;
    }

    private static Brush ThemeBrush(string key) => ThemeManager.GetBrush(key);

    private static FontFamily ThemeFont() =>
        Application.Current?.TryFindResource("UiFontFamily") as FontFamily ?? new FontFamily("Segoe UI");
}
