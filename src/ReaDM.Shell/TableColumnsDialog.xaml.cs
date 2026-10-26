using System.Windows;
using System.Windows.Controls;

namespace ReaDM.Shell;

public partial class TableColumnsDialog : Window
{
    private readonly AppSettings _settings;

    public TableColumnsDialog(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        var layout = settings.TableLayout;
        var ordered = MainWindow.TableColumnIds
            .Where(layout.Order.Contains)
            .Concat(MainWindow.TableColumnIds.Where(i => !layout.Order.Contains(i)));
        var rows = new List<ColumnRow>();
        foreach (var id in ordered)
        {
            rows.Add(new ColumnRow(id, MainWindow.TableColumnTitles[id], !layout.Hidden.Contains(id)));
        }
        OrderList.ItemsSource = rows;
        if (rows.Count > 0) OrderList.SelectedIndex = 0;
    }

    public sealed record ColumnRow(string Id, string Title, bool Visible = true);

    private List<ColumnRow> Rows() => OrderList.ItemsSource.OfType<ColumnRow>().ToList();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.OfType<ColumnRow>().FirstOrDefault() is { } row)
        {
            ShowCheck.IsChecked = row.Visible;
        }
    }

    private void OnShowChanged(object sender, RoutedEventArgs e)
    {
        var value = ShowCheck.IsChecked == true;
        if (OrderList.SelectedItem is not ColumnRow selectedRow) return;
        var list = Rows();
        var idx = list.IndexOf(selectedRow);
        if (idx >= 0)
        {
            list[idx] = selectedRow with { Visible = value };
            OrderList.ItemsSource = list;
            OrderList.SelectedIndex = idx;
        }
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnMoveDown(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int delta)
    {
        if (OrderList.SelectedItem is not ColumnRow selectedRow) return;
        var list = Rows();
        var idx = list.IndexOf(selectedRow);
        var next = idx + delta;
        if (idx < 0 || next < 0 || next >= list.Count) return;
        (list[idx], list[next]) = (list[next], list[idx]);
        OrderList.ItemsSource = list;
        OrderList.SelectedIndex = next;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var list = Rows();
        var layout = _settings.TableLayout;
        layout.Order = list.Select(r => r.Id).ToList();
        layout.Hidden = list.Where(r => !r.Visible).Select(r => r.Id).ToList();
        _settings.Save();
        DialogResult = true;
    }
}
