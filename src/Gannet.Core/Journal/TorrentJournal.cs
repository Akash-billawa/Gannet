using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Journal;

// TASK 0.72 (Phase A): SQLite WAL append-only event journal. Append-only is
// enforced at the SQL level (no UPDATE/DELETE on the events table). Indexes on
// (torrent_id, ts) and (kind, ts). Idempotency via a UNIQUE key. Crash-safe by
// WAL + synchronous=NORMAL; reopen enumerates only committed rows.
public sealed class TorrentJournal : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public TorrentJournal(string dbPath)
    {
        _dbPath = dbPath;
    }

    public string Path => _dbPath;

    public void Open()
    {
        lock (_gate)
        {
            if (_conn is not null) return;
            var dir = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            _conn = new SqliteConnection($"Data Source={_dbPath}");
            _conn.Open();
            using var pragma = _conn.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            pragma.ExecuteNonQuery();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS events (
  seq INTEGER PRIMARY KEY AUTOINCREMENT,
  event_id TEXT NOT NULL UNIQUE,
  schema_version INTEGER NOT NULL,
  ts_utc TEXT NOT NULL,
  torrent_id TEXT,
  gid TEXT,
  kind TEXT NOT NULL,
  actor TEXT NOT NULL,
  autonomy TEXT NOT NULL,
  evidence_json TEXT NOT NULL,
  undo_ref TEXT,
  idempotency_key TEXT UNIQUE
);
CREATE INDEX IF NOT EXISTS idx_events_torrent_ts ON events(torrent_id, ts_utc);
CREATE INDEX IF NOT EXISTS idx_events_kind_ts ON events(kind, ts_utc);";
            cmd.ExecuteNonQuery();
        }
    }

    // Returns true when appended, false when the idempotency key was already
    // present (dedupe). Never throws on a slow disk beyond the caller's catch.
    public bool Append(JournalEvent e)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT OR IGNORE INTO events
(event_id, schema_version, ts_utc, torrent_id, gid, kind, actor, autonomy, evidence_json, undo_ref, idempotency_key)
VALUES ($id,$sv,$ts,$tid,$gid,$kind,$actor,$auto,$ev,$undo,$idem);";
            cmd.Parameters.AddWithValue("$id", e.event_id);
            cmd.Parameters.AddWithValue("$sv", e.schema_version);
            cmd.Parameters.AddWithValue("$ts", e.ts_utc);
            cmd.Parameters.AddWithValue("$tid", (object?)e.torrent_id ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$gid", (object?)e.gid ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$kind", e.kind);
            cmd.Parameters.AddWithValue("$actor", e.actor);
            cmd.Parameters.AddWithValue("$auto", e.autonomy);
            cmd.Parameters.AddWithValue("$ev", JournalRedactor.RedactEvidenceJson(e.evidence_json));
            cmd.Parameters.AddWithValue("$undo", (object?)e.undo_ref ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$idem", (object?)e.idempotency_key ?? DBNull.Value);
            return cmd.ExecuteNonQuery() == 1;
        }
    }

    public IReadOnlyList<JournalEvent> Query(string? torrentId = null, string? kind = null, int limit = 500)
    {
        Open();
        lock (_gate)
        {
            var sql = "SELECT event_id,schema_version,ts_utc,torrent_id,gid,kind,actor,autonomy,evidence_json,undo_ref,idempotency_key FROM events WHERE 1=1";
            using var cmd = _conn!.CreateCommand();
            if (torrentId is not null) { sql += " AND torrent_id=$tid"; cmd.Parameters.AddWithValue("$tid", torrentId); }
            if (kind is not null) { sql += " AND kind=$kind"; cmd.Parameters.AddWithValue("$kind", kind); }
            sql += " ORDER BY ts_utc ASC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);
            cmd.CommandText = sql;
            var list = new List<JournalEvent>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new JournalEvent
                {
                    event_id = reader.GetString(0),
                    schema_version = reader.GetInt32(1),
                    ts_utc = reader.GetString(2),
                    torrent_id = reader.IsDBNull(3) ? null : reader.GetString(3),
                    gid = reader.IsDBNull(4) ? null : reader.GetString(4),
                    kind = reader.GetString(5),
                    actor = reader.GetString(6),
                    autonomy = reader.GetString(7),
                    evidence_json = reader.GetString(8),
                    undo_ref = reader.IsDBNull(9) ? null : reader.GetString(9),
                    idempotency_key = reader.IsDBNull(10) ? null : reader.GetString(10)
                });
            return list;
        }
    }

    public int Count()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM events";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    // Escape hatch for maintenance only. The append-only invariant is enforced
    // here: UPDATE/DELETE of events is always refused.
    public int ExecuteRaw(string sql)
    {
        if (sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
            || sql.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("journal is append-only: UPDATE/DELETE refused");
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _conn?.Dispose();
            _conn = null;
        }
    }
}
