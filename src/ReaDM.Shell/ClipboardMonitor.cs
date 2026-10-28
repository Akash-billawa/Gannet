using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace ReaDM.Shell;

// MVP clipboard monitor: polls text on the UI thread at a Background priority,
// extracts the first scheme-valid http(s)/ftp URL, and offers each newly seen
// URL through the same File Info dialog as a manual add. Re-entrancy guard:
// the dialog is modal and DispatcherTimer keeps ticking inside its nested
// message loop, so _busy prevents a second dialog stacking on top. The
// first-seen check only skip-repeat-fires the SAME url; a genuinely new URL
// always offers. Extension filtering and a lightweight OK/Cancel popup are
// later chunks (with the settings dialog, this becomes off-able).
public sealed class ClipboardMonitor : IDisposable
{
    private static readonly Regex UrlRegex =
        new(@"(?:https?|ftp)://[^\s""'<>]+", RegexOptions.Compiled, TimeSpan.FromMilliseconds(300));

    private readonly Func<string, Task> _onUrl;
    private readonly DispatcherTimer _timer;
    private string? _lastOffered;
    private bool _busy;

    public ClipboardMonitor(Dispatcher dispatcher, Func<string, Task> onUrl)
    {
        _onUrl = onUrl;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(700)
        };
        _timer.Tick += async (_, _) => await TickAsync();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
    internal bool IsRunning => _timer.IsEnabled;

    private async Task TickAsync()
    {
        if (_busy) return;
        string? text;
        try
        {
            text = Clipboard.GetText(); // clipboard can be locked by other apps
        }
        catch
        {
            return;
        }
        if (string.IsNullOrEmpty(text)) return;
        var match = UrlRegex.Match(text);
        if (!match.Success) return;
        var url = match.Value.TrimEnd('.', ',', ';', ')', '>');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme is not ("http" or "https") && !ReaDM.Core.Engine.FtpProtocol.IsFtp(uri))) return;
        if (uri.AbsoluteUri == _lastOffered) return;
        _lastOffered = uri.AbsoluteUri;
        _busy = true;
        try
        {
            await _onUrl(uri.AbsoluteUri);
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose() => _timer.Stop();
}
