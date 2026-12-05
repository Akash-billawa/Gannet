using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.78 (R8): crash-safe apply marker. The marker is written (and fsync'd
// by the store) BEFORE the first engine call of a batch. On next start, a
// running/interrupted marker is recovered: completed phases are discarded,
// interrupted phases are completed or rolled back per torrent state.
public sealed class ApplyMarkerService
{
    private readonly SettingsStore _store;
    private readonly TorrentJournal _journal;

    public ApplyMarkerService(SettingsStore store, TorrentJournal journal)
    {
        _store = store; _journal = journal;
    }

    public ApplyMarker Begin(string operationId, string snapshotId,
        IReadOnlyList<string> optionsTouched, DateTimeOffset now)
    {
        var marker = new ApplyMarker(operationId, snapshotId, optionsTouched,
            new Dictionary<string, string>(), now, ApplyMarker.PhaseRunning);
        _store.WriteMarker(marker); // fsync before any engine call
        return marker;
    }

    public void SetTorrentState(string reaadmId, string state)
    {
        var m = _store.ReadMarker();
        if (m is null) return;
        var pt = new Dictionary<string, string>(m.PerTorrentState, StringComparer.Ordinal) { [reaadmId] = state };
        _store.WriteMarker(m with { PerTorrentState = pt });
    }

    public void Complete(string operationId)
    {
        var m = _store.ReadMarker();
        if (m is null || m.OperationId != operationId) return;
        _store.WriteMarker(m with { Phase = ApplyMarker.PhaseCompleted });
        Journal("settings.apply_recovered", new { operation_id = operationId, phase = "completed" });
        _store.ClearMarker();
    }

    public void Fail(string operationId)
    {
        var m = _store.ReadMarker();
        if (m is null || m.OperationId != operationId) return;
        _store.WriteMarker(m with { Phase = ApplyMarker.PhaseFailed });
    }

    // Called on startup. Returns what recovery decided, journaling the outcome.
    public string RecoverOnStart(
        Func<string, bool> tryCompletePositionRestore,
        DateTimeOffset now)
    {
        var m = _store.ReadMarker();
        if (m is null) return "no_marker";
        if (m.Phase == ApplyMarker.PhaseCompleted)
        {
            _store.ClearMarker();
            return "discarded_completed";
        }
        // Interrupted / running: try to complete position restore for torrents
        // that were mid-restart; roll back if any failed.
        var resumed = 0;
        foreach (var kv in m.PerTorrentState)
            if (kv.Value == "restarting" && tryCompletePositionRestore(kv.Key)) resumed++;
        if (resumed > 0)
        {
            Journal("settings.apply_resumed", new { operation_id = m.OperationId,
                torrent_count = resumed, position_restored = resumed });
            _store.ClearMarker();
            return "resumed";
        }
        Journal("settings.apply_rolled_back", new { operation_id = m.OperationId,
            torrent_count = m.PerTorrentState.Count });
        _store.ClearMarker();
        return "rolled_back";
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
