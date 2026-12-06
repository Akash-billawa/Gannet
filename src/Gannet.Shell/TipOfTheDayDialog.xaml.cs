using System;
using System.Windows;

namespace Gannet.Shell;

public partial class TipOfTheDayDialog : Window
{
    private static readonly string[] Tips =
    {
        "Gannet takes over a download from any browser if its type matches the list of types/extensions. You may edit the list of extensions in \"Gannet Options -> File types\".",
        "If you have problems downloading a file from a server (like busy server, multiple timeouts, other server or network related problems), you may leave this file alone in the queue of Gannet scheduler and start the queue. Gannet scheduler will retry downloading the file every 30 seconds.",
        "Gannet will take over any download if you hold down the configured force key while clicking its download link in a browser. (The default force key is Ctrl; you can change the key in Gannet Options -> General -> Keys.)",
        "If you hold down the ALT key while clicking on a download link in a browser, Gannet will not take over the download and let the browser download the file. (you may change this key in Gannet options, General Tab, Keys button)",
        "You can read the release notes for every build from About Gannet -> View changelog. The changelog ships with the app, so it works offline.",
        "If you don't want Gannet to take over any downloads from a browser, turn off the browser integration in Gannet options.",
        "You may disable the download complete dialog that suggests opening the file. Just uncheck \"Show download complete dialog\" box in \"Gannet Options -> Downloads\"",
        "You may disable the start download dialog that asks where to save the file. Just uncheck \"Show start download dialog\" box in \"Gannet Options -> Downloads\"",
        "You may minimize or disable progress download dialogs in Gannet Options -> Downloads.",
        "You may run Gannet from command line to download files. Read \"Help -> Starting Downloads\" chapter for more information.",
        "You may drag files from Gannet main window and drop them to other applications (for example, Winamp, Media Player, etc.). You may also use drag and drop to move or copy files from Gannet to any Windows folders.",
        "If you don't want to enter the same name and password over and over again every time you download from a protected server, you may add the server, the login name and the password to sites logins list in \"Gannet Options -> Sites Logins\""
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
