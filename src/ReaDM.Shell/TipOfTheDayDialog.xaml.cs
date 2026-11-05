using System;
using System.Windows;

namespace ReaDM.Shell;

public partial class TipOfTheDayDialog : Window
{
    private static readonly string[] Tips =
    {
        "ReaDM takes over a download from any browser if its type matches the list of types/extensions. You may edit the list of extensions in \"ReaDM Options -> File types\".",
        "If you have problems downloading a file from a server (like busy server, multiple timeouts, other server or network related problems), you may leave this file alone in the queue of ReaDM scheduler and start the queue. ReaDM scheduler will retry downloading the file every 30 seconds.",
        "ReaDM will take over any download if you hold down the configured force key while clicking its download link in a browser. (The default force key is Ctrl; you can change the key in ReaDM Options -> General -> Keys.)",
        "If you hold down the ALT key while clicking on a download link in a browser, ReaDM will not take over the download and let the browser download the file. (you may change this key in ReaDM options, General Tab, Keys button)",
        "You can read the release notes for every build from About ReaDM -> View changelog. The changelog ships with the app, so it works offline.",
        "If you don't want ReaDM to take over any downloads from a browser, turn off the browser integration in ReaDM options.",
        "You may disable the download complete dialog that suggests opening the file. Just uncheck \"Show download complete dialog\" box in \"ReaDM Options -> Downloads\"",
        "You may disable the start download dialog that asks where to save the file. Just uncheck \"Show start download dialog\" box in \"ReaDM Options -> Downloads\"",
        "You may minimize or disable progress download dialogs in ReaDM Options -> Downloads.",
        "You may run ReaDM from command line to download files. Read \"Help -> Starting Downloads\" chapter for more information.",
        "You may drag files from ReaDM main window and drop them to other applications (for example, Winamp, Media Player, etc.). You may also use drag and drop to move or copy files from ReaDM to any Windows folders.",
        "If you don't want to enter the same name and password over and over again every time you download from a protected server, you may add the server, the login name and the password to sites logins list in \"ReaDM Options -> Sites Logins\""
    };

    private readonly AppSettings _settings;
    private int _index;

    public TipOfTheDayDialog(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _index = Math.Clamp(settings.NextTipIndex, 0, Tips.Length - 1);
        ShowTipsCheck.IsChecked = settings.ShowTipsOnStartup;
        ShowTip();
    }

    private void ShowTip()
    {
        TipText.Text = Tips[_index];
    }

    private void OnNextTip(object sender, RoutedEventArgs e)
    {
        _index = (_index + 1) % Tips.Length;
        ShowTip();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Commit();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        Commit();
        base.OnClosed(e);
    }

    private void Commit()
    {
        _settings.NextTipIndex = _index;
        _settings.ShowTipsOnStartup = ShowTipsCheck.IsChecked == true;
        _settings.Save();
    }
}
