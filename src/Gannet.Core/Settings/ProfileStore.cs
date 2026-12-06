using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9): SQLite store for profiles + active-profile singleton.
// Additive tables in the settings DB, WAL. Monotonic updated_at for optimistic
// concurrency. Built-ins are seeded once with stable IDs and are read-only.
public sealed class ProfileStore : IDisposable
{
    public const int CurrentSchemaVersion = 1;

    public static readonly (string Id, string Name, string Desc, IReadOnlyDictionary<string,string> Values)[] Builtins =
    {
        ("builtin-full-speed", "Full Speed", "All limits unlimited",
            new Dictionary<string,string>(StringComparer.Ordinal)
            {
                ["max-overall-download-limit"] = "0", ["max-overall-upload-limit"] = "0",
                ["max-concurrent-downloads"] = "0"
            }),
        ("builtin-metered", "Metered / Low Bandwidth", "Caps set, seeding paused",
            new Dictionary<string,string>(StringComparer.Ordinal)
            {
                ["max-overall-download-limit"] = "1M", ["max-overall-upload-limit"] = "512K",
                ["seed-time"] = "0"
            }),
        ("builtin-night", "Night / Silent", "Uploads capped, notifications off",
            new Dictionary<string,string>(StringComparer.Ordinal)
            {
                ["max-overall-upload-limit"] = "256K", ["bt-max-peers"] = "30"
            })
    };

    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public ProfileStore(string dbPath) { _dbPath = dbPath; }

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
CREATE TABLE IF NOT EXISTS profiles (
  id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL,
  schema_version INTEGER NOT NULL, values_json TEXT NOT NULL, source TEXT NOT NULL,
  created_at TEXT NOT NULL, updated_at TEXT NOT NULL, notes TEXT,
  read_only INTEGER NOT NULL DEFAULT 0, user_modified_value TEXT
);
CREATE TABLE IF NOT EXISTS active_profile (id INTEGER PRIMARY KEY CHECK(id=1), profile_id TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
            SeedBuiltins();
        }
    }

    private void SeedBuiltins()
    {
        foreach (var b in Builtins)
        {
            using var chk = _conn!.CreateCommand();
            chk.CommandText = "SELECT COUNT(*) FROM profiles WHERE id=$id";
            chk.Parameters.AddWithValue("$id", b.Id);
            if (Convert.ToInt32(chk.ExecuteScalar()) > 0) continue;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO profiles(id,name,description,schema_version,values_json,source,created_at,updated_at,read_only)
VALUES($id,$n,$d,$sv,$v,$s,$c,$u,1)";
            var now = DateTimeOffset.UtcNow.ToString("O");
            cmd.Parameters.AddWithValue("$id", b.Id);
            cmd.Parameters.AddWithValue("$n", b.Name);
            cmd.Parameters.AddWithValue("$d", b.Desc);
            cmd.Parameters.AddWithValue("$sv", CurrentSchemaVersion);
            cmd.Parameters.AddWithValue("$v", System.Text.Json.JsonSerializer.Serialize(b.Values));
            cmd.Parameters.AddWithValue("$s", "builtin");
            cmd.Parameters.AddWithValue("$c", now);
            cmd.Parameters.AddWithValue("$u", now);
            cmd.ExecuteNonQuery();
        }
        // Default active profile.
        using var a = _conn!.CreateCommand();
        a.CommandText = "INSERT OR IGNORE INTO active_profile(id,profile_id) VALUES(1,$p)";
        a.Parameters.AddWithValue("$p", Builtins[0].Id);
        a.ExecuteNonQuery();
    }

    private static Profile Row(SqliteDataReader r)
    {
        var vals = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(r.GetString(4))
                   ?? new Dictionary<string,string>(StringComparer.Ordinal);
        string? notes = r.IsDBNull(8) ? null : r.GetString(8);
        var ro = r.GetInt64(9) != 0;
        string? umv = r.IsDBNull(10) ? null : r.GetString(10);
        return new Profile(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3),
            vals, r.GetString(5), DateTimeOffset.Parse(r.GetString(6)), DateTimeOffset.Parse(r.GetString(7)),
            notes, ro, umv);
    }

    public Profile? Get(string id)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT id,name,description,schema_version,values_json,source,created_at,updated_at,notes,read_only,user_modified_value FROM profiles WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? Row(r) : null;
        }
    }

    public IReadOnlyList<Profile> All()
    {
        Open();
        lock (_gate)
        {
            var list = new List<Profile>();
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT id,name,description,schema_version,values_json,source,created_at,updated_at,notes,read_only,user_modified_value FROM profiles ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(Row(r));
            return list;
        }
    }

    public bool Upsert(Profile p, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var existing = _conn!.CreateCommand();
            existing.CommandText = "SELECT updated_at FROM profiles WHERE id=$id";
            existing.Parameters.AddWithValue("$id", p.Id);
            var prev = existing.ExecuteScalar() as string;
            if (prev is not null && DateTimeOffset.Parse(prev) > p.UpdatedAt) return false; // optimistic concurrency
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO profiles(id,name,description,schema_version,values_json,source,created_at,updated_at,notes,read_only,user_modified_value)
VALUES($id,$n,$d,$sv,$v,$s,$c,$u,$note,$ro,$umv)
ON CONFLICT(id) DO UPDATE SET name=excluded.name, description=excluded.description, values_json=excluded.values_json,
source=excluded.source, updated_at=excluded.updated_at, notes=excluded.notes, user_modified_value=excluded.user_modified_value";
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.Parameters.AddWithValue("$n", p.Name);
            cmd.Parameters.AddWithValue("$d", p.Description);
            cmd.Parameters.AddWithValue("$sv", p.SchemaVersion);
            cmd.Parameters.AddWithValue("$v", System.Text.Json.JsonSerializer.Serialize(p.Values));
            cmd.Parameters.AddWithValue("$s", p.Source);
            cmd.Parameters.AddWithValue("$c", p.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$u", p.UpdatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$note", (object?)p.ForwardRefNotes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ro", p.ReadOnly ? 1 : 0);
            cmd.Parameters.AddWithValue("$umv", (object?)p.UserModifiedValue ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            return true;
        }
    }

    public bool Delete(string id)
    {
        var p = Get(id);
        if (p is null || p.ReadOnly) return false;
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "DELETE FROM profiles WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
            return true;
        }
    }

    public string ActiveId()
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT profile_id FROM active_profile WHERE id=1";
            return cmd.ExecuteScalar() as string ?? Builtins[0].Id;
        }
    }

    public void SetActive(string id, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "INSERT INTO active_profile(id,profile_id) VALUES(1,$p) ON CONFLICT(id) DO UPDATE SET profile_id=excluded.profile_id";
            cmd.Parameters.AddWithValue("$p", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
