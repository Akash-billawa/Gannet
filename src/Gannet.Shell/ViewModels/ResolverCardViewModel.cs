using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using Gannet.Core.Engine;
using Gannet.Core.Resolver;

namespace Gannet.Shell.ViewModels;

// TASK 0.73 (R8): read-mostly view model for the resolver card. Every string
// shown to the user passes through MagnetRedactor (no raw magnet / tracker
// query / passkey). The three buttons route through the resolver's Gate.
public sealed class ResolverRowViewModel
{
    public string ReaadmId { get; set; } = string.Empty;
    public string InfoHash { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string HoldReason { get; set; } = string.Empty;
    public string SampleAge { get; set; } = string.Empty;
    public string FollowMode { get; set; } = string.Empty;
    public string Deadline { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public bool CanRetry { get; set; }
    public bool CanContinue { get; set; }
    public bool CanOpenFolder { get; set; }
    public string ReaadmIdFull { get; set; } = string.Empty;
    public string Dir { get; set; } = string.Empty;
}

public sealed class ResolverCardViewModel
{
    private readonly MagnetResolver _resolver;
    private readonly ResolverStore _store;
    private readonly ResolverTimeoutTimer _timer;
    private readonly string _downloadDir;

    public ObservableCollection<ResolverRowViewModel> Rows { get; } = new();
    public string Status { get; private set; } = "Ready.";

    public ResolverCardViewModel(MagnetResolver resolver, string downloadDir)
    {
        _resolver = resolver;
        _store = resolver.Store;
        _timer = resolver.Timer;
        _downloadDir = downloadDir;
        Refresh();
        Status = $"{Rows.Count} magnet attempt(s) — {DateTime.Now:HH:mm:ss}";
    }

    public void Refresh()
    {
        Rows.Clear();
        foreach (var a in _store.All().OrderByDescending(x => x.first_seen))
        {
            var d = _timer.Get(a.reaadm_id);
            Rows.Add(new ResolverRowViewModel
            {
                ReaadmIdFull = a.reaadm_id,
                ReaadmId = a.reaadm_id.Length > 18 ? a.reaadm_id[..18] + "…" : a.reaadm_id,
                InfoHash = string.IsNullOrEmpty(a.infohash) ? "[invalid]" : a.infohash[..Math.Min(12, a.infohash.Length)],
                State = a.State.Badge(),
                Source = MagnetRedactor.Redact(a.source ?? "—"),
                HoldReason = MagnetRedactor.Redact(a.hold_reason),
                SampleAge = "as of " + a.last_attempt.ToString("HH:mm:ss") + "Z",
                FollowMode = a.follow_mode,
                Deadline = a.deadline_ts?.ToString("HH:mm:ss") ?? "—",
                Evidence = MagnetRedactor.Redact(a.magnet_redacted + "  dir=" + _downloadDir),
                CanRetry = a.State == MagnetResolverState.Parked,
                CanContinue = a.State == MagnetResolverState.Parked && a.hold_reason == "metadata_cache_failed",
                CanOpenFolder = Directory.Exists(_downloadDir),
                Dir = _downloadDir
            });
        }
        // Deliberately do NOT overwrite Status: action results (errors, gate
        // refusals) must remain visible until the next explicit action.
    }

    // Resolve an input. When given an HTTP(S) URL to a .torrent, the bytes are
    // fetched as the metadata source (fixture/offline swarm equivalent). A raw
    // magnet with no URL enters Resolving and can be Parked by the deadline.
    public string Resolve(string input, TorrentLinkFollowMode mode)
    {
        try
        {
            var magnet = input.Trim();
            var hash = MagnetRedactor.InfoHashOnly(magnet);
            if (hash is null && !(magnet.StartsWith("http://") || magnet.StartsWith("https://")))
            {
                var bad = _resolver.Accept(magnet, mode, _downloadDir);
                return "Rejected: " + bad.error_code;
            }

            byte[]? bytes = null;
            if (magnet.StartsWith("http://") || magnet.StartsWith("https://"))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                bytes = http.GetByteArrayAsync(magnet).GetAwaiter().GetResult();
                var fromUrl = MagnetRedactor.InfoHashOnly(TorrentPreview.Parse(bytes).InfoHashHex);
                if (fromUrl is not null) magnet = "magnet:?xt=urn:btih:" + fromUrl;
            }

            var attempt = _resolver.Accept(magnet, mode, _downloadDir);
            _resolver.BeginResolving(attempt.reaadm_id);
            if (bytes is not null)
            {
                if (_resolver.OnMetadataResolved(attempt.reaadm_id, bytes, "engine_save", DateTimeOffset.UtcNow))
                {
                    _resolver.RecordScannerCheckpoint(attempt.reaadm_id, DateTimeOffset.UtcNow);
                    var d = _resolver.RequestRelease(attempt.reaadm_id, DateTimeOffset.UtcNow);
                    Status = d.Allowed ? "Released (gate allowed)." : "Held: " + d.Reason;
                }
                else Status = "Parked: metadata_cache_failed";
            }
            else Status = "Resolving (deadline " + attempt.deadline_ts?.ToString("HH:mm:ss") + "Z)";
            Refresh();
            return Status;
        }
        catch (Exception ex)
        {
            Status = "Error: " + MagnetRedactor.Redact(ex.Message);
            Refresh();
            return Status;
        }
    }

    public string Retry(string reaadmId)
    {
        var d = _resolver.Retry(reaadmId, DateTimeOffset.UtcNow);
        Refresh();
        return d.Allowed ? "Retry allowed." : "Retry refused: " + d.Reason;
    }

    public string ContinueWithoutCache(string reaadmId)
    {
        var d = _resolver.ContinueWithoutCache(reaadmId, DateTimeOffset.UtcNow);
        Refresh();
        return d.Allowed ? "Scanned (override allowed)." : "Override refused: " + d.Reason;
    }

    public void FireTimeout(string reaadmId)
    {
        _resolver.FireTimeout(reaadmId, DateTimeOffset.UtcNow.AddSeconds(601));
        Refresh();
    }
}
