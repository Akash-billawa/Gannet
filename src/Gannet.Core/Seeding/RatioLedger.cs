using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): persisted local-ratio ledger. Identifiers are reaadm_id +
// infohash_short only; no passkey, tracker URL, rpc-secret or raw magnet.
public sealed record RatioSession(DateTimeOffset Start, DateTimeOffset End, double Uploaded, double Downloaded);

public sealed record RatioLedgerRow(
    string ReaadmId, string InfohashShort, double UploadedTotal, double DownloadedTotal,
    IReadOnlyList<RatioSession> Sessions, double LocalRatio, bool LocalRatioLabel = true);

public sealed class RatioLedger : IDisposable
{
    private readonly string _dbPath;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public RatioLedger(string dbPath) { _dbPath = dbPath; }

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
            cmd.CommandText = @"PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS ratio_ledger (
  reaadm_id TEXT PRIMARY KEY, infohash_short TEXT NOT NULL,
  uploaded_total REAL NOT NULL, downloaded_total REAL NOT NULL,
  sessions_json TEXT NOT NULL, last_updated TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
        }
    }

    public RatioLedgerRow? Get(string reaadmId)
    {
        Open();
        lock (_gate)
        {
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT reaadm_id,infohash_short,uploaded_total,downloaded_total,sessions_json FROM ratio_ledger WHERE reaadm_id=$id";
            cmd.Parameters.AddWithValue("$id", reaadmId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            var sessions = JsonSerializer.Deserialize<List<RatioSession>>(r.GetString(4)) ?? new List<RatioSession>();
            return new RatioLedgerRow(r.GetString(0), r.GetString(1), r.GetDouble(2), r.GetDouble(3),
                sessions, RatioCalculator.Compute(r.GetDouble(2), r.GetDouble(3)));
        }
    }

    public IReadOnlyList<RatioLedgerRow> All()
    {
        Open();
        lock (_gate)
        {
            var list = new List<RatioLedgerRow>();
            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT reaadm_id FROM ratio_ledger";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var row = Get(r.GetString(0));
                if (row is not null) list.Add(row);
            }
            return list;
        }
    }

    // Record a new sample; a session is appended when upload/download changed.
    public RatioLedgerRow Sample(string reaadmId, string infohashShort, double uploadLength,
        double completedLength, DateTimeOffset start, DateTimeOffset now)
    {
        Open();
        lock (_gate)
        {
            var prev = Get(reaadmId);
            var sessions = prev?.Sessions.ToList() ?? new List<RatioSession>();
            if (prev is null || Math.Abs(prev.UploadedTotal - uploadLength) > 0.0001
                || Math.Abs(prev.DownloadedTotal - completedLength) > 0.0001)
                sessions.Add(new RatioSession(start, now, uploadLength, completedLength));

            using var cmd = _conn!.CreateCommand();
            cmd.CommandText = @"INSERT INTO ratio_ledger(reaadm_id,infohash_short,uploaded_total,downloaded_total,sessions_json,last_updated)
VALUES($id,$ih,$up,$dl,$sj,$u) ON CONFLICT(reaadm_id) DO UPDATE SET
infohash_short=excluded.infohash_short, uploaded_total=excluded.uploaded_total,
downloaded_total=excluded.downloaded_total, sessions_json=excluded.sessions_json,
last_updated=excluded.last_updated";
            cmd.Parameters.AddWithValue("$id", reaadmId);
            cmd.Parameters.AddWithValue("$ih", infohashShort);
            cmd.Parameters.AddWithValue("$up", uploadLength);
            cmd.Parameters.AddWithValue("$dl", completedLength);
            cmd.Parameters.AddWithValue("$sj", JsonSerializer.Serialize(sessions));
            cmd.Parameters.AddWithValue("$u", now.ToString("O"));
            cmd.ExecuteNonQuery();
            return new RatioLedgerRow(reaadmId, infohashShort, uploadLength, completedLength,
                sessions, RatioCalculator.Compute(uploadLength, completedLength));
        }
    }

    public void Dispose() { lock (_gate) { _conn?.Dispose(); _conn = null; } }
}
