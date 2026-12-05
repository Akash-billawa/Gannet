using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Models;

namespace Gannet.Shell;

public partial class ServerExceptionEditDialog : Window
{
    public ServerConnectionException Exception { get; private set; }

    public ServerExceptionEditDialog(ServerConnectionException? existing = null)
    {
        InitializeComponent();
        Exception = existing is not null
            ? new ServerConnectionException
            {
                ServerPattern = existing.ServerPattern,
                Protocol = existing.Protocol,
                MaxConnections = existing.MaxConnections
            }
            : new ServerConnectionException { Protocol = "ANY", MaxConnections = 2 };

        ServerBox.Text = Exception.ServerPattern;
        SelectCombo(ProtocolCombo, Exception.Protocol);
        SelectCombo(ConnsCombo, Exception.MaxConnections.ToString());

        Loaded += (_, _) => ServerBox.Focus();
    }

    private static void SelectCombo(ComboBox combo, string text)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Content as string, text, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var pattern = ServerBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(pattern))
        {
            MessageBox.Show(this, Strings.Get("server-pattern-required"),
                Strings.Get("connection-exception"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Exception.ServerPattern = pattern;
        Exception.Protocol = (ProtocolCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "ANY";

        var connsText = (ConnsCombo.SelectedItem as ComboBoxItem)?.Content as string;
        Exception.MaxConnections = int.TryParse(connsText, out var c) ? Math.Clamp(c, 1, 32) : 2;

        DialogResult = true;
    }
}
