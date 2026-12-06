using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R1): SQLite persistence for overrides. Additive table in the
// existing journal DB - no migration of 0.72/0.73 data. PK enforces
// (identity_key, option_name) uniqueness; index on reaadm_id.
public sealed class OverrideRepository : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public OverrideRepository(string dbPath) { _dbPath = dbPath; }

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
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            pragma.ExecuteNonQuery();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS overrides (
  identity_key TEXT NOT NULL,
  option_name TEXT NOT NULL,
  mode TEXT NOT NULL,
  value TEXT NOT NULL,
  source TEXT NOT NULL,
  set_at TEXT NOT NULL,
  expires_at TEXT,
  reaadm_id TEXT NOT NULL,
  identity_kind TEXT NOT NULL,
  PRIMARY KEY (identity_key, option_name)
);
CREATE INDEX IF NOT EXISTS idx_overrides_reaadm ON overrides(reaadm_id);";
            cmd.ExecuteNonQuery();
        }
    }

    public bool Upsert(OverrideRow row)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO overrides
(identity_key,option_name,mode,value,source,set_at,expires_at,reaadm_id,identity_kind)
VALUES ($ik,$op,$mo,$va,$so,$sa,$ex,$ri,$kind)
ON CONFLICT(identity_key,option_name) DO UPDATE SET
 mode=excluded.mode, value=excluded.value, source=excluded.source,
 set_at=excluded.set_at, expires_at=excluded.expires_at,
 reaadm_id=excluded.reaadm_id, identity_kind=excluded.identity_kind;";
            cmd.Parameters.AddWithValue("$ik", row.identity_key);
            cmd.Parameters.AddWithValue("$op", row.option_name);
            cmd.Parameters.AddWithValue("$mo", row.mode);
            cmd.Parameters.AddWithValue("$va", row.value);
            cmd.Parameters.AddWithValue("$so", row.source);
            cmd.Parameters.AddWithValue("$sa", row.set_at.ToString("O"));
            cmd.Parameters.AddWithValue("$ex", (object?)row.expires_at?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ri", row.reaadm_id);
            cmd.Parameters.AddWithValue("$kind", row.identity_kind);
            cmd.ExecuteNonQuery();
            return true;
        }
    }

    public OverrideRow? Get(string identityKey, string option)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT identity_key,option_name,mode,value,source,set_at,expires_at,reaadm_id,identity_kind FROM overrides WHERE identity_key=$ik AND option_name=$op";
            cmd.Parameters.AddWithValue("$ik", identityKey);
            cmd.Parameters.AddWithValue("$op", option);
            using var r = cmd.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }
    }

    public IReadOnlyList<OverrideRow> All(string? identityKey = null)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            var sql = "SELECT identity_key,option_name,mode,value,source,set_at,expires_at,reaadm_id,identity_kind FROM overrides";
            if (identityKey is not null) { sql += " WHERE identity_key=$ik"; cmd.Parameters.AddWithValue("$ik", identityKey); }
            cmd.CommandText = sql;
            var list = new List<OverrideRow>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    }

    public bool Remove(string identityKey, string option)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM overrides WHERE identity_key=$ik AND option_name=$op";
            cmd.Parameters.AddWithValue("$ik", identityKey);
            cmd.Parameters.AddWithValue("$op", option);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    private static OverrideRow Read(SqliteDataReader r) => new()
    {
        identity_key = r.GetString(0), option_name = r.GetString(1), mode = r.GetString(2),
        value = r.GetString(3), source = r.GetString(4),
        set_at = DateTimeOffset.Parse(r.GetString(5)),
        expires_at = r.IsDBNull(6) ? null : DateTimeOffset.Parse(r.GetString(6)),
        reaadm_id = r.GetString(7), identity_kind = r.GetString(8)
    };

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
