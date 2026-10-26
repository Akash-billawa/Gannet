using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReaDM.Shell;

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
        Background = Brush("#161b22");
        Foreground = Brush("#e6edf3");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "This link is already in the download list.",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#e6edf3")
        };
        root.Children.Add(title);

        var detail = new Border
        {
            Background = Brush("#0d1117"),
            BorderBrush = Brush("#30363d"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 12, 0, 0)
        };
        var detailText = new StackPanel();
        detailText.Children.Add(new TextBlock
        {
            Text = duplicate.FileNameText,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#e6edf3")
        });
        detailText.Children.Add(new TextBlock
        {
            Text = duplicate.Url,
            Foreground = Brush("#8b949e"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        detail.Child = detailText;
        Grid.SetRow(detail, 1);
        root.Children.Add(detail);

        var prompt = new TextBlock
        {
            Text = "What should ReaDM do with the new link?",
            Foreground = Brush("#c9d1d9"),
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
        buttons.Children.Add(MakeButton("Overwrite", DuplicateLinkAction.Overwrite, primary: true));
        buttons.Children.Add(MakeButton("Rename", DuplicateLinkAction.Rename, primary: false));
        buttons.Children.Add(MakeButton("Skip", DuplicateLinkAction.Skip, primary: false));
        var cancel = MakeButton("Cancel", DuplicateLinkAction.Skip, primary: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        Content = root;
    }

    private Button MakeButton(string text, DuplicateLinkAction action, bool primary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 88,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(8, 0, 0, 0),
            Background = Brush(primary ? "#1f6feb" : "#21262d"),
            Foreground = Brush("#e6edf3"),
            BorderBrush = Brush("#30363d"),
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

    private static SolidColorBrush Brush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
