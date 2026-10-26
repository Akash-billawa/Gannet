using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ReaDM.Shell;

public partial class PropertiesDialog : Window
{
    private readonly bool _identityLocked;
    private bool _initializing = true;
    private bool _authTouched;

    public PropertiesDialog(DownloadRow row)
    {
        InitializeComponent();
        _identityLocked = row.State is DownloadState.Running or DownloadState.Probing;

        UrlBox.Text = row.Url;
        DescriptionBox.Text = row.Description ?? "";
        StatusBox.Text = row.StatusText;
        SizeBox.Text = row.SizeText;
        SavePathBox.Text = row.TargetPath;
        AuthUserBox.Text = row.AuthUser;
        AuthPassBox.Password = row.AuthPass;
        UseAuthCheck.IsChecked = row.AuthUser.Length > 0 || row.AuthPass.Length > 0;

        AuthUserBox.TextChanged += (_, _) => { if (!_initializing) _authTouched = true; };
        AuthPassBox.PasswordChanged += (_, _) => { if (!_initializing) _authTouched = true; };

        if (_identityLocked)
        {
            UrlBox.IsReadOnly = true;
            SavePathBox.IsReadOnly = true;
            BrowseButton.IsEnabled = false;
            UrlBox.ToolTip = "Stop the download to change the address.";
            SavePathBox.ToolTip = "Stop the download to change the save location.";
            NoteLabel.Text = "Stop this download to change the address, save location, or server login. Description changes apply immediately.";
        }
        else
        {
            NoteLabel.Text = "Changing the address or save location restarts this download from scratch; an existing target gets a free name. Description and login changes apply immediately.";
        }

        _initializing = false;
        UseAuthCheck.IsEnabled = !_identityLocked;
        UpdateAuthState();
    }

    public string Url => UrlBox.Text.Trim();
    public string Description => DescriptionBox.Text.Trim();
    public string SavePath => SavePathBox.Text.Trim();
    public bool AuthEdited => _authTouched;
    public string AuthUser => UseAuthCheck.IsChecked == true ? AuthUserBox.Text.Trim() : "";
    public string AuthPass => UseAuthCheck.IsChecked == true ? AuthPassBox.Password : "";

    private void OnAuthChanged(object sender, RoutedEventArgs e)
    {
        if (!_initializing) _authTouched = true;
        UpdateAuthState();
    }

    private void UpdateAuthState()
    {
        var enabled = UseAuthCheck.IsChecked == true && !_identityLocked;
        AuthUserBox.IsEnabled = enabled;
        AuthPassBox.IsEnabled = enabled;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var current = SavePathBox.Text.Trim();
        var initial = "";
        try { initial = Path.GetDirectoryName(current) ?? ""; } catch { }
        if (!Directory.Exists(initial))
            initial = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var dialog = new OpenFolderDialog { Title = "Choose save folder", FolderName = initial };
        if (dialog.ShowDialog(this) != true) return;

        var name = "";
        try { name = Path.GetFileName(current); } catch { }
        if (string.IsNullOrWhiteSpace(name)) name = DownloadManager.ExtractFileName(UrlBox.Text.Trim());
        SavePathBox.Text = Path.Combine(dialog.FolderName, name);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0)
        {
            MessageBox.Show(this, "Enter a valid http(s) address.", "Properties",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var savePath = SavePathBox.Text.Trim();
        if (!Path.IsPathFullyQualified(savePath))
        {
            MessageBox.Show(this, "Enter a full save path, including the file name.", "Properties",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            savePath = Path.GetFullPath(savePath);
        }
        catch (Exception)
        {
            MessageBox.Show(this, "Enter a valid save path.", "Properties",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var fileName = Path.GetFileName(savePath);
        if (fileName.Length == 0 || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show(this, "Enter a valid file name in the save path.", "Properties",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SavePathBox.Text = savePath;
        DialogResult = true;
    }
}
