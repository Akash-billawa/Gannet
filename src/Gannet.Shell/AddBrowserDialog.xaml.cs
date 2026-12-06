using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Gannet.Shell;

public partial class AddBrowserDialog : Window
{
    public UserBrowserTarget? Result { get; private set; }

    public AddBrowserDialog()
    {
        InitializeComponent();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select the browser executable",
            Filter = "Executable (*.exe)|*.exe|All files (*.*)|*.*",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        ExeBox.Text = path;
        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = Path.GetFileNameWithoutExtension(path);
        // Derive the vendor key from the install layout when we recognise it;
        // otherwise leave the override for the user to fill in.
        var derived = BrowserIntegration.VendorForExe(path);
        if (!string.IsNullOrEmpty(derived)) VendorBox.Text = derived;
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var exe = ExeBox.Text.Trim();
        if (name.Length == 0 || exe.Length == 0 || !File.Exists(exe))
        {
            ErrorText.Visibility = Visibility.Visible;
            ErrorText.Text = "Choose a name and an existing executable for the browser.";
            return;
        }
        var vendor = VendorBox.Text.Trim();
        if (vendor.Length == 0 && !BrowserIntegration.LooksChromium(exe))
        {
            // Without a vendor key we cannot register anything, and silently
            // adding a dead entry would be worse than refusing.
            ErrorText.Visibility = Visibility.Visible;
            ErrorText.Text = "This does not look like a Chromium-based browser. Type the browser's " +
                             "registry vendor path (for example BraveSoftware\\Brave-Browser) to add it.";
            return;
        }
        Result = new UserBrowserTarget
        {
            Name = name,
            ExePath = exe,
            VendorPath = vendor,
            Chromium = BrowserIntegration.LooksChromium(exe)
        };
        DialogResult = true;
    }
}
