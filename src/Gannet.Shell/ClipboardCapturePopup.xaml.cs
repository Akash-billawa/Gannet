using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Gannet.Shell;

// Lightweight clipboard offer: IDM asks before taking a clipboard URL, so the
// monitor awaits a real OK/Cancel decision instead of silently opening the
// modal File Info dialog. The window never activates itself and stays topmost,
// because a copy can happen in the middle of typing somewhere else. Only one
// offer may exist at a time; the monitor also awaits the result before its next
// tick, so offers cannot stack.
public partial class ClipboardCapturePopup : Window
{
    private static ClipboardCapturePopup? _current;

    private TaskCompletionSource<bool> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closed;
    private DispatcherTimer? _timer;
    private int _remainingSeconds = 8;
    private bool _isPaused;

    public static Action<string>? SiteExcludedHook { get; set; }

    private ClipboardCapturePopup(string url)
    {
        InitializeComponent();
        OfferedUrl = url;
        NameText.Text = Describe(url);
        UrlText.Text = url;
        UrlText.ToolTip = url;
        Loaded += (_, _) =>
        {
            PositionInWorkArea();
            StartTimer();
        };
        ContentRendered += (_, _) => PositionInWorkArea();
    }

    internal string OfferedUrl { get; private set; }

    internal bool Accepted { get; private set; }

    internal static ClipboardCapturePopup? Current => _current;

    /// <summary>
    /// Shows the offer and completes with true when the user accepts. If an offer is
    /// already open, updates it with the new URL, cancels the superseded offer, and
    /// returns the new offer task.
    /// </summary>
    public static Task<bool> OfferAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return Task.FromResult(false);

        if (_current is not null && !_current._closed)
        {
            return _current.UpdateOffer(url);
        }

        var popup = new ClipboardCapturePopup(url);
        _current = popup;
        popup.Show();
        return popup._result.Task;
    }

    public Task<bool> UpdateOffer(string newUrl)
    {
        // Cancel the prior offer so the old URL is superseded and not queued
        var oldResult = _result;
        _result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        oldResult.TrySetResult(false);

        OfferedUrl = newUrl;
        NameText.Text = Describe(newUrl);
        UrlText.Text = newUrl;
        UrlText.ToolTip = newUrl;
        _remainingSeconds = 8;
        if (!App.SmokeMode && !_isPaused)
        {
            CountdownText.Text = $"Auto-closing in {_remainingSeconds}s";
        }
        return _result.Task;
    }

    private void StartTimer()
    {
        if (App.SmokeMode)
        {
            CountdownText.Text = "";
            return;
        }

        _remainingSeconds = 8;
        CountdownText.Text = $"Auto-closing in {_remainingSeconds}s";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            if (_isPaused || _closed) return;
            _remainingSeconds--;
            if (_remainingSeconds <= 0)
            {
                _timer.Stop();
                Reject();
            }
            else
            {
                CountdownText.Text = $"Auto-closing in {_remainingSeconds}s";
            }
        };
        _timer.Start();
    }

    private void OnPopupMouseEnter(object sender, MouseEventArgs e)
    {
        _isPaused = true;
        if (!App.SmokeMode && !_closed)
        {
            CountdownText.Text = "Auto-close paused";
        }
    }

    private void OnPopupMouseLeave(object sender, MouseEventArgs e)
    {
        _isPaused = false;
        if (!App.SmokeMode && !_closed)
        {
            CountdownText.Text = $"Auto-closing in {_remainingSeconds}s";
        }
    }

    // Bottom-right corner of the primary work area, clamped so a small screen
    // or a large DPI scale can never push the offer under the taskbar or off
    // screen. WorkArea is in device-independent units, the same space as
    // Window.Left/Top.
    private void PositionInWorkArea()
    {
        var area = SystemParameters.WorkArea;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        const double margin = 12;
        Left = Math.Max(area.Left, area.Right - width - margin);
        Top = Math.Max(area.Top, area.Bottom - height - margin);
    }

    private static string Describe(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var name = Path.GetFileName(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(name)) return Uri.UnescapeDataString(name);
            if (!string.IsNullOrWhiteSpace(uri.Host)) return uri.Host;
        }
        return url;
    }

    internal void Accept() => Complete(true);

    internal void Reject() => Complete(false);

    private void Complete(bool accepted)
    {
        if (_closed) return;
        _closed = true;
        _timer?.Stop();
        Accepted = accepted;
        _result.TrySetResult(accepted);
        Close();
    }

    // Enter accepts and Esc rejects whenever the popup has keyboard focus
    // (ShowActivated=false means it only gets focus after a click).
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Accept();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Reject();
            e.Handled = true;
        }
    }

    internal void HandleKey(Key key)
    {
        if (key == Key.Enter) Accept();
        else if (key == Key.Escape) Reject();
    }

    private void OnOk(object sender, RoutedEventArgs e) => Accept();

    private void OnCancel(object sender, RoutedEventArgs e) => Reject();

    private void OnIgnoreSite(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(OfferedUrl, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            SiteExcludedHook?.Invoke(uri.Host);
        }
        Reject();
    }

    // A system close (Alt+F4, taskbar) is a rejection, never an implicit
    // download. The result source is single-shot, so an explicit choice that
    // already completed it wins.
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _timer?.Stop();
        _result.TrySetResult(false);
        if (ReferenceEquals(_current, this)) _current = null;
        base.OnClosed(e);
    }
}
