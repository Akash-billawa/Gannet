using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace ReaDM.Core.Seeding;

// TASK 0.80 (F21): SQLite store for per-torrent seed goals and per-profile
// defaults. PK reaadm_id; survives restart. Locked goals are immutable by
// Set/ProfileDefault (F8 precedence); only Unlock + explicit Set may change.
public sealed class SeedGoalStore : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public SeedGoalStore(string dbPath) { _dbPath = dbPath; }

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
            cmd.CommandText = @"
PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS seed_goals (
  reaadm_id TEXT PRIMARY KEY, infohash_short TEXT NOT NULL,
  mode TEXT NOT NULL, ratio_value REAL, time_minutes INTEGER, source TEXT NOT NULL,
  locked INTEGER NOT NULL DEFAULT 0, warning_ack INTEGER NOT NULL DEFAULT 0,
  created_at TEXT NOT NULL, updated_at TEXT NOT NULL, payload_complete_at TEXT);
CREATE TABLE IF NOT EXISTS seed_profile_defaults (
  profile_id TEXT PRIMARY KEY, mode TEXT NOT NULL, ratio_value REAL,
  time_minutes INTEGER, source TEXT NOT NULL, updated_at TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
            // Forward migration for DBs created before DP-80-18 (payload-complete timer).
            try
            {
                using var mig = _conn.CreateCommand();
                mig.CommandText = "ALTER TABLE seed_goals ADD COLUMN payload_complete_at TEXT";
                mig.ExecuteNonQuery();
            }
            catch { /* column already present */ }
        }
    }

    private static SeedGoal ParseGoal(string mode, object? ratio, object? time, object? source)
        => new(Enum.Parse<SeedGoalMode>(mode),
            ratio is null or DBNull ? null : Convert.ToDouble(ratio),
            time is null or DBNull ? null : Convert.ToInt32(time),
            source is null or DBNull ? SeedGoalSource.User : Enum.Parse<SeedGoalSource>((string)source));

    public SeedGoalRow? Get(string reaadmId)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT reaadm_id,infohash_short,mode,ratio_value,time_minutes,source,locked,warning_ack,created_at,updated_at,payload_complete_at FROM seed_goals WHERE reaadm_id=$id";
            cmd.Parameters.AddWithValue("$id", reaadmId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new SeedGoalRow(r.GetString(0), r.GetString(1), ParseGoal(r.GetString(2), r.GetValue(3), r.GetValue(4), r.GetValue(5)),
                r.GetInt64(6) != 0, r.GetInt64(7) != 0,
                DateTimeOffset.Parse(r.GetString(8)), DateTimeOffset.Parse(r.GetString(9)), r.IsDBNull(10) ? null : DateTimeOffset.Parse(r.GetString(10)));
        }
    }

    public IReadOnlyList<SeedGoalRow> All()
    {
        Open();
        lock (_gate)
        {
            var list = new List<SeedGoalRow>();
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT reaadm_id,infohash_short,mode,ratio_value,time_minutes,source,locked,warning_ack,created_at,updated_at,payload_complete_at FROM seed_goals";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new SeedGoalRow(r.GetString(0), r.GetString(1), ParseGoal(r.GetString(2), r.GetValue(3), r.GetValue(4), r.GetValue(5)),
                    r.GetInt64(6) != 0, r.GetInt64(7) != 0,
                    DateTimeOffset.Parse(r.GetString(8)), DateTimeOffset.Parse(r.GetString(9)), r.IsDBNull(10) ? null : DateTimeOffset.Parse(r.GetString(10))));
            return list;
        }
    }

    // Set a per-torrent goal. Refuses if the row is Locked.
    public bool Set(string reaadmId, string infohashShort, SeedGoal goal, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            var existing = Get(reaadmId);
            if (existing is not null && existing.Locked) return false;
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO seed_goals(reaadm_id,infohash_short,mode,ratio_value,time_minutes,source,locked,warning_ack,created_at,updated_at)
VALUES($id,$ih,$mode,$rv,$tm,$src,0,0,$c,$u)
ON CONFLICT(reaadm_id) DO UPDATE SET infohash_short=excluded.infohash_short, mode=excluded.mode,
ratio_value=excluded.ratio_value, time_minutes=excluded.time_minutes, source=excluded.source, updated_at=excluded.updated_at";
            cmd.Parameters.AddWithValue("$id", reaadmId);
            cmd.Parameters.AddWithValue("$ih", infohashShort);
            cmd.Parameters.AddWithValue("$mode", goal.Mode.ToString());
            cmd.Parameters.AddWithValue("$rv", (object?)goal.RatioValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tm", (object?)goal.TimeMinutes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$src", goal.Source.ToString());
            cmd.Parameters.AddWithValue("$c", (existing?.CreatedAt ?? now).ToString("O"));
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.ExecuteNonQuery();
            return true;
        }
    }

    public bool SetLocked(string reaadmId, bool locked, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            if (Get(reaadmId) is null) return false;
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "UPDATE seed_goals SET locked=$l, updated_at=$u WHERE reaadm_id=$id";
            cmd.Parameters.AddWithValue("$l", locked ? 1 : 0);
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.Parameters.AddWithValue("$id", reaadmId);
            return cmd.ExecuteNonQuery() == 1;
        }
    }

    // DP-80-18: persist the payload-complete timestamp so seed-time does not
    // reset on a restart during seeding.
    public void SetPayloadCompleteAt(string reaadmId, DateTimeOffset payloadCompleteAt, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "UPDATE seed_goals SET payload_complete_at=$p, updated_at=$u WHERE reaadm_id=$id";
            cmd.Parameters.AddWithValue("$p", payloadCompleteAt.ToString("O"));
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.Parameters.AddWithValue("$id", reaadmId);
            cmd.ExecuteNonQuery();
        }
    }

    public void AcknowledgeWarning(string reaadmId, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "UPDATE seed_goals SET warning_ack=1, updated_at=$u WHERE reaadm_id=$id";
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.Parameters.AddWithValue("$id", reaadmId);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetProfileDefault(string profileId, SeedGoal goal, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO seed_profile_defaults(profile_id,mode,ratio_value,time_minutes,source,updated_at)
VALUES($p,$m,$rv,$tm,$src,$u) ON CONFLICT(profile_id) DO UPDATE SET
mode=excluded.mode, ratio_value=excluded.ratio_value, time_minutes=excluded.time_minutes,
source=excluded.source, updated_at=excluded.updated_at";
            cmd.Parameters.AddWithValue("$p", profileId);
            cmd.Parameters.AddWithValue("$m", goal.Mode.ToString());
            cmd.Parameters.AddWithValue("$rv", (object?)goal.RatioValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tm", (object?)goal.TimeMinutes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$src", goal.Source.ToString());
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public SeedGoal? GetProfileDefault(string profileId)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT mode,ratio_value,time_minutes,source FROM seed_profile_defaults WHERE profile_id=$p";
            cmd.Parameters.AddWithValue("$p", profileId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ParseGoal(r.GetString(0), r.GetValue(1), r.GetValue(2), r.GetValue(3)) : null;
        }
    }

    // F8 resolution: per-torrent > profile default > built-in default.
    public SeedGoal Resolve(string reaadmId, string? profileId)
    {
        var own = Get(reaadmId);
        if (own is not null) return own.Goal;
        if (profileId is not null)
        {
            var p = GetProfileDefault(profileId);
            if (p is not null) return p;
        }
        return SeedGoalPresets.SeedToRatioOne;
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
