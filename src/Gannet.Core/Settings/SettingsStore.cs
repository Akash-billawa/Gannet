using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Settings;

// TASK 0.78 (F7 / R6/R7/R8): persistent store for the settings surface —
// global values with their source, try-for-a-while expiry, snapshots and the
// crash-safe apply marker. Additive SQLite in the journal directory, WAL.
public sealed class SettingsStore : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public SettingsStore(string dbPath) { _dbPath = dbPath; }

    public void Open()
    {
        lock (_gate)
        {
            if (_conn is not null) return;
            var dir = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            _conn = new SqliteConnection($"Data Source={_dbPath}");
            _conn.Open();
            using var pragma = _conn.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;";
            pragma.ExecuteNonQuery();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS global_settings (
  option TEXT PRIMARY KEY, value TEXT, source TEXT NOT NULL, read_back_at TEXT
);
CREATE TABLE IF NOT EXISTS try_state (
  key TEXT PRIMARY KEY, scope TEXT NOT NULL, original_value TEXT, temp_value TEXT NOT NULL,
  expires_at TEXT NOT NULL, applier TEXT NOT NULL, set_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS snapshots (
  snapshot_id TEXT PRIMARY KEY, created_at TEXT NOT NULL, phase TEXT NOT NULL, values_json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS apply_marker (
  id INTEGER PRIMARY KEY CHECK (id = 1), operation_id TEXT, snapshot_id TEXT,
  options_json TEXT, per_torrent_json TEXT, started_at TEXT, phase TEXT
);";
            cmd.ExecuteNonQuery();
        }
    }

    // ---- global settings ----

    public GlobalSettingRow? GetGlobal(string option)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT value,source,read_back_at FROM global_settings WHERE option=$o";
            cmd.Parameters.AddWithValue("$o", option);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            var rb = r.IsDBNull(2) ? (DateTimeOffset?)null : DateTimeOffset.Parse(r.GetString(2));
            return new GlobalSettingRow(option, r.IsDBNull(0) ? null : r.GetString(0),
                Enum.Parse<SettingSource>(r.GetString(1)), rb);
        }
    }

    public IReadOnlyList<GlobalSettingRow> AllGlobal()
    {
        Open();
        lock (_gate)
        {
            var list = new List<GlobalSettingRow>();
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT option,value,source,read_back_at FROM global_settings";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var rb = r.IsDBNull(3) ? (DateTimeOffset?)null : DateTimeOffset.Parse(r.GetString(3));
                list.Add(new GlobalSettingRow(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1),
                    Enum.Parse<SettingSource>(r.GetString(2)), rb));
            }
            return list;
        }
    }

    public void SetGlobal(string option, string? value, SettingSource source, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO global_settings(option,value,source,read_back_at) VALUES($o,$v,$s,$t)
ON CONFLICT(option) DO UPDATE SET value=excluded.value, source=excluded.source, read_back_at=excluded.read_back_at";
            cmd.Parameters.AddWithValue("$o", option);
            cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", source.ToString());
            cmd.Parameters.AddWithValue("$t", now.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearGlobal(string option)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM global_settings WHERE option=$o";
            cmd.Parameters.AddWithValue("$o", option);
            cmd.ExecuteNonQuery();
        }
    }

    // ---- try-for-a-while ----

    public void PutTry(TryStateRow row)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO try_state(key,scope,original_value,temp_value,expires_at,applier,set_at)
