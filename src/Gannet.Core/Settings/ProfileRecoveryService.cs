using System;
using Microsoft.Data.Sqlite;
using Gannet.Core.Journal;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R5): crash-safe profile-switch recovery. A single persisted
// row tracks the switch phase so a kill -9 mid-switch can be converged on next
// start. Phases: Started -> Snapshotted -> Applied -> Completed. Recovery is
// conservative: with no snapshot the active profile is rolled back; with a
// snapshot and engine calls completed the switch is marked recovered.
public enum ProfileSwitchPhase { None = 0, Started = 1, Snapshotted = 2, Applied = 3, Completed = 4 }

public sealed record ProfileRecoveryOutcome(string Action, string Phase, string OperationId);

public sealed class ProfileRecoveryService : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;
    private readonly TorrentJournal? _journal;

    public ProfileRecoveryService(string dbPath, TorrentJournal? journal = null)
    { _dbPath = dbPath; _journal = journal; }

    private void Open()
    {
        lock (_gate)
        {
            if (_conn is not null) return;
            var dir = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            _conn = new SqliteConnection($"Data Source={_dbPath}");
            _conn.Open();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS profile_recovery (
  id INTEGER PRIMARY KEY CHECK(id=1), operation_id TEXT NOT NULL,
  from_profile TEXT NOT NULL, to_profile TEXT NOT NULL,
  phase INTEGER NOT NULL, snapshot_id TEXT, options_json TEXT NOT NULL,
  updated_unix TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
        }
    }

    public void Begin(string opId, string from, string to, string optionsJson, DateTimeOffset now)
        => Write(opId, from, to, ProfileSwitchPhase.Started, null, optionsJson, now);

    public void MarkSnapshotted(string opId, string snapshotId, string optionsJson, DateTimeOffset now)
    {
        var r = Read();
        if (r is null || r.OpId != opId) return;
        Write(opId, r.From, r.To, ProfileSwitchPhase.Snapshotted, snapshotId, optionsJson, now);
    }

    public void MarkApplied(string opId, DateTimeOffset now)
    {
        var r = Read();
        if (r is null || r.OpId != opId) return;
        Write(opId, r.From, r.To, ProfileSwitchPhase.Applied, r.SnapshotId, r.OptionsJson, now);
    }

    public void Complete(string opId, DateTimeOffset now)
    {
        var r = Read();
        if (r is null || r.OpId != opId) return;
        Write(opId, r.From, r.To, ProfileSwitchPhase.Completed, r.SnapshotId, r.OptionsJson, now);
    }

    private sealed record Row(string OpId, string From, string To, ProfileSwitchPhase Phase, string? SnapshotId, string OptionsJson);

    private Row? Read()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT operation_id,from_profile,to_profile,phase,snapshot_id,options_json FROM profile_recovery WHERE id=1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            string? snap = r.IsDBNull(4) ? null : r.GetString(4);
            return new Row(r.GetString(0), r.GetString(1), r.GetString(2), (ProfileSwitchPhase)r.GetInt32(3), snap, r.GetString(5));
        }
    }

    private void Write(string opId, string from, string to, ProfileSwitchPhase phase, string? snapshotId, string optionsJson, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO profile_recovery(id,operation_id,from_profile,to_profile,phase,snapshot_id,options_json,updated_unix)
VALUES(1,$op,$f,$t,$ph,$snap,$opts,$u)
ON CONFLICT(id) DO UPDATE SET operation_id=excluded.operation_id, from_profile=excluded.from_profile,
to_profile=excluded.to_profile, phase=excluded.phase, snapshot_id=excluded.snapshot_id,
options_json=excluded.options_json, updated_unix=excluded.updated_unix";
            cmd.Parameters.AddWithValue("$op", opId);
            cmd.Parameters.AddWithValue("$f", from);
            cmd.Parameters.AddWithValue("$t", to);
            cmd.Parameters.AddWithValue("$ph", (int)phase);
            cmd.Parameters.AddWithValue("$snap", (object?)snapshotId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$opts", optionsJson);
            cmd.Parameters.AddWithValue("$u", now.ToUnixTimeSeconds().ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public void Clear()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM profile_recovery WHERE id=1";
            cmd.ExecuteNonQuery();
        }
    }

    // Converge an interrupted switch on startup.
    // restoreSnapshot returns true if the snapshot was restored successfully.
    public ProfileRecoveryOutcome RecoverOnStart(
        Func<string, bool> restoreSnapshot,
        Action<string> setActive,
        DateTimeOffset now)
    {
        var r = Read();
        if (r is null || r.Phase == ProfileSwitchPhase.None)
            return new ProfileRecoveryOutcome("no_marker", "none", "");

        ProfileRecoveryOutcome outcome;
        if (r.Phase == ProfileSwitchPhase.Completed)
        {
            // Switch finished; crash happened only during cleanup. Mark recovered.
            Clear();
            outcome = new ProfileRecoveryOutcome("recovered", "completed", r.OpId);
        }
        else if (r.Phase == ProfileSwitchPhase.Started)
        {
            // No snapshot and no engine calls were made — nothing to undo but
            // re-assert the original active profile defensively.
            setActive(r.From);
            Clear();
            outcome = new ProfileRecoveryOutcome("rolled_back", "started", r.OpId);
        }
        else if (r.Phase == ProfileSwitchPhase.Snapshotted)
        {
            var ok = restoreSnapshot(r.SnapshotId ?? "");
            setActive(r.From);
            Clear();
            outcome = new ProfileRecoveryOutcome(ok ? "rolled_back" : "rollback_failed", "snapshotted", r.OpId);
        }
        else
        {
            // Applied: engine calls finished. If a snapshot exists the switch is
            // a success — mark recovered. Applied-but-no-snapshot is inconsistent,
            // so roll the active profile back conservatively.
            if (r.SnapshotId is not null)
            {
                Clear();
                outcome = new ProfileRecoveryOutcome("recovered", "applied", r.OpId);
            }
            else
            {
                setActive(r.From);
                Clear();
                outcome = new ProfileRecoveryOutcome("rolled_back", "applied_no_snapshot", r.OpId);
            }
        }

        _journal?.Append(JournalEvent.Create("settings.profile_recovered",
            evidence: new { operation_id = outcome.OperationId, action = outcome.Action, phase = outcome.Phase }));
        return outcome;
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
