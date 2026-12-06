using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

// Manages the named proxy profile sets. Edits happen on a working copy; nothing
// is committed until OK (validated, then handed back to the caller). Fields
// write into the profile being edited on selection switch, add/delete, and OK.
public partial class ProxyProfilesDialog : Window
{
    public List<ProxyProfile> Profiles { get; private set; }
    private readonly ObservableCollection<ProxyProfile> _oc = new();
    private ProxyProfile? _editing;
    private bool _suppressSelection;

    public ProxyProfilesDialog(List<ProxyProfile> source)
    {
        InitializeComponent();
        Profiles = source.Select(CloneProfile).ToList();
        foreach (var p in Profiles) _oc.Add(p);
        // Items must be exactly the ProxyType enum order; the index maps 1:1.
        TypeCombo.ItemsSource = Enum.GetValues<ProxyType>().Select(EnumToListString).ToArray();
        ProfileList.ItemsSource = _oc;
        if (Profiles.Count > 0) ProfileList.SelectedIndex = 0;
        else BeginAdd("Proxy profile");
    }

    private static string EnumToListString(ProxyType t) =>
        t switch
        {
            ProxyType.SOCKS4 => "SOCKS4",
            ProxyType.SOCKS4a => "SOCKS4a",
            ProxyType.SOCKS5 => "SOCKS5",
            _ => "HTTP"
        };

    private static ProxyType ListStringToEnum(string s) =>
        s switch
        {
            "SOCKS4" => ProxyType.SOCKS4,
            "SOCKS4a" => ProxyType.SOCKS4a,
            "SOCKS5" => ProxyType.SOCKS5,
            _ => ProxyType.HTTP
        };

    private static ProxyProfile CloneProfile(ProxyProfile p) => new()
    {
        Name = p.Name, Type = p.Type, Address = p.Address,
        Port = p.Port, Username = p.Username, Password = p.Password
    };

    private void FlushFields()
    {
        if (_editing is null) return;
        _editing.Name = NameBox.Text.Trim();
        if (TypeCombo.SelectedItem is string sel) _editing.Type = ListStringToEnum(sel);
        _editing.Address = AddressBox.Text.Trim();
        _editing.Port = int.TryParse(PortBox.Text, out var port) ? port : 0;
        _editing.Username = UserBox.Text.Trim();
        _editing.Password = PassBox.Text;
    }

    private void LoadFields(ProxyProfile p)
    {
        NameBox.Text = p.Name;
        TypeCombo.SelectedItem = EnumToListString(p.Type);
        AddressBox.Text = p.Address;
        PortBox.Text = p.Port > 0 ? p.Port.ToString() : "";
        UserBox.Text = p.Username;
        PassBox.Text = p.Password;
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        FlushFields();
        if (ProfileList.SelectedItem is ProxyProfile p)
        {
            _editing = p;
            LoadFields(p);
        }
        else
        {
            _editing = null;
        }
    }

    private void BeginAdd(string baseName)
    {
        var n = 1;
        var name = $"{baseName} {n}";
        while (Profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            n++;
            name = $"{baseName} {n}";
        }
        var p = new ProxyProfile { Name = name, Type = ProxyType.HTTP, Port = 8080 };
        Profiles.Add(p);
        _oc.Add(p);
        _suppressSelection = true;
        ProfileList.SelectedItem = p;
        _suppressSelection = false;
        _editing = p;
        LoadFields(p);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        BeginAdd("Proxy profile");
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is ProxyProfile dead)
        {
            Profiles.Remove(dead);
            _oc.Remove(dead);
            if (Profiles.Count > 0)
            {
                _suppressSelection = true;
                ProfileList.SelectedIndex = Math.Max(0, ProfileList.SelectedIndex - 1);
                _suppressSelection = false;
                if (ProfileList.SelectedItem is ProxyProfile next)
                {
                    _editing = next;
                    LoadFields(next);
                }
            }
            else
            {
                _editing = null;
                LoadFields(new ProxyProfile { Port = 0 });
            }
        }
    }

    private void OnTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        // Writes through immediately for the live type; all other fields flush
        // on selection switch / OK to avoid half-typed intermediate states.
        if (_editing is { } cur && TypeCombo.SelectedItem is string sel)
        {
            cur.Type = ListStringToEnum(sel);
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        FlushFields();
        var problems = new List<string>();
        foreach (var g in Profiles.GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            problems.Add($"profile name '{g.Key}' is duplicated.");
        }
        foreach (var p in Profiles)
        {
            if (string.IsNullOrWhiteSpace(p.Name)) problems.Add("a profile is missing its name.");
            if (string.IsNullOrWhiteSpace(p.Address)) problems.Add($"profile '{p.Name}' is missing its address.");
            if (p.Port is < 1 or > 65535) problems.Add($"profile '{p.Name}' has an invalid port.");
        }
        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", problems.Take(6)), Strings.Get("proxy-profiles"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
