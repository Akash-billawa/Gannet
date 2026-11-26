using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReaDM.Shell;

// Editor for the "Don't start downloading automatically from the following
// addresses" list. A pattern is a URL fragment; '*' and '?' work as wildcards.
// The list is a working copy and only reaches settings.json after Settings OK.
internal sealed class AddressExceptionsDialog : Window
{
    private readonly List<string> _patterns;
    private readonly ListBox _list = new();
    private readonly TextBox _input = new();

    public List<string> Patterns => _patterns.ToList();

    public AddressExceptionsDialog(IEnumerable<string> patterns)
    {
        _patterns = patterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Title = "Excluded download addresses";
        Width = 640;
        Height = 430;
        MinWidth = 520;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = ThemeBrush("GlassCanvasGradient");
        Foreground = ThemeBrush("TextPrimaryBrush");
        FontFamily = ThemeFont();
        FontSize = 13;

        var root = new Grid { Margin = new Thickness(18, 16, 18, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hint = new TextBlock
        {
            Text = "URLs containing these fragments are left to the browser. Wildcards: * and ?",
            Foreground = ThemeBrush("TextSecondaryBrush"),
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(hint);

        var listBorder = new Border
        {
            Background = ThemeBrush("InputBrush"),
            BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(2)
        };
        _list.Background = Brushes.Transparent;
        _list.BorderThickness = new Thickness(0);
        _list.Foreground = ThemeBrush("TextPrimaryBrush");
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is string selected) _input.Text = selected;
        };
        listBorder.Child = _list;
        Grid.SetRow(listBorder, 1);
        root.Children.Add(listBorder);
        RefreshList();

        var editor = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        editor.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        editor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        editor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        editor.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _input.Background = ThemeBrush("InputBrush");
        _input.Foreground = ThemeBrush("TextPrimaryBrush");
        _input.BorderBrush = ThemeBrush("ModalSecondaryBorderBrush");
        _input.BorderThickness = new Thickness(1);
        _input.MinHeight = 34;
        _input.Padding = new Thickness(10, 6, 10, 6);
        _input.ToolTip = "Address pattern, for example https://example.com/private/*";
        editor.Children.Add(_input);

        var add = MakeButton("Add");
        add.Margin = new Thickness(8, 0, 0, 0);
        add.Click += (_, _) => AddCurrent();
        Grid.SetColumn(add, 1);
        editor.Children.Add(add);

        var update = MakeButton("Update");
        update.Margin = new Thickness(6, 0, 0, 0);
        update.Click += (_, _) => UpdateCurrent();
        Grid.SetColumn(update, 2);
        editor.Children.Add(update);

        var remove = MakeButton("Remove");
        remove.Margin = new Thickness(6, 0, 0, 0);
        remove.Click += (_, _) => RemoveCurrent();
        Grid.SetColumn(remove, 3);
        editor.Children.Add(remove);

        Grid.SetRow(editor, 2);
        root.Children.Add(editor);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var ok = MakeButton("OK", primary: true);
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_input.Text)) AddCurrent();
            DialogResult = true;
        };
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        // IsCancel closes the dialog with DialogResult=false by itself; do not set it here.
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        Content = root;
    }

    private void AddCurrent()
    {
        var value = _input.Text.Trim();
        if (value.Length == 0) return;
        var existing = _patterns.FindIndex(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            _list.SelectedIndex = existing;
            return;
        }
        _patterns.Add(value);
        RefreshList();
        _list.SelectedIndex = _patterns.Count - 1;
        _input.Text = value;
    }

    private void UpdateCurrent()
    {
        if (_list.SelectedIndex < 0) return;
        var value = _input.Text.Trim();
        if (value.Length == 0)
        {
            RemoveCurrent();
            return;
        }
        _patterns[_list.SelectedIndex] = value;
        var index = _list.SelectedIndex;
        RefreshList();
        _list.SelectedIndex = Math.Min(index, _patterns.Count - 1);
    }

    private void RemoveCurrent()
    {
        if (_list.SelectedIndex < 0) return;
        var index = _list.SelectedIndex;
        _patterns.RemoveAt(index);
        RefreshList();
        if (_patterns.Count > 0) _list.SelectedIndex = Math.Min(index, _patterns.Count - 1);
        else _input.Text = "";
    }

    private void RefreshList()
    {
        _list.ItemsSource = null;
        _list.ItemsSource = _patterns;
    }

    private Button MakeButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 96,
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            Background = primary ? ThemeBrush("PrimaryCtaBrush") : ThemeBrush("Surface2Brush"),
            Foreground = primary ? ThemeBrush("PrimaryCtaTextBrush") : ThemeBrush("TextPrimaryBrush"),
            BorderBrush = ThemeBrush("ModalSecondaryBorderBrush"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 0)
        };
        return button;
    }

    private static Brush ThemeBrush(string key) => ThemeManager.GetBrush(key);

    private static FontFamily ThemeFont() =>
        Application.Current?.TryFindResource("UiFontFamily") as FontFamily ?? new FontFamily("Segoe UI");
}
