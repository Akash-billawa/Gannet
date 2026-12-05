using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): persists the last resolver-applied effective value per option
// so a restart can reconcile against the engine (§2.8).
public sealed class CapResolverStore : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public CapResolverStore(string dbPath) { _dbPath = dbPath; }

    public void Open()
    {
        lock (_gate)
        {
            if (_conn is not null) return;
            var dir = System.IO.Path.GetDirectoryName(_dbPath);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            _conn = new SqliteConnection($"Data Source={_dbPath}");
            _conn.Open();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS caps_last_applied (
  option_name TEXT PRIMARY KEY, value INTEGER NOT NULL, applied_utc TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
        }
    }

    public void SetLastApplied(string option, long value, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO caps_last_applied(option_name,value,applied_utc) VALUES($o,$v,$t)
ON CONFLICT(option_name) DO UPDATE SET value=excluded.value, applied_utc=excluded.applied_utc";
            cmd.Parameters.AddWithValue("$o", option);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.Parameters.AddWithValue("$t", now.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public long? GetLastApplied(string option)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT value FROM caps_last_applied WHERE option_name=$o";
            cmd.Parameters.AddWithValue("$o", option);
            var v = cmd.ExecuteScalar();
            return v is null ? null : Convert.ToInt64(v);
        }
    }

    public IReadOnlyDictionary<string, long> All()
    {
        Open();
        lock (_gate)
        {
            var map = new Dictionary<string, long>(StringComparer.Ordinal);
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT option_name,value FROM caps_last_applied";
            using var r = cmd.ExecuteReader();
            while (r.Read()) map[r.GetString(0)] = r.GetInt64(1);
            return map;
        }
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
