using System;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R4): switching hysteresis. Min dwell per profile (300 s) and
// min delta between switches (120 s), persisted so they survive restart. Refusals
// carry the remaining time for the UI countdown. Protects future F18/F19 triggers.
public sealed record HysteresisDecision(bool Allowed, string Reason, int RemainingSeconds);

public sealed class SwitchHysteresis : IDisposable
{
    public const int DefaultDwellSeconds = 300;
    public const int DefaultDeltaSeconds = 120;

    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;
    private readonly int _dwell;
    private readonly int _delta;

    public SwitchHysteresis(string dbPath, int dwellSeconds = DefaultDwellSeconds, int deltaSeconds = DefaultDeltaSeconds)
    { _dbPath = dbPath; _dwell = dwellSeconds; _delta = deltaSeconds; }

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
            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS switch_hysteresis (
  id INTEGER PRIMARY KEY CHECK(id=1), last_profile TEXT NOT NULL,
  last_switch_unix TEXT NOT NULL, profile_entered_unix TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
        }
    }

    // Check whether a switch to target is permitted now.
    public HysteresisDecision Check(string targetProfileId, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT last_profile,last_switch_unix,profile_entered_unix FROM switch_hysteresis WHERE id=1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return new HysteresisDecision(true, "allowed", 0);
            var lastProfile = r.GetString(0);
            var lastSwitch = DateTimeOffset.FromUnixTimeSeconds(long.Parse(r.GetString(1)));
            var entered = DateTimeOffset.FromUnixTimeSeconds(long.Parse(r.GetString(2)));

            // If already on the target profile, nothing to do.
            if (lastProfile == targetProfileId) return new HysteresisDecision(true, "no_change", 0);

            // Min delta between switches.
            var sinceSwitch = (now - lastSwitch).TotalSeconds;
            if (sinceSwitch < _delta)
                return new HysteresisDecision(false, "cooldown", (int)Math.Ceiling(_delta - sinceSwitch));

            // Min dwell on the current profile.
            var dwell = (now - entered).TotalSeconds;
            if (dwell < _dwell)
                return new HysteresisDecision(false, "dwell", (int)Math.Ceiling(_dwell - dwell));

            return new HysteresisDecision(true, "allowed", 0);
        }
    }

    // Record a completed switch.
    public void Record(string targetProfileId, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO switch_hysteresis(id,last_profile,last_switch_unix,profile_entered_unix)
VALUES(1,$p,$s,$s) ON CONFLICT(id) DO UPDATE SET
last_profile=excluded.last_profile, last_switch_unix=excluded.last_switch_unix, profile_entered_unix=excluded.profile_entered_unix";
            var unix = now.ToUnixTimeSeconds().ToString();
            cmd.Parameters.AddWithValue("$p", targetProfileId);
            cmd.Parameters.AddWithValue("$s", unix);
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
