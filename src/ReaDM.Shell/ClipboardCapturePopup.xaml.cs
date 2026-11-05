using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace ReaDM.Shell;

// Lightweight clipboard offer: IDM asks before taking a clipboard URL, so the
// monitor awaits a real OK/Cancel decision instead of silently opening the
// modal File Info dialog. The window never activates itself and stays topmost,
// because a copy can happen in the middle of typing somewhere else. Only one
// offer may exist at a time; the monitor also awaits the result before its next
// tick, so offers cannot stack.
public partial class ClipboardCapturePopup : Window
{
    private static ClipboardCapturePopup? _current;

    private readonly TaskCompletionSource<bool> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closed;

    private ClipboardCapturePopup(string url)
    {
        InitializeComponent();
        OfferedUrl = url;
        NameText.Text = Describe(url);
        UrlText.Text = url;
        UrlText.ToolTip = url;
        Loaded += (_, _) => PositionInWorkArea();
        ContentRendered += (_, _) => PositionInWorkArea();
    }

    internal string OfferedUrl { get; }

    internal bool Accepted { get; private set; }

    internal static ClipboardCapturePopup? Current => _current;

    /// <summary>
    /// Shows the offer and completes with true when the user accepts. Returns
    /// false immediately when another offer is already open or the URL is
    /// blank; the caller keeps its dedupe guard either way.
    /// </summary>
    public static Task<bool> OfferAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || _current is not null)
            return Task.FromResult(false);

        var popup = new ClipboardCapturePopup(url);
        _current = popup;
        popup.Show();
        return popup._result.Task;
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
        Accepted = accepted;
        _closed = true;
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

    // A system close (Alt+F4, taskbar) is a rejection, never an implicit
    // download. The result source is single-shot, so an explicit choice that
    // already completed it wins.
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _result.TrySetResult(false);
        if (ReferenceEquals(_current, this)) _current = null;
        base.OnClosed(e);
    }
}
