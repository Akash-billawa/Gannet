using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Polls the clipboard at a Background priority and offers each newly seen
// http(s) URL to the caller. URL extraction is a pure Core helper so the
// accept/reject decision is unit-tested without WPF; the monitor only adds the
// clipboard read, one-offer-at-a-time guard and same-text dedupe.
//
// Re-entrancy: the offer is awaited, and DispatcherTimer keeps ticking inside
// nested message loops, so _busy keeps a second offer from stacking on top of
// an open popup. _lastOffered only suppresses the SAME URL; replacing the
// clipboard with a different URL always offers again. FTP is intentionally not
// extracted because the automatic-capture policy rejects it (manual FTP intake
// through the Add URL dialog is unchanged).
public sealed class ClipboardMonitor : IDisposable
{
    private readonly Func<string, Task<bool>> _onOffer;
    private readonly Func<string?> _readClipboard;
    private readonly DispatcherTimer _timer;
    private string? _lastOffered;
    private bool _busy;

    public ClipboardMonitor(
        Dispatcher dispatcher,
        Func<string, Task<bool>> onOffer,
        Func<string?>? readClipboard = null)
    {
        _onOffer = onOffer;
        _readClipboard = readClipboard ?? ReadClipboardText;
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
        await ProcessTextAsync(_readClipboard());
    }

    /// <summary>
    /// Runs one intake decision over the supplied text. Exposed so the smoke
    /// can prove rule/gate/dedupe behavior without touching the real clipboard.
    /// Returns true only when the caller accepted the offer.
    /// </summary>
    internal async Task<bool> ProcessTextAsync(string? text)
    {
        if (_busy) return false;
        if (!ClipboardUrlExtractor.TryExtractFirst(text, out var url)) return false;
        if (string.Equals(url, _lastOffered, StringComparison.Ordinal)) return false;

        _lastOffered = url;
        _busy = true;
        try
        {
            return await _onOffer(url);
        }
        finally
        {
            _busy = false;
        }
    }

    private static string? ReadClipboardText()
    {
        try
        {
            return Clipboard.GetText(); // the clipboard can be locked by other apps
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => _timer.Stop();
}
