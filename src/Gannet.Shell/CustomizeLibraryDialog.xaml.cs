using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Gannet.Shell;

public partial class CustomizeLibraryDialog : Window
{
    private List<UserCategory> _workingCategories;
    private readonly HashSet<string> _selected;

    public CustomizeLibraryDialog(AppSettings settings)
    {
        InitializeComponent();
        _workingCategories = settings.CategoryTree.Select(Clone).ToList();
        _selected = new HashSet<string>(settings.LibraryAdditionalCategories ?? [],
            StringComparer.OrdinalIgnoreCase);
        BuildOptions();
    }

    public bool Commit(AppSettings settings)
    {
        settings.CategoryTree = _workingCategories.Select(Clone).ToList();
        settings.LibraryAdditionalCategories = CategoryOptions.Children
            .OfType<CheckBox>()
            .Where(option => option.IsChecked == true && option.Tag is string)
            .Select(option => (string)option.Tag)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return true;
    }

    private void BuildOptions()
    {
        var selected = CategoryOptions.Children
            .OfType<CheckBox>()
            .Where(option => option.IsChecked == true && option.Tag is string)
            .Select(option => (string)option.Tag)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        selected.UnionWith(_selected);
        CategoryOptions.Children.Clear();

        AddOption("Other", "General", selected);
        AddOption(Strings.Get("nav-programs"), "Programs", selected);
        AddOption("Grabber Projects", "Grabber Projects", selected);

        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "General", "Compressed", "Documents", "Music", "Video", "Programs",
            "All", "All Categories", "Grabber", "Grabber Projects",
            "Synchronization queue"
        };
        foreach (var category in _workingCategories
                     .Where(category => !string.IsNullOrWhiteSpace(category.Name))
                     .OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = category.Name.Trim();
            if (reserved.Contains(name)) continue;
            AddOption(name, name, selected);
        }
        _selected.Clear();
    }

    private void AddOption(string label, string tag, HashSet<string> selected)
    {
        var option = new CheckBox
        {
            Content = label,
            Tag = tag,
            IsChecked = selected.Contains(tag),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
            Margin = new Thickness(0, 3, 0, 3)
        };
        System.Windows.Automation.AutomationProperties.SetName(option, label);
        CategoryOptions.Children.Add(option);
    }

    private void OnManageCategories(object sender, RoutedEventArgs e)
    {
        var dialog = new CategoryTreeDialog(_workingCategories) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        _workingCategories = dialog.Working.Select(Clone).ToList();
        BuildOptions();
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;

    private static UserCategory Clone(UserCategory category) => new()
    {
        Name = category.Name,
        SaveDir = category.SaveDir,
        Extensions = category.Extensions.ToList()
    };
}
