using System.Windows;

namespace Gannet.Shell;

public partial class WelcomeSheetDialog : Window
{
    private readonly AppSettings? _settings;

    public WelcomeSheetDialog(AppSettings? settings = null)
    {
        InitializeComponent();
        _settings = settings;
        if (_settings is not null)
        {
            ShowTipsCheck.IsChecked = _settings.ShowTipsOnStartup;
            DefaultDirNotice.Text = $"Downloads land in your Downloads folder ({_settings.DefaultDirectory}), organized cleanly by category.";
        }
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Commit();
        Close();
    }

    private void OnGetStarted(object sender, RoutedEventArgs e)
    {
        Commit();
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        Commit();
        base.OnClosing(e);
    }

    private void Commit()
    {
        if (_settings is not null)
        {
            _settings.ShowTipsOnStartup = ShowTipsCheck.IsChecked ?? true;
            _settings.Save();
        }
    }
}
