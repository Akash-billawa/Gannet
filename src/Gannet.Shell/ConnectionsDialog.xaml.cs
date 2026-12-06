using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Shell;

// Per-connection details: each engine segment shown with the worker (connection)
// serving it, its byte range, progress and status, refreshed twice a second
// while the dialog is open.
public partial class ConnectionsDialog : Window
{
    internal sealed record ConnectionRow(string Connection, string Segment, string Range,
        string Downloaded, string Remaining, string Status);

    private readonly DownloadRow _row;
    private readonly Func<IReadOnlyList<ConnectionSnapshot>> _provider;
    private readonly DispatcherTimer _timer;
    private long _lastBytes;

    public ConnectionsDialog(DownloadRow row, Func<IReadOnlyList<ConnectionSnapshot>> provider)
    {
        InitializeComponent();
        _row = row;
        _provider = provider;
        Title = $"Connections - {row.FileNameText}";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    internal int RowCount => Grid.Items.Count;

    internal void Refresh()
    {
        var snapshots = _provider();
        HeaderText.Text = $"{_row.FileNameText} - {snapshots.Count(s => s.Status == SegmentStatus.Running)} active connection(s), {snapshots.Count} segment(s)";
        _lastBytes = snapshots.Sum(s => s.Downloaded);
        Grid.ItemsSource = snapshots
            .Select(s => new ConnectionRow(
                $"Conn {s.Connection}",
                $"Seg {s.Segment}",
                $"{s.Start:N0} - {s.End:N0}",
                Human(s.Downloaded),
                Human(s.Remaining),
                s.Status switch
                {
                    SegmentStatus.Running => "downloading",
                    SegmentStatus.Pending => "pending",
                    _ => "done"
                }))
            .ToList();
    }

    // Smoke helper: prove the data path independent of the refresh cadence.
    internal long LastSnapshotBytes => _lastBytes;

    private static string Human(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):F1} GB",
        >= 1024L * 1024 => $"{bytes / (1024d * 1024):F1} MB",
        >= 1024 => $"{bytes / 1024d:F1} KB",
        _ => $"{bytes} B"
    };

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
