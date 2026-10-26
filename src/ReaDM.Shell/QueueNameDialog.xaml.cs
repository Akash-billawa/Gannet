using System.Windows;
using System.Windows.Input;

namespace ReaDM.Shell;

public partial class QueueNameDialog : Window
{
    public string QueueName => NameBox.Text.Trim();

    public QueueNameDialog()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NameBox.Focus();
    }

    private void OnNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return)
        {
            DialogResult = true;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
