using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

// Edits live on a working copy; nothing is committed until OK. Built-ins are
// shown (greyed through read-only fields) but only user categories are
// deletable/editable — names/exts flush on switch/add/delete/OK like the
// other Manage dialogs.
public partial class CategoryTreeDialog : Window
{
    private sealed class RowVm
    {
        public UserCategory? Custom { get; set; }
        public bool Editable => Custom is not null;
        public string DisplayName { get; set; } = "";
        public string ExtDisplay { get; set; } = "";
        public string DirDisplay { get; set; } = "";
        public string ExtensionsText => Custom is null ? ExtDisplay : ExtDisplay;
        public string DirText => DirDisplay;
        public string Summary
        {
            get
            {
                var parts = new List<string> { DisplayName };
                if (!string.IsNullOrWhiteSpace(ExtDisplay)) parts.Add(ExtDisplay);
                if (!string.IsNullOrWhiteSpace(DirDisplay)) parts.Add(DirDisplay);
                return string.Join(" - ", parts);
            }
        }
        public override string ToString() => DisplayName;
    }

    public List<UserCategory> Working { get; private set; }
    private readonly ObservableCollection<RowVm> _adam = new();
    private RowVm? _editing;
    private bool _suppressSelection;

    public CategoryTreeDialog(List<UserCategory> source)
    {
        InitializeComponent();
        Working = source.Select(Clone).ToList();
        FillList();
        if (_adam.Count > 0) CategoryList.SelectedIndex = 0;
    }

    private static UserCategory Clone(UserCategory u) =>
        new() { Name = u.Name, SaveDir = u.SaveDir, Extensions = u.Extensions.ToList() };

    private void FillList()
    {
        _adam.Clear();
        foreach (var category in new[] { CategoryTaxonomy.General }
            .Concat(CategoryTaxonomy.All.Where(c => c.Name != CategoryTaxonomy.General.Name)))
        {
            var row = new RowVm
            {
                Custom = null,
                DisplayName = category.Name,
                ExtDisplay = string.Join(" ", category.Extensions),
                DirDisplay = category.SaveDirName
            };
            _adam.Add(row);
        }
        foreach (var u in Working)
        {
            _adam.Add(new RowVm
            {
                Custom = u,
                DisplayName = u.Name,
                ExtDisplay = string.Join(" ", u.Extensions),
                DirDisplay = u.SaveDir
            });
        }
        CategoryList.ItemsSource = _adam;
    }

    private void FlushFields()
    {
        if (_editing?.Custom is null) return;
        var custom = _editing;
        custom.Custom.Name = NameBox.Text.Trim();
        custom.Custom.SaveDir = DirBox.Text.Trim();
        custom.Custom.Extensions = ExtBox.Text
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Trim().TrimStart('.')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _editing.DisplayName = custom.Custom.Name;
        _editing.ExtDisplay = string.Join(" ", custom.Custom.Extensions);
        _editing.DirDisplay = custom.Custom.SaveDir;
        CategoryList.Items.Refresh();
    }

    private void LoadFields(RowVm row)
    {
        NameBox.Text = row.DisplayName;
        DirBox.Text = row.DirDisplay;
        ExtBox.Text = row.ExtDisplay;
        var editable = row.Editable;
        NameBox.IsReadOnly = !editable;
        ExtBox.IsReadOnly = !editable;
        DirBox.IsReadOnly = !editable;
        DirBox.Text = row.DirDisplay;
    }

    private void OnCategorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        FlushFields();
        if (CategoryList.SelectedItem is RowVm row)
        {
            _editing = row;
            LoadFields(row);
        }
        else
        {
            _editing = null;
        }
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var baseName = "New category";
        var name = baseName;
        var n = 1;
        while (Working.Any(u => string.Equals(name, u.Name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{baseName} {++n}";
        }
        var u = new UserCategory { Name = name };
        Working.Add(u);
        _adam.Add(new RowVm
        {
            Custom = u,
            DisplayName = u.Name,
            ExtDisplay = "",
            DirDisplay = ""
        });
        _suppressSelection = true;
        CategoryList.SelectedItem = _adam.Last();
        _suppressSelection = false;
        _editing = _adam.Last();
        LoadFields(_adam.Last());
        NameBox.Focus();
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (CategoryList.SelectedItem is RowVm dead && dead.Custom is { } custom)
        {
            FlushFields();
            Working.Remove(custom);
            _adam.Remove(dead);
            if (_adam.Count > 0)
            {
                var idx = Math.Max(0, CategoryList.SelectedIndex - 1);
                _suppressSelection = true;
                CategoryList.SelectedIndex = idx;
                _suppressSelection = false;
                if (CategoryList.SelectedItem is RowVm next)
                {
                    _editing = next;
                    LoadFields(next);
                }
            }
            else
            {
                _editing = null;
                LoadFields(new RowVm());
            }
        }
        else
        {
            MessageBox.Show(this, Strings.Get("built-in-categories-cannot-be-deleted"), Strings.Get("categories"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnFieldChanged(object sender, TextChangedEventArgs e)
    {
        // No behavior needed: flush happens on switch/add/delete/OK.
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        FlushFields();
        var problems = new List<string>();
        if (Working.Count > 0)
        {
            foreach (var g in Working
                .GroupBy(u => u.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1))
            {
                problems.Add($"name '{g.Key}' duplicated.");
            }
            foreach (var u in Working)
            {
                if (string.IsNullOrWhiteSpace(u.Name))
                {
                    problems.Add("a category is missing its name.");
                }
                else if (CategoryTaxonomy.IsBuiltin(u.Name))
                {
                    problems.Add($"name '{u.Name}' collides with a built-in category.");
                }
            }
        }
        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", problems.Take(6)), Strings.Get("categories"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
