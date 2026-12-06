using System.Collections.Concurrent;
using System.IO;
using System.Text.Json.Nodes;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Application-owned torrent notification coordinator. It registers GID → row
// work before adding jobs and keeps a single authenticated WebSocket listener
// for the shared engine.
//
// Payload completion and seeding are independent facts:
//   Event A (aria2.onBtDownloadComplete): payload verified complete; the row
//   stays out of Completed while the engine seeds (Seeding state), or moves to
//   Completed at once when seeding is not active (Don't seed, or seeding over).
//   Event B (aria2.onDownloadComplete): seeding over; the row moves to
//   Completed. Completion actions (sound, dialog, after-download action) fire
//   off the payload-completion edge in MainWindow.OnRefreshTick, exactly once
//   per payload-completion, for HTTP and torrent rows alike.
internal static class TorrentEngineCoordinator
{
    // TASK 0.68: Event B hook installed by DownloadManager (it owns the row
    // list and payload-file preservation policy).
    public static Action<DownloadRow>? SeedingCompleteHook { get; set; }

    private static readonly ConcurrentDictionary<string, Subscription> _subscriptions = new(StringComparer.OrdinalIgnoreCase);
    private static Aria2EngineNotification? _listener;
    private static readonly object _listenerGate = new();

    public static async Task EnsureListenerAsync(CancellationToken ct = default)
    {
        if (_listener is not null || _subscriptions.Count == 0) return;
        lock (_listenerGate)
        {
            if (_listener is not null) return;
            var engine = SharedAria2Engine.GetAsync(Gannet.Core.Engine.Aria2EngineRole.Torrent, ct);
            _listener = new Aria2EngineNotification(engine.GetAwaiter().GetResult());
            _listener.NotificationReceived += HandleNotification;
            _listener.ConnectionLost += _signal => { _ = Task.Run(ReconcileAmbiguousAsync); };
            _listener.Reconnected += _signal => { _ = Task.Run(ReconcileAmbiguousAsync); };
        }
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            await _listener.ConnectAsync(linked.Token).ConfigureAwait(false);
        }
        catch
        {
            _subscriptions.Clear();
            lock (_listenerGate)
            {
                _listener?.DisposeAsync();
                _listener = null;
            }
            throw;
        }
    }

    public static void Register(DownloadRow row, IReadOnlyList<Gannet.Core.Engine.TorrentFileInfo>? selectedFiles, long expectedPayloadSize)
    {
        if (string.IsNullOrWhiteSpace(row.Aria2Gid)) return;
        _subscriptions[row.Aria2Gid] = new Subscription(row, selectedFiles, expectedPayloadSize);
        _ = EnsureListenerAsync();
    }

    private static void HandleNotification(string method, JsonNode node)
    {
        var methodLower = method;
        if (!string.Equals(methodLower, "aria2.onBtDownloadComplete", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(methodLower, "aria2.onDownloadComplete", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var gid = node["params"]?[0]?[0]?.ToString();
        if (string.IsNullOrWhiteSpace(gid)) return;
        if (!_subscriptions.TryGetValue(gid, out var subscription)) return;

        _ = Task.Run(() => ReconcileAsync(gid, methodLower, subscription));
    }

    private static async Task ReconcileAsync(string gid, string method, Subscription subscription)
    {
        var row = subscription.Row;
        if (row.RunGeneration < 0) return;
        Aria2Engine engine;
        try { engine = await SharedAria2Engine.GetAsync().ConfigureAwait(false); }
        catch { return; }

        JsonNode? statusNode;
        try { statusNode = await engine.TellStatusAsync(gid).ConfigureAwait(false); }
        catch
        {
            // Notification may have raced with job completion/removal.
            statusNode = null;
        }

        var verify = BitTorrentDownloader.VerifyPayloadSelection(row.TargetPath,
            subscription.ExpectedPayloadSize, subscription.SelectedFiles);
        if (verify.Completed && TorrentControlMarkers.GetControlState(row.TargetPath, row.TorrentRootFolder) != TorrentControlState.Absent)
        {
            // D-031: the control artefact proves the engine never finished; a
            // size-based pass proves nothing about piece integrity. Decline
            // completion; the notification/polling reconcile stays honest.
            verify = new BitTorrentDownloader.Result(false,
                "Payload carries an aria2 control file; job never finished.", verify.WrittenBytes);
        }

        var isBtComplete = string.Equals(method, "aria2.onBtDownloadComplete", StringComparison.OrdinalIgnoreCase);
        // Engine seeding fact at the moment of the event. seeder==true means
        // aria2 keeps seeding after the payload completed. When the status is
        // unreadable, stay in Seeding and let the final event/polling
        // reconcile it (spec: notifications are signals, not proof).
        var seederKnown = statusNode?["seeder"] is JsonNode
            && bool.TryParse(statusNode["seeder"]!.ToString(), out _);
        var seeder = statusNode?["seeder"]?.ToString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;

        if (isBtComplete)
        {
            var action = TorrentCompletionDecision.OnPayloadComplete(
                verify.Completed, seeder, seederKnown, DownloadManager.TorrentSeedingConfigured(row));
            switch (action)
            {
                case TorrentCompletionTransition.PayloadVerificationFailed:
                    row.SetTerminated(DownloadState.Error,
                        verify.Error ?? "Torrent payload verification failed.");
                    return;
                case TorrentCompletionTransition.StaySeeding:
                    RecordPayloadComplete(row, verify, seeding: true);
                    return;
                default:
                    // Don't-seed (or seeding already over at the event instant).
                    RecordPayloadComplete(row, verify, seeding: false);
                    row.SeedingActive = false;
                    row.SeedingStopped = true;
                    row.SetTerminated(DownloadState.Completed);
                    return;
            }
        }

        // Event B: aria2.onDownloadComplete — payload complete AND seeding over.
        if (row.PayloadCompleteAtUtc is null && !verify.Completed)
        {
            row.SetTerminated(DownloadState.Error,
                verify.Error ?? "Torrent payload verification failed.");
            return;
        }
        DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
        if (row.PayloadCompleteAtUtc is null)
        {
            row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
            DownloadManager.AuditPayloadComplete(row, seeding: false);
        }
        row.SeedingActive = false;
        row.SeedingStopped = true;
        if (row.State != DownloadState.Completed) row.SetTerminated(DownloadState.Completed);
        SeedingCompleteHook?.Invoke(row);
    }

    // Targeted reconciliation for D-005: after a notification-channel dropout,
    // ask the engine about every subscribed job whose payload-complete state is
    // ambiguous, and recover the payload-completion transition via the same
    // helper a live notification would reach. Nothing is fabricated: jobs the
    // engine no longer reports are left alone.
    // Test-only evidence trace (see Aria2EngineNotification.Evidence).
    private static void FaultEvidence(string line)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GANNET_FAULT_WS_DROP_ON_EVENT"))) return;
        var path = Path.Combine(Path.GetTempPath(), $"gannet-fault-evidence-{Environment.ProcessId}.log");
        ShellDiagnosticLog.Default.Append(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }

    private static async Task ReconcileAmbiguousAsync()
    {
        try
        {
            var ambiguous = _subscriptions.Values
                .Where(s => s.Row.PayloadCompleteAtUtc is null)
                .ToList();
            FaultEvidence($"reconcile-scan ambiguous={ambiguous.Count}");
            if (ambiguous.Count == 0) return;
            Aria2Engine engine;
            try { engine = await SharedAria2Engine.GetAsync().ConfigureAwait(false); }
            catch { return; }
            foreach (var subscription in ambiguous)
            {
                var gid = subscription.Row.Aria2Gid;
                if (string.IsNullOrWhiteSpace(gid)) continue;
                JsonNode? statusNode = null;
                try { statusNode = await engine.TellStatusAsync(gid).ConfigureAwait(false); }
                catch { }
                var engineStatus = statusNode?["status"]?.ToString()?.ToLowerInvariant();
                var seeder = statusNode?["seeder"]?.ToString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
                FaultEvidence($"reconcile gid={gid} engineStatus={engineStatus ?? "<unreadable>"} seeder={seeder}");
                if (engineStatus == "complete")
                {
                    await ReconcileAsync(gid, "aria2.onDownloadComplete", subscription).ConfigureAwait(false);
                }
                else if (engineStatus == "active" && seeder)
                {
                    await ReconcileAsync(gid, "aria2.onBtDownloadComplete", subscription).ConfigureAwait(false);
                }
                // Engine no longer reports the job, or reports insufficient
                // information: do NOT fabricate a Completed state. The row stays
                // as it is; the polling path reconciles payload completion
                // independently. D-007 covers full startup reconciliation.
            }
        }
        catch
        {
            // Reconnect recovery is best-effort; a failure here must not crash the listener.
        }
    }

    private static void RecordPayloadComplete(DownloadRow row, BitTorrentDownloader.Result verify, bool seeding)
    {
        row.NoteProgress(verify.WrittenBytes, verify.WrittenBytes);
        DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
        if (row.PayloadCompleteAtUtc is null)
        {
            row.PayloadCompleteAtUtc = DateTimeOffset.UtcNow;
            DownloadManager.AuditPayloadComplete(row, seeding);
        }
        row.SeedingActive = seeding;
        row.SeedingStopped = !seeding;
        if (seeding)
        {
            // Preserve the row; accurate Seeding presentation while the
            // engine uploads. Never present it as fully finished yet.
            row.SetTorrentSeeding();
        }
    }

    private sealed record Subscription(DownloadRow Row, IReadOnlyList<Gannet.Core.Engine.TorrentFileInfo>? SelectedFiles, long ExpectedPayloadSize);
}
