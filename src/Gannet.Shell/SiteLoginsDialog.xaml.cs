using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Models;

namespace Gannet.Shell;

// Manages named host logins. Edits live on a working copy; nothing is
// committed until OK. Field flush mirrors ProxyProfilesDialog: values are
// written into the login being edited on selection switch, add/delete, and OK.
public partial class SiteLoginsDialog : Window
{
    public List<SavedLogin> Logins { get; private set; }
    private readonly ObservableCollection<SavedLogin> _oc = new();
    private SavedLogin? _editing;
    private bool _suppressSelection;

    public SiteLoginsDialog(List<SavedLogin> source)
    {
        InitializeComponent();
        Logins = source.Select(CloneLogin).ToList();
        foreach (var l in Logins) _oc.Add(l);
        LoginList.ItemsSource = _oc;
        if (Logins.Count > 0) LoginList.SelectedIndex = 0;
        BeginAdd("server.com");
    }

    private static SavedLogin CloneLogin(SavedLogin l) =>
        new() { HostPattern = l.HostPattern, Username = l.Username, Password = l.Password };

    private void FlushFields()
    {
        if (_editing is null) return;
        _editing.HostPattern = HostBox.Text.Trim();
        _editing.Username = UserBox.Text.Trim();
        _editing.Password = PassBox.Password;
    }

    private void LoadFields(SavedLogin l)
    {
        HostBox.Text = l.HostPattern;
        UserBox.Text = l.Username;
        PassBox.Password = l.Password;
    }

    private void OnLoginSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        FlushFields();
        if (LoginList.SelectedItem is SavedLogin l)
        {
            _editing = l;
            LoadFields(l);
        }
        else
        {
            _editing = null;
        }
    }

    private void BeginAdd(string baseHost)
    {
        var n = 1;
        var host = baseHost;
        while (Logins.Any(l => string.Equals(
            $"{host}:{n}", l.HostPattern, StringComparison.OrdinalIgnoreCase)))
        {
            n++;
        }
        var l = new SavedLogin { HostPattern = $"{host}:{n}" };
        Logins.Add(l);
        _oc.Add(l);
        _suppressSelection = true;
        LoginList.SelectedItem = l;
        _suppressSelection = false;
        _editing = l;
        LoadFields(l);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        BeginAdd("server.com");
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (LoginList.SelectedItem is SavedLogin dead)
        {
            Logins.Remove(dead);
            _oc.Remove(dead);
            if (Logins.Count > 0)
            {
                _suppressSelection = true;
                LoginList.SelectedIndex = Math.Max(0, LoginList.SelectedIndex - 1);
                _suppressSelection = false;
                if (LoginList.SelectedItem is SavedLogin next)
                {
                    _editing = next;
                    LoadFields(next);
                }
            }
            else
            {
                _editing = null;
                LoadFields(new SavedLogin());
            }
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        FlushFields();
        var problems = new List<string>();
        if (Logins.Count > 0)
        {
            foreach (var g in Logins
                .GroupBy(l => l.HostPattern.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1))
            {
                problems.Add($"host '{g.Key}' duplicated.");
            }
            foreach (var l in Logins)
            {
                if (string.IsNullOrWhiteSpace(l.HostPattern))
                {
                    problems.Add("a login is missing its host.");
                }
                if (string.IsNullOrWhiteSpace(l.Username))
                {
                    problems.Add($"login '{l.HostPattern}' is missing its username.");
                }
            }
        }
        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", problems.Take(6)), Strings.Get("site-logins"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