VALUES($k,$sc,$ov,$tv,$e,$a,$s) ON CONFLICT(key) DO UPDATE SET
scope=excluded.scope, original_value=excluded.original_value, temp_value=excluded.temp_value,
expires_at=excluded.expires_at, applier=excluded.applier, set_at=excluded.set_at";
            cmd.Parameters.AddWithValue("$k", row.Key);
            cmd.Parameters.AddWithValue("$sc", row.Scope);
            cmd.Parameters.AddWithValue("$ov", (object?)row.OriginalValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tv", row.TempValue);
            cmd.Parameters.AddWithValue("$e", row.ExpiresAt.ToString("O"));
            cmd.Parameters.AddWithValue("$a", row.Applier);
            cmd.Parameters.AddWithValue("$s", row.SetAt.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<TryStateRow> AllTry()
    {
        Open();
        lock (_gate)
        {
            var list = new List<TryStateRow>();
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT key,scope,original_value,temp_value,expires_at,applier,set_at FROM try_state";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new TryStateRow(r.GetString(0), r.GetString(1),
                    r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3),
                    DateTimeOffset.Parse(r.GetString(4)), r.GetString(5), DateTimeOffset.Parse(r.GetString(6))));
            return list;
        }
    }

    public TryStateRow? GetTry(string key) => AllTry().FirstOrDefault(t => t.Key == key);

    public IReadOnlyList<TryStateRow> ExpiredTry(DateTimeOffset now)
        => AllTry().Where(t => t.ExpiresAt <= now).ToList();

    public void DeleteTry(string key)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM try_state WHERE key=$k";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.ExecuteNonQuery();
        }
    }

    // ---- snapshots ----

    public void PutSnapshot(SettingSnapshot snap)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO snapshots(snapshot_id,created_at,phase,values_json) VALUES($id,$t,$p,$v)
ON CONFLICT(snapshot_id) DO UPDATE SET phase=excluded.phase, values_json=excluded.values_json";
            cmd.Parameters.AddWithValue("$id", snap.SnapshotId);
            cmd.Parameters.AddWithValue("$t", snap.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$p", snap.Phase);
            cmd.Parameters.AddWithValue("$v", System.Text.Json.JsonSerializer.Serialize(
                snap.Values.ToDictionary(k => k.Key, v => v.Value)));
            cmd.ExecuteNonQuery();
        }
    }

    public SettingSnapshot? GetSnapshot(string snapshotId)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT snapshot_id,created_at,phase,values_json FROM snapshots WHERE snapshot_id=$id";
            cmd.Parameters.AddWithValue("$id", snapshotId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            var vals = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(r.GetString(3))
                       ?? new Dictionary<string, string?>();
            return new SettingSnapshot(r.GetString(0), vals, DateTimeOffset.Parse(r.GetString(1)), r.GetString(2));
        }
    }

    // ---- crash-safe apply marker (single row) ----

    public void WriteMarker(ApplyMarker marker)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO apply_marker(id,operation_id,snapshot_id,options_json,per_torrent_json,started_at,phase)
VALUES(1,$op,$sn,$o,$pt,$t,$p) ON CONFLICT(id) DO UPDATE SET
operation_id=excluded.operation_id, snapshot_id=excluded.snapshot_id, options_json=excluded.options_json,
per_torrent_json=excluded.per_torrent_json, started_at=excluded.started_at, phase=excluded.phase";
            cmd.Parameters.AddWithValue("$op", marker.OperationId);
            cmd.Parameters.AddWithValue("$sn", marker.SnapshotId);
            cmd.Parameters.AddWithValue("$o", System.Text.Json.JsonSerializer.Serialize(marker.OptionsTouched));
            cmd.Parameters.AddWithValue("$pt", System.Text.Json.JsonSerializer.Serialize(marker.PerTorrentState));
            cmd.Parameters.AddWithValue("$t", marker.StartedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$p", marker.Phase);
            cmd.ExecuteNonQuery();
        }
        // fsync-equivalent: WAL synchronous=FULL above; checkpoint to force durability.
        lock (_gate)
        {
            using var chk = _conn!.CreateCommand();
            chk.CommandText = "PRAGMA wal_checkpoint(FULL);";
            chk.ExecuteNonQuery();
        }
    }

    public ApplyMarker? ReadMarker()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT operation_id,snapshot_id,options_json,per_torrent_json,started_at,phase FROM apply_marker WHERE id=1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            var opts = System.Text.Json.JsonSerializer.Deserialize<List<string>>(r.GetString(2)) ?? new List<string>();
            var pt = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(3))
                     ?? new Dictionary<string, string>();
            return new ApplyMarker(r.GetString(0), r.GetString(1), opts, pt,
                DateTimeOffset.Parse(r.GetString(4)), r.GetString(5));
        }
    }

    public void ClearMarker()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM apply_marker WHERE id=1";
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate) { _conn?.Dispose(); _conn = null; }
    }
}
