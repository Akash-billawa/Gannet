using System.Windows;
using Gannet.Core.Models;

namespace Gannet.Shell;

public partial class SiteLoginEditDialog : Window
{
    public SavedLogin Login { get; private set; } = new();

    public SiteLoginEditDialog(SavedLogin? existing = null)
    {
        InitializeComponent();
        if (existing is not null)
        {
            HostBox.Text = existing.HostPattern;
            UserBox.Text = existing.Username;
            PassBox.Password = existing.Password;
            Title = "Edit Site Login";
        }
        else
        {
            Title = "New Site Login";
        }
        Loaded += (_, _) => HostBox.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        var user = UserBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            MessageBox.Show(this, Strings.Get("site-login-host-required"), Strings.Get("site-login"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            HostBox.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(user))
        {
            MessageBox.Show(this, Strings.Get("site-login-username-required"), Strings.Get("site-login"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            UserBox.Focus();
            return;
        }

        Login = new SavedLogin
        {
            HostPattern = host,
            Username = user,
            Password = PassBox.Password
        };
        DialogResult = true;
    }
}
