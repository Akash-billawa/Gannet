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

// TASK 0.58 (Feature F17 / C2, spec - "Peer and Tracker Inspector UI",
// Page 4 / 8 / 14 / 18 / 20 / 23 + AT-10): a read-only, live surface for one
// torrent row. Two lists: the connected peers (from aria2.getPeers for the
// live GID; empty offline) and the effective announce tiers (from
// bittorrent.announceList; descriptor-computed offline), with DHT/PEX/LPD
// discovery status for the row, a private badge for private torrents, a
// 1.5-second auto-refresh timer and zero health dots anywhere.
public partial class TorrentInspectorDialog : Window
{
    private readonly DownloadRow _row;
    private readonly TorrentSettings _settings;
    private readonly Func<Task>? _addTrackers;
    private readonly DispatcherTimer _refreshTimer;
    private bool _refreshing;
    private bool _closed;

    public TorrentInspectorDialog(DownloadRow row, TorrentSettings settings, Func<Task>? addTrackers = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(settings);
        _row = row;
        _settings = settings;
        _addTrackers = addTrackers;
        InitializeComponent();

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync();

        Loaded += async (_, _) =>
        {
            RefreshButton.Focus();
            // Static header - set once; values never change while open.
            HeaderText.Text = string.IsNullOrWhiteSpace(_row.FileNameText)
                ? Strings.GetOr("inspector-unnamed-torrent", "(unnamed torrent)")
                : _row.FileNameText;
            InfoHashText.Text = string.IsNullOrWhiteSpace(_row.TorrentInfoHash)
                ? "infoHash: " + Strings.GetOr("inspector-unknown-paren", "(unknown)")
                : "infoHash: " + _row.TorrentInfoHash;
            PrivateBadge.Visibility = _row.TorrentIsPrivate ? Visibility.Visible : Visibility.Collapsed;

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

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
        => await RefreshAsync().ConfigureAwait(true);

    private async void OnAddTrackersClick(object sender, RoutedEventArgs e)
    {
        if (_row.TorrentIsPrivate || _addTrackers is null) return;
        await _addTrackers().ConfigureAwait(true);
        // The tier list may have changed underneath us - re-read it.
        await RefreshAsync().ConfigureAwait(true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private async Task RefreshAsync()
    {
        if (_closed || _refreshing) return;
        _refreshing = true;
        try
        {
            var snapshot = await BuildSnapshotAsync().ConfigureAwait(true);
            Render(snapshot);
        }
        catch
        {
            // The live surface must never crash the host; show a stale note.
            SwarmSummaryText.Text = Strings.GetOr("inspector-swarm-unavailable",
                "Connected peers: (unavailable) · Effective tiers: (unavailable)");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task<TorrentInspectorSnapshot> BuildSnapshotAsync()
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

        var tiers = await TorrentDiagnosticsCollector.CollectEffectiveTiersAsync(_row, _settings)
            .ConfigureAwait(true);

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

    private void Render(TorrentInspectorSnapshot snapshot)
    {
        // Header summary lines.
        DiscoveryStatusText.Text =
            $"DHT: {snapshot.DhtStatus} · PEX: {snapshot.PexStatus} · LPD: {snapshot.LpdStatus}";
        SwarmSummaryText.Text = Strings.IsReady
            ? Strings.Format("inspector-swarm-summary",
                snapshot.ConnectedPeerCount, snapshot.SeederCount, snapshot.EffectiveTiers.Count)
            : string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Connected peers: {snapshot.ConnectedPeerCount} (Seeders: {snapshot.SeederCount}) · Effective tiers: {snapshot.EffectiveTiers.Count}");

        // Peers list (or the empty state).
        PeersList.Items.Clear();
        if (snapshot.Peers.Count == 0)
        {
            PeersList.Visibility = Visibility.Collapsed;
            PeersEmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            PeersList.Visibility = Visibility.Visible;
            PeersEmptyText.Visibility = Visibility.Collapsed;
            foreach (var peer in snapshot.Peers)
            {
                PeersList.Items.Add(TorrentPeerInspector.FormatPeerLine(peer));
            }
        }

        // Tier list (passkey tokens redacted for display; never a health dot).
        TrackersList.Items.Clear();
        if (snapshot.EffectiveTiers.Count == 0)
        {
            TrackersList.Items.Add(Strings.GetOr("inspector-no-effective-tiers", "(no effective announce tiers)"));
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
                TrackersList.Items.Add(Strings.IsReady
                    ? Strings.Format("inspector-tier-line", i + 1, tierUrls)
                    : $"Tier {i + 1}: {tierUrls}");
            }
        }
    }
}
