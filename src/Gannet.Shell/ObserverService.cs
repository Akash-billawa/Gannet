using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Identity;
using Gannet.Core.Journal;
using Gannet.Core.Observer;

namespace Gannet.Shell;

// TASK 0.72 (Phase E wiring): bridges the Shell row lifecycle into the Core
// Observer/Journal. Read-only with respect to the engine: it records events,
// never pauses/resumes/heals. Pause/resume buttons still work; this service
// journals them.
internal sealed class ObserverService : IDisposable
{
    private readonly TorrentJournal _journal;
    private readonly TorrentObserver _observer;
    private readonly TorrentIdentityMap _identity = new();

    public ObserverService()
    {
        var path = Path.Combine(ProfileRoot.Root, "journal", "observer-journal.db");
        _journal = new TorrentJournal(path);
        _observer = new TorrentObserver(_journal, _identity);
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            // Delayed background retention: startup (including the first
            // RecordAdded calls on the UI thread) must never wait on prune
            // or VACUUM of an oversized journal. Failures are non-fatal.
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            try { _journal.PruneRetention(); } catch { }
        });
    }

    public string JournalPath => _journal.Path;

    public void RecordAdded(string reaadmId, string name, string? gid = null, string? infohash = null)
    {
        _identity.Bind(reaadmId, gid ?? string.Empty);
        _journal.Append(JournalEvent.Create("torrent.added", reaadmId, gid,
            actor: "user", evidence: new { name, infohash },
            idempotencyKey: "added:" + reaadmId));
        _observer.ReconcileOnStartup(reaadmId, gid ?? string.Empty, "Queued");
    }

    public void RecordPaused(string reaadmId, string? gid)
        => _journal.Append(JournalEvent.Create("paused", reaadmId, gid,
            actor: "user", evidence: new { by = "user" }));

    public void RecordResumed(string reaadmId, string? gid)
        => _journal.Append(JournalEvent.Create("resumed", reaadmId, gid, actor: "user"));

    public void RecordState(string reaadmId, string? gid, string state, string reason)
        => _observer.OnNotification(reaadmId, gid ?? string.Empty,
            state.Equals("Seeding", StringComparison.OrdinalIgnoreCase) ? "onBtDownloadComplete" : "onDownloadStart");

    public void Dispose() => _journal.Dispose();
}
