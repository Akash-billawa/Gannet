using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Queue;

namespace Gannet.Shell;

// TASK 0.77: queue stack host. Read-only engine snapshot; every mutation is
// journaled and routed through the Gate at the Shell boundary.
public sealed class QueueService : IDisposable
{
    private readonly TorrentJournal _journal;

    public QueueService()
    {
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        Repository = new QueueRepository(Path.Combine(ProfileRoot.Root, "queue.db"));
        Store = new QueueStore(Repository, _journal);
        Pins = new PinManager(Store, _journal);
        Restorer = new PositionRestorer(Store, _journal);
        Reconciler = new QueueReconciler(Store, _journal);
    }

    public QueueRepository Repository { get; }
    public QueueStore Store { get; }
    public PinManager Pins { get; }
    public PositionRestorer Restorer { get; }
    public QueueReconciler Reconciler { get; }

    public IReadOnlyList<QueueRow> Ordered() => Pins.ScoreSort(Store.All());

    // TASK 0.77 / DP-77-01: single integration point after every successful
    // unpause. Ensures a queue row exists, then restores the persisted position
    // via the real engine and verifies tellWaiting order.
    public bool RestoreAfterResume(string reaadmId, string gid)
    {
        try
        {
            if (Store.Get(reaadmId) is null)
                Store.Add(reaadmId, Gannet.Core.Queue.QueueLane.normal, 5, Store.NextPosition());
            return Restorer.Restore(reaadmId, gid,
                (g, pos) =>
                {
                    try
                    {
                        var e = SharedAria2Engine.TryGet(); if (e is null) return false;
                        e.ChangePositionAsync(g, pos, "POS_SET").GetAwaiter().GetResult();
                        return true;
                    }
                    catch { return false; }
                },
                () =>
                {
                    try
                    {
                        var e = SharedAria2Engine.TryGet(); if (e is null) return new List<string>();
                        var node = e.TellWaitingAsync(0, 1000).GetAwaiter().GetResult();
                        if (node is System.Text.Json.Nodes.JsonArray arr)
                            return arr.Select(x => x?["gid"]?.GetValue<string>() ?? string.Empty).Where(x => x.Length > 0).ToList();
                    }
                    catch { }
                    return new List<string>();
                });
        }
        catch { return false; }
    }

    public int ReconcileOnStartup(IReadOnlyList<string> engineOrder)
        => Reconciler.Reconcile(engineOrder, (gid, pos) =>
        {
            try
            {
                var engine = SharedAria2Engine.TryGet();
                if (engine is null) return false;
                engine.ChangePositionAsync(gid, pos, "POS_SET").GetAwaiter().GetResult();
                return true;
            }
            catch { return false; }
        }, "reaadm_start");

    public void Dispose() { Repository.Dispose(); _journal.Dispose(); }
}
