using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Queue;

// TASK 0.77 (R1): SQLite queue_state table. Additive; survives restart.
public sealed class QueueRepository : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public QueueRepository(string dbPath) { _dbPath = dbPath; }

    public void Open()
    {
        lock (_gate)
        {
            if (_conn is not null) return;
            var dir = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            _conn = new SqliteConnection($"Data Source={_dbPath}");
            _conn.Open();
            using var p = _conn.CreateCommand();
            p.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;"; p.ExecuteNonQuery();
            using var c = _conn.CreateCommand();
            c.CommandText = @"
CREATE TABLE IF NOT EXISTS queue_state (
 reaadm_id TEXT PRIMARY KEY,
 lane TEXT NOT NULL,
 position INTEGER,
 pinned INTEGER NOT NULL,
 pinned_reason TEXT NOT NULL,
 priority INTEGER NOT NULL,
 updated_at TEXT NOT NULL,
 updated_by TEXT NOT NULL,
 is_stopped INTEGER NOT NULL,
 sequence INTEGER NOT NULL,
 infohash_short TEXT,
 stall_penalty REAL NOT NULL,
 last_activity TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_queue_lane ON queue_state(lane);
CREATE INDEX IF NOT EXISTS idx_queue_position ON queue_state(position);";
            c.ExecuteNonQuery();
        }
    }

    public void Upsert(QueueRow r)
    {
        Open();
        lock (_gate)
        {
            using var c = _conn!.CreateCommand();
            c.CommandText = @"INSERT INTO queue_state
(reaadm_id,lane,position,pinned,pinned_reason,priority,updated_at,updated_by,is_stopped,sequence,infohash_short,stall_penalty,last_activity)
VALUES ($id,$lane,$pos,$pin,$pr,$pri,$at,$by,$stop,$seq,$ih,$sp,$la)
ON CONFLICT(reaadm_id) DO UPDATE SET lane=excluded.lane, position=excluded.position,
 pinned=excluded.pinned, pinned_reason=excluded.pinned_reason, priority=excluded.priority,
 updated_at=excluded.updated_at, updated_by=excluded.updated_by, is_stopped=excluded.is_stopped,
 sequence=excluded.sequence, infohash_short=excluded.infohash_short,
 stall_penalty=excluded.stall_penalty, last_activity=excluded.last_activity;";
            c.Parameters.AddWithValue("$id", r.reaadm_id); c.Parameters.AddWithValue("$lane", r.lane);
            c.Parameters.AddWithValue("$pos", (object?)r.position ?? DBNull.Value);
            c.Parameters.AddWithValue("$pin", r.pinned ? 1 : 0); c.Parameters.AddWithValue("$pr", r.pinned_reason);
            c.Parameters.AddWithValue("$pri", r.priority); c.Parameters.AddWithValue("$at", r.updated_at.ToString("O"));
            c.Parameters.AddWithValue("$by", r.updated_by); c.Parameters.AddWithValue("$stop", r.is_stopped ? 1 : 0);
            c.Parameters.AddWithValue("$seq", r.sequence); c.Parameters.AddWithValue("$ih", (object?)r.infohash_short ?? DBNull.Value);
            c.Parameters.AddWithValue("$sp", r.stall_penalty); c.Parameters.AddWithValue("$la", r.last_activity.ToString("O"));
            c.ExecuteNonQuery();
        }
    }

    public QueueRow? Get(string id)
    {
        Open();
        lock (_gate)
        {
            using var c = _conn!.CreateCommand();
            c.CommandText = "SELECT * FROM queue_state WHERE reaadm_id=$id";
            c.Parameters.AddWithValue("$id", id);
            using var r = c.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }
    }

    public IReadOnlyList<QueueRow> All()
    {
        Open();
        lock (_gate)
        {
            using var c = _conn!.CreateCommand();
            c.CommandText = "SELECT * FROM queue_state ORDER BY sequence ASC";
            var list = new List<QueueRow>();
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    }

    public void Delete(string id)
    {
        Open(); lock (_gate)
        {
            using var c = _conn!.CreateCommand();
            c.CommandText = "DELETE FROM queue_state WHERE reaadm_id=$id"; c.Parameters.AddWithValue("$id", id); c.ExecuteNonQuery();
        }
    }

    private static QueueRow Read(SqliteDataReader r) => new()
    {
        reaadm_id = r.GetString(0), lane = r.GetString(1),
        position = r.IsDBNull(2) ? null : r.GetInt32(2),
        pinned = r.GetInt32(3) == 1, pinned_reason = r.GetString(4), priority = r.GetInt32(5),
        updated_at = DateTimeOffset.Parse(r.GetString(6)), updated_by = r.GetString(7),
        is_stopped = r.GetInt32(8) == 1, sequence = r.GetInt32(9),
        infohash_short = r.IsDBNull(10) ? null : r.GetString(10),
        stall_penalty = r.GetDouble(11), last_activity = DateTimeOffset.Parse(r.GetString(12))
    };

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
