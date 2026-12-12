using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Modeless, read-only torrent drawer. Replaces the modal peer/tracker-only
// inspector with four tabs backed by the same data sources: the row's live
// tellStatus telemetry, aria2.getPeers, and the descriptor/persisted file list.
// It never writes engine state; the only action is the existing row-scoped
// Add trackers flow.
public partial class TorrentDetailsWindow : Window
{
    private readonly DownloadRow _row;
    private readonly TorrentSettings _settings;
    private readonly Func<Task>? _addTrackers;
    private readonly DispatcherTimer _refreshTimer;
    private bool _refreshing;
    private bool _refreshPending;
    private bool _closed;
    private bool _tiersLoaded;
    private IReadOnlyList<IReadOnlyList<string>> _tiers = Array.Empty<IReadOnlyList<string>>();
    private IReadOnlyList<string> _peerLines = Array.Empty<string>();
    private IReadOnlyList<string> _trackerLines = Array.Empty<string>();
    private IReadOnlyList<DetailsFile> _files = Array.Empty<DetailsFile>();

    private const int FilesTabIndex = 1;
    private const int TrackersTabIndex = 2;
    private const int PeersTabIndex = 3;

    public TorrentDetailsWindow(DownloadRow row, TorrentSettings settings, Func<Task>? addTrackers = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(settings);
        _row = row;
        _settings = settings;
        _addTrackers = addTrackers;
        InitializeComponent();

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync();
        // Live data follows the tab the user is reading; switching tabs refreshes
        // that tab immediately instead of waiting for the next tick (or the button).
        DetailsTabs.SelectionChanged += (_, _) =>
        {
            if (IsLoaded) _ = RefreshAsync();
        };

        Loaded += async (_, _) =>
        {
            RefreshButton.Focus();
            var addEnabled = !_row.TorrentIsPrivate;
            AddTrackersButton.IsEnabled = addEnabled;
            AddTrackersButton.ToolTip = addEnabled
                ? Strings.GetOr("inspector-add-trackers-tooltip", "Add tracker announce URLs to this torrent")
                : Strings.GetOr("inspector-private-no-tracker-overrides", "Private torrents do not receive tracker overrides.");
            await RefreshAsync().ConfigureAwait(true);
            _refreshTimer.Start();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _refreshTimer.Stop();
        };
    }

    // The Refresh button stays as an explicit escape hatch: it re-reads every
    // backing source, not just the visible tab.
    private async void OnRefreshClick(object sender, RoutedEventArgs e)
        => await RefreshAsync(force: true).ConfigureAwait(true);

