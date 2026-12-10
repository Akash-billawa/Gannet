using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace Gannet.Core.Journal;

// TASK 0.72 (Phase A): SQLite WAL append-only event journal. Append-only is
// enforced at the SQL level (no UPDATE/DELETE on the events table). Indexes on
// (torrent_id, ts) and (kind, ts). Idempotency via a UNIQUE key. Crash-safe by
// WAL + synchronous=NORMAL; reopen enumerates only committed rows.
public sealed class TorrentJournal : IDisposable
{
    private readonly string _dbPath;
    private readonly JournalRetention _retention;
    private readonly object _gate = new();
    private SqliteConnection? _conn;

    public TorrentJournal(string dbPath) : this(dbPath, null)
    {
    }

    public TorrentJournal(string dbPath, JournalRetention? retention)
    {
        _dbPath = dbPath;
        _retention = retention ?? new JournalRetention();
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
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA journal_size_limit=67108864;";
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

            // Retention pruning is intentionally NOT run on Open: on an
            // oversized journal it deletes batches and VACUUMs, which can
            // block the caller (often the UI thread at startup) for minutes.
            // Callers schedule PruneRetention() in the background instead.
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

    private enum PrunePhase
    {
        LoadSampleKinds,
        SampleThinning,
        SizeCap,
        Done
    }

    private sealed class PruneCursor
    {
        public PruneCursor(DateTimeOffset nowUtc, TimeSpan replayWindow)
        {
            NowUtc = nowUtc;
            ReplayCutoff = nowUtc - replayWindow;
            CutoffIsoUpperBound = (ReplayCutoff + TimeSpan.FromDays(1))
                .ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
        }

        public DateTimeOffset NowUtc { get; }
        public DateTimeOffset ReplayCutoff { get; }
        public string CutoffIsoUpperBound { get; }

        public PrunePhase Phase { get; set; } = PrunePhase.LoadSampleKinds;

        public List<string> SampleKinds { get; } = new();
        public int KindIndex { get; set; }
        public HashSet<(JournalRetention.EnvBucket Bucket, long BucketIndex)> SeenBuckets { get; } = new();
        public string? SampleLastTs { get; set; }
        public long SampleLastSeq { get; set; }

        public int SizeCapIterations { get; set; }
        public string? CapLastTs { get; set; }
        public long CapLastSeq { get; set; }
    }

    public int PruneRetention(DateTimeOffset? nowUtc = null)
    {
        Open();
        var cursor = new PruneCursor((nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(), _retention.ReplayWindow);
        var deleted = 0;

        while (cursor.Phase != PrunePhase.Done)
        {
            bool hasMore;
            lock (_gate)
            {
                hasMore = PruneRetentionStepLocked(cursor, out var stepDeleted);
                deleted += stepDeleted;
            }

            if (!hasMore)
                break;

            Thread.Sleep(5);
        }

        return deleted;
    }

    private bool PruneRetentionStepLocked(PruneCursor cursor, out int stepDeleted)
    {
        stepDeleted = 0;
        if (_conn is null)
        {
            cursor.Phase = PrunePhase.Done;
            return false;
        }

        const int stepBatchSize = 1000;
        const int maxSizeCapIterations = 10000;

        switch (cursor.Phase)
        {
            case PrunePhase.LoadSampleKinds:
            {
                // a) Discover repetitive sample kinds to thin per JournalRetention bucket windows.
                using (var kindsCmd = _conn.CreateCommand())
                {
                    kindsCmd.CommandText = @"SELECT DISTINCT kind FROM events
WHERE kind LIKE 'env.%' OR kind IN ('speedgraph.flag_changed', 'speedgraph.sample_processed');";
                    using var reader = kindsCmd.ExecuteReader();
                    while (reader.Read())
                        cursor.SampleKinds.Add(reader.GetString(0));
                }

                cursor.Phase = cursor.SampleKinds.Count > 0
                    ? PrunePhase.SampleThinning
                    : PrunePhase.SizeCap;
                return true;
            }

            case PrunePhase.SampleThinning:
            {
                if (cursor.KindIndex >= cursor.SampleKinds.Count)
                {
                    cursor.Phase = PrunePhase.SizeCap;
                    return true;
                }

                var kind = cursor.SampleKinds[cursor.KindIndex];
                var page = new List<(long Seq, string TsUtc)>(stepBatchSize);
                using (var cmd = _conn.CreateCommand())
                {
                    if (cursor.SampleLastTs is null)
                    {
                        cmd.CommandText = @"SELECT seq, ts_utc FROM events
WHERE kind = $kind
ORDER BY ts_utc ASC, seq ASC
LIMIT $lim;";
                    }
                    else
                    {
                        cmd.CommandText = @"SELECT seq, ts_utc FROM events
WHERE kind = $kind AND (ts_utc, seq) > ($lastTs, $lastSeq)
ORDER BY ts_utc ASC, seq ASC
LIMIT $lim;";
                        cmd.Parameters.AddWithValue("$lastTs", cursor.SampleLastTs);
                        cmd.Parameters.AddWithValue("$lastSeq", cursor.SampleLastSeq);
                    }
                    cmd.Parameters.AddWithValue("$kind", kind);
                    cmd.Parameters.AddWithValue("$lim", stepBatchSize);

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                        page.Add((reader.GetInt64(0), reader.GetString(1)));
                }

                if (page.Count > 0)
                {
                    var toDelete = new List<long>();
                    foreach (var (seq, tsUtc) in page)
                    {
                        cursor.SampleLastTs = tsUtc;
                        cursor.SampleLastSeq = seq;

                        if (!TryParseUtc(tsUtc, out var eventUtc))
                            continue;

                        var age = cursor.NowUtc - eventUtc;
                        var bucket = _retention.BucketFor(age);
                        if (bucket == JournalRetention.EnvBucket.Drop)
                        {
                            toDelete.Add(seq);
                            continue;
                        }

                        var interval = bucket switch
                        {
                            JournalRetention.EnvBucket.Fine => _retention.EnvFineInterval,
                            JournalRetention.EnvBucket.Medium => _retention.EnvMediumInterval,
                            _ => _retention.EnvRollupInterval
                        };
                        var ticksPerBucket = Math.Max(1L, interval.Ticks);
                        var bucketIndex = eventUtc.UtcDateTime.Ticks / ticksPerBucket;
                        if (!cursor.SeenBuckets.Add((bucket, bucketIndex)))
                            toDelete.Add(seq);
                    }

                    if (toDelete.Count > 0)
                        stepDeleted = DeleteSeqBatchLocked(toDelete);
                }

                if (page.Count < stepBatchSize)
                {
                    cursor.KindIndex++;
                    cursor.SeenBuckets.Clear();
                    cursor.SampleLastTs = null;
                    cursor.SampleLastSeq = 0;

                    if (cursor.KindIndex >= cursor.SampleKinds.Count)
                        cursor.Phase = PrunePhase.SizeCap;
                }

                return true;
            }

            case PrunePhase.SizeCap:
            {
                // b) Size cap: while live database bytes exceed MaxDatabaseBytes, delete up to
                // 1000 oldest events older than ReplayWindow per step. Never delete inside ReplayWindow.
                if (cursor.SizeCapIterations >= maxSizeCapIterations)
                {
                    cursor.Phase = PrunePhase.Done;
                    return false;
                }

                if (GetLiveDatabaseBytesLocked() <= _retention.MaxDatabaseBytes)
                {
                    cursor.Phase = PrunePhase.Done;
                    return false;
                }

                cursor.SizeCapIterations++;

                var rows = new List<(long Seq, string TsUtc)>(stepBatchSize);
                using (var cmd = _conn.CreateCommand())
                {
                    if (cursor.CapLastTs is null)
                    {
                        cmd.CommandText = @"SELECT seq, ts_utc FROM events
WHERE ts_utc < $upper
ORDER BY ts_utc ASC, seq ASC
LIMIT $lim;";
                    }
                    else
                    {
                        cmd.CommandText = @"SELECT seq, ts_utc FROM events
WHERE ts_utc < $upper AND (ts_utc, seq) > ($lastTs, $lastSeq)
ORDER BY ts_utc ASC, seq ASC
LIMIT $lim;";
                        cmd.Parameters.AddWithValue("$lastTs", cursor.CapLastTs);
                        cmd.Parameters.AddWithValue("$lastSeq", cursor.CapLastSeq);
                    }
                    cmd.Parameters.AddWithValue("$upper", cursor.CutoffIsoUpperBound);
                    cmd.Parameters.AddWithValue("$lim", stepBatchSize);

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                        rows.Add((reader.GetInt64(0), reader.GetString(1)));
                }

                if (rows.Count == 0)
                {
                    cursor.Phase = PrunePhase.Done;
                    return false;
                }

                var toDelete = new List<long>();
                foreach (var (seq, tsUtc) in rows)
                {
                    cursor.CapLastTs = tsUtc;
                    cursor.CapLastSeq = seq;
                    if (TryParseUtc(tsUtc, out var eventUtc) && eventUtc < cursor.ReplayCutoff)
                        toDelete.Add(seq);
                }

                if (toDelete.Count == 0)
                {
                    cursor.Phase = PrunePhase.Done;
                    return false;
                }

                stepDeleted = DeleteSeqBatchLocked(toDelete);

                if (rows.Count < stepBatchSize || stepDeleted == 0 || cursor.SizeCapIterations >= maxSizeCapIterations)
                {
                    cursor.Phase = PrunePhase.Done;
                    return false;
                }

                return true;
            }

            default:
                cursor.Phase = PrunePhase.Done;
                return false;
        }
    }

    // Explicit offline maintenance only; never called automatically by the app.
    // Truncates the WAL and VACUUMs the database; failures are non-fatal.
    public void CompactStorage()
    {
        Open();
        lock (_gate)
        {
            if (_conn is null) return;
            try
            {
                using (var cp = _conn.CreateCommand())
                {
                    cp.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                    cp.ExecuteNonQuery();
                }
                using (var vac = _conn.CreateCommand())
                {
                    vac.CommandText = "VACUUM;";
                    vac.ExecuteNonQuery();
                }
            }
            catch (SqliteException)
            {
                // Deletions are already committed; DB stays valid even if checkpoint/VACUUM fails.
            }
        }
    }

    private int DeleteSeqBatchLocked(IReadOnlyList<long> seqs)
    {
        if (seqs.Count == 0) return 0;
        const int chunkSize = 1000;
        var totalDeleted = 0;
        var sb = new StringBuilder(chunkSize * 10);
        using var tx = _conn!.BeginTransaction();
        for (var i = 0; i < seqs.Count; i += chunkSize)
        {
            var end = Math.Min(seqs.Count, i + chunkSize);
            sb.Clear();
            sb.Append("DELETE FROM events WHERE seq IN (");
            for (var j = i; j < end; j++)
            {
                if (j > i) sb.Append(',');
                sb.Append(seqs[j].ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(");");
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sb.ToString();
            totalDeleted += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return totalDeleted;
    }

    private long QueryPragmaInt64Locked(string pragmaName)
    {
        using var cmd = _conn!.CreateCommand();
        cmd.CommandText = $"PRAGMA {pragmaName};";
        var result = cmd.ExecuteScalar();
        return result is null || result is DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private long GetDatabaseBytesLocked()
        => QueryPragmaInt64Locked("page_count") * QueryPragmaInt64Locked("page_size");

    private long GetLiveDatabaseBytesLocked()
        => Math.Max(0, QueryPragmaInt64Locked("page_count") - QueryPragmaInt64Locked("freelist_count"))
           * QueryPragmaInt64Locked("page_size");

    private static bool TryParseUtc(string tsUtc, out DateTimeOffset utc)
    {
        try
        {
            utc = DateTimeOffset.Parse(tsUtc, CultureInfo.InvariantCulture).ToUniversalTime();
            return true;
        }
        catch (FormatException)
        {
            utc = default;
            return false;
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