    private async void OnAddTrackersClick(object sender, RoutedEventArgs e)
    {
        if (_row.TorrentIsPrivate || _addTrackers is null) return;
        await _addTrackers().ConfigureAwait(true);
        await RefreshAsync(force: true).ConfigureAwait(true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static int CurrentTabIndexOf(TabControl tabs) => tabs.SelectedIndex < 0 ? 0 : tabs.SelectedIndex;

    private async Task RefreshAsync(bool force = false)
    {
        if (_closed) return;
        if (_refreshing)
        {
            // A tab switch during a tick must not be swallowed: re-run after it.
            _refreshPending = true;
            return;
        }

        _refreshing = true;
        try
        {
            var tab = CurrentTabIndexOf(DetailsTabs);
            var showFiles = force || tab == FilesTabIndex;
            var showPeers = force || tab == PeersTabIndex;
            var showTrackers = force || tab == TrackersTabIndex;

            HeaderText.Text = string.IsNullOrWhiteSpace(_row.FileNameText)
                ? Strings.GetOr("inspector-unnamed-torrent", "(unnamed torrent)")
                : _row.FileNameText;
            InfoHashText.Text = string.IsNullOrWhiteSpace(_row.TorrentInfoHash)
                ? "infoHash: " + Strings.GetOr("inspector-unknown-paren", "(unknown)")
                : "infoHash: " + _row.TorrentInfoHash;
            PrivateBadge.Visibility = _row.TorrentIsPrivate ? Visibility.Visible : Visibility.Collapsed;

            // Announce tiers are row/settings-scoped and change only when the user
            // adds trackers, so they are read once and refreshed on the Trackers tab.
            if (showTrackers || !_tiersLoaded)
            {
                _tiers = await TorrentDiagnosticsCollector.CollectEffectiveTiersAsync(_row, _settings)
                    .ConfigureAwait(true);
                _tiersLoaded = true;
            }

            var snapshot = await BuildSnapshotAsync(_tiers).ConfigureAwait(true);
            RenderHeaderSummary(snapshot);
            RenderOverview();
            if (showPeers) RenderPeers(snapshot);
            if (showTrackers) RenderTrackers(snapshot);
            if (showFiles) RenderFiles(await BuildFilesAsync(snapshot.IsEngineAttached).ConfigureAwait(true));
        }
        catch
        {
            SwarmSummaryText.Text = Strings.GetOr("inspector-swarm-unavailable",
                "Connected peers: (unavailable) · Effective tiers: (unavailable)");
        }
        finally
        {
            _refreshing = false;
        }

        if (_refreshPending && !_closed)
        {
            _refreshPending = false;
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task<TorrentInspectorSnapshot> BuildSnapshotAsync(
        IReadOnlyList<IReadOnlyList<string>> tiers)
    {
        var engine = SharedAria2Engine.TryGet();
        var attached = engine is not null && !string.IsNullOrWhiteSpace(_row.Aria2Gid);

        IReadOnlyList<TorrentPeerEntry> peers = Array.Empty<TorrentPeerEntry>();
        if (attached)
        {
            try
            {
                var node = await engine!.GetPeersAsync(_row.Aria2Gid!).ConfigureAwait(false);
                if (node is not null)
                {
                    var parsed = JsonSerializer.Deserialize<JsonElement>(node.ToJsonString());
                    peers = TorrentPeerInspector.ParseGetPeersJson(parsed);
                }
            }
            catch { peers = Array.Empty<TorrentPeerEntry>(); }
        }

        var (dht, pex, lpd) = TorrentPeerInspector.BuildDiscoveryStatus(_settings, _row.TorrentIsPrivate);
        var seeders = peers.Count(p => p.IsSeeder);
        return new TorrentInspectorSnapshot(
            RowName: _row.FileNameText ?? string.Empty,
            InfoHash: _row.TorrentInfoHash ?? string.Empty,
            State: _row.State.ToString(),
            IsPrivate: _row.TorrentIsPrivate,
            IsEngineAttached: attached,
            ConnectedPeerCount: peers.Count,
            SeederCount: seeders,
            DhtStatus: dht,
            PexStatus: pex,
            LpdStatus: lpd,
            Peers: peers,
            EffectiveTiers: tiers);
    }

    private async Task<IReadOnlyList<DetailsFile>> BuildFilesAsync(bool attached)
    {
        var files = new List<DetailsFile>();
        if (attached)
        {
            try
            {
                var array = await SharedAria2Engine.TryGet()!.GetFilesAsync(_row.Aria2Gid!).ConfigureAwait(false);
                if (array is not null)
                {
                    foreach (var node in array)
                    {
                        if (node is null) continue;
                        var path = node["path"]?.ToString() ?? "";
                        if (path.Length == 0) continue;
                        _ = long.TryParse(node["length"]?.ToString(), out var length);
                        files.Add(new DetailsFile(path, FormatBytes(length)));
                    }
                }
            }
            catch { }
        }
        if (files.Count == 0 && _row.TorrentAllFiles is { Count: > 0 } persisted)
        {
            files.AddRange(persisted.Select(f => new DetailsFile(f.Path, FormatBytes(f.Length))));
        }
        return files;
    }

    private void RenderOverview()
    {
        StatusValue.Text = _row.StateLabel;
        SizeValue.Text = _row.SizeText;
        DownloadedValue.Text = FormatBytes(_row.Downloaded);
        UploadedValue.Text = FormatBytes(Math.Max(0, _row.PriorSessionUploadedBytes) + Math.Max(0, _row.TorrentUploadedBytes));
        RatioValue.Text = _row.TorrentRatioText;
        SeedGoalValue.Text = string.IsNullOrWhiteSpace(_row.TorrentSeedGoalText)
            ? Strings.GetOr("inspector-unknown-paren", "(unknown)")
            : _row.TorrentSeedGoalText;
        SwarmValue.Text = string.IsNullOrWhiteSpace(_row.TorrentSwarmText)
            ? Strings.GetOr("details-no-peers-yet", "No connected peers yet")
            : _row.TorrentSwarmText;
        SavePathValue.Text = string.IsNullOrWhiteSpace(_row.TargetPath)
            ? Strings.GetOr("inspector-unknown-paren", "(unknown)")
            : _row.TargetPath;
        AddedValue.Text = _row.StartedUtc?.ToLocalTime().ToString("g")
            ?? Strings.GetOr("inspector-unknown-paren", "(unknown)");
        TelemetryValue.Text = string.IsNullOrWhiteSpace(_row.TorrentTelemetryText)
            ? Strings.GetOr("details-no-live-telemetry", "No live telemetry yet")
            : _row.TorrentTelemetryText;
    }

    private void RenderHeaderSummary(TorrentInspectorSnapshot snapshot)
    {
        SwarmSummaryText.Text = Strings.IsReady
            ? Strings.Format("inspector-swarm-summary",
                snapshot.ConnectedPeerCount, snapshot.SeederCount, snapshot.EffectiveTiers.Count)
            : string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Connected peers: {snapshot.ConnectedPeerCount} (Seeders: {snapshot.SeederCount}) · Effective tiers: {snapshot.EffectiveTiers.Count}");
        DiscoveryStatusText.Text =
            $"DHT: {snapshot.DhtStatus} · PEX: {snapshot.PexStatus} · LPD: {snapshot.LpdStatus}";
    }

    private void RenderPeers(TorrentInspectorSnapshot snapshot)
    {
        var lines = snapshot.Peers.Select(TorrentPeerInspector.FormatPeerLine).ToList();
        PeersList.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PeersEmptyText.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ReplaceLines(PeersList, lines, ref _peerLines);
    }

    private void RenderTrackers(TorrentInspectorSnapshot snapshot)
    {
        var lines = new List<string>();
        if (snapshot.EffectiveTiers.Count == 0)
        {
            lines.Add(Strings.GetOr("inspector-no-effective-tiers", "(no effective announce tiers)"));
        }
        else
        {
            for (var i = 0; i < snapshot.EffectiveTiers.Count; i++)
            {
                var urls = snapshot.EffectiveTiers[i] ?? Array.Empty<string>();
                var redacted = urls
                    .Select(TorrentPeerInspector.RedactUrlForDisplay)
                    .Where(u => !string.IsNullOrWhiteSpace(u));
                var tierUrls = string.Join(", ", redacted);
                lines.Add(Strings.IsReady
                    ? Strings.Format("inspector-tier-line", i + 1, tierUrls)
                    : $"Tier {i + 1}: {tierUrls}");
            }
        }
        ReplaceLines(TrackersList, lines, ref _trackerLines);
    }

    // Rebuilding an unchanged list every tick would throw away the user's
    // selection and scroll position, so only touch the list when it changed.
    private static void ReplaceLines(ListBox list, IReadOnlyList<string> lines, ref IReadOnlyList<string> rendered)
    {
        if (lines.SequenceEqual(rendered)) return;
        rendered = lines;
        list.Items.Clear();
        foreach (var line in lines) list.Items.Add(line);
    }

    private void RenderFiles(IReadOnlyList<DetailsFile> files)
    {
        FilesEmptyText.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesGrid.Visibility = files.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (files.SequenceEqual(_files)) return;
        _files = files;
        FilesGrid.ItemsSource = files;
    }

    private static string FormatBytes(long value)
    {
        if (value <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return unit == 0 ? $"{size:0} B" : $"{size:0.0} {units[unit]}";
    }

    private sealed record DetailsFile(string Path, string Size);
}
