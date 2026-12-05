using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.Persistence;

/// <summary>
/// WP-1.1 append-only post-write checkpoint journal: NDJSON lines with a
/// per-line CRC32, 512 KiB / 2 s flush cadence, monotonic offsets, torn-append
/// recovery, snapshot-before-truncate compaction and disk-full signalling.
/// </summary>
public sealed class CheckpointJournal : ICheckpointJournal
{
    private readonly PersistenceOptions _options;
    private readonly TimeProvider _time;
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<(Guid DownloadId, int SegmentIndex),
        (long Offset, DateTimeOffset At, string? EntityTag, string? ContentHash)> _last = new();
    private readonly List<CheckpointRecord> _pending = new();
    private long _seq;
    private DateTimeOffset _lastFlush;

    public CheckpointJournal(PersistenceOptions options, TimeProvider? timeProvider = null)
    {
        _options = options;
        _time = timeProvider ?? TimeProvider.System;
        _path = System.IO.Path.Combine(options.StateDirectory, "checkpoints.ndjson");
        _lastFlush = _time.GetUtcNow();
    }

    public string Path => _path;

    public async ValueTask RecordPostWriteAsync(Guid downloadId, int segmentIndex, long confirmedByteOffset,
        string? entityTag = null, string? contentHash = null,
        bool forceFlush = false, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var key = (downloadId, segmentIndex);
            if (_last.TryGetValue(key, out var prior))
            {
                if (confirmedByteOffset < prior.Offset)
                    throw new InvalidOperationException("Checkpoint offset must be monotonic for a segment; use RecordSegmentResetAsync.");
                if (confirmedByteOffset == prior.Offset) return;
            }
            var now = _time.GetUtcNow();
            _last[key] = (confirmedByteOffset, now, entityTag, contentHash);
            _pending.Add(new CheckpointRecord
            {
                Seq = ++_seq,
                Timestamp = now.ToString("O", CultureInfo.InvariantCulture),
                DownloadId = downloadId.ToString("N"),
                SegmentIndex = segmentIndex,
                Offset = confirmedByteOffset,
                EntityTag = entityTag,
                ContentHash = contentHash
            });

            var byteDelta = confirmedByteOffset - (prior.Offset > 0 ? prior.Offset : 0);
            if (forceFlush || byteDelta >= _options.ByteInterval || now - _lastFlush >= _options.TimeInterval)
                await FlushLockedAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async ValueTask RecordSegmentResetAsync(Guid downloadId, int segmentIndex, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            // A reset must be durable: otherwise replay would still trust the
            // pre-reset offset from an earlier journal entry.
            _last.Remove((downloadId, segmentIndex));
            _pending.Add(new CheckpointRecord
            {
                Seq = ++_seq,
                Timestamp = _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
                DownloadId = downloadId.ToString("N"),
                SegmentIndex = segmentIndex,
                Offset = 0,
                Reset = true
            });
            await FlushLockedAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async ValueTask FlushPendingAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { await FlushLockedAsync(ct); }
        finally { _gate.Release(); }
    }

    private async Task FlushLockedAsync(CancellationToken ct)
    {
        if (_pending.Count == 0) { _lastFlush = _time.GetUtcNow(); return; }
        var sb = new StringBuilder();
        foreach (var record in _pending)
        {
            var json = JsonSerializer.Serialize(record, AtomicJsonStore.CanonicalOptions);
            var crc = Crc32Ieee.Compute(Encoding.UTF8.GetBytes(json)).ToString("x8", CultureInfo.InvariantCulture);
            sb.Append(crc).Append('|').Append(json).Append('\n');
        }
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        try
        {
            await using var fs = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read,
                4096, FileOptions.WriteThrough | FileOptions.Asynchronous);
            await fs.WriteAsync(bytes, ct);
            await fs.FlushAsync(ct);
            fs.Flush(flushToDisk: true);
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 0x0070 or 0x0027)
        {
            throw new PersistenceDiskFullException("Checkpoint journal is full.", ex);
        }
        _lastFlush = _time.GetUtcNow();
        _pending.Clear();
    }

    public async Task<JournalReplayResult> ReplayAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var entries = new Dictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry>();
            var warnings = new List<string>();
            int trailing = 0, interior = 0;
            if (!File.Exists(_path)) return new JournalReplayResult { Entries = entries };

            var lines = await File.ReadAllLinesAsync(_path, ct);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                var pipe = line.IndexOf('|');
                uint expectedCrc = 0;
                var ok = pipe == 8 && uint.TryParse(line.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out expectedCrc);
                var json = ok ? line[(pipe + 1)..] : "";
                if (ok)
                {
                    var actual = Crc32Ieee.Compute(Encoding.UTF8.GetBytes(json));
                    ok = actual == expectedCrc;
                }
                CheckpointRecord? record = null;
                if (ok)
                {
                    try { record = JsonSerializer.Deserialize<CheckpointRecord>(json, AtomicJsonStore.CanonicalOptions); }
                    catch (JsonException) { ok = false; }
                }
                if (!ok || record is null || !Guid.TryParseExact(record.DownloadId, "N", out var id))
                {
                    if (i == lines.Length - 1)
                    {
                        trailing++;
                        continue; // classic torn trailing append
                    }
                    interior++;
                    warnings.Add($"Discarded corrupt interior checkpoint line {i + 1}.");
                    TryQuarantineJournal();
                    continue;
                }
                var key = (id, record.SegmentIndex);
                if (record.Reset)
                {
                    entries.Remove(key);
                    continue;
                }
                if (!entries.TryGetValue(key, out var existing) || record.Seq >= existing.Seq)
                    entries[key] = new CheckpointEntry(id, record.SegmentIndex, record.Offset, record.Seq,
                        record.EntityTag, record.ContentHash);
            }
            return new JournalReplayResult
            {
                Entries = entries,
                DiscardedTrailingLines = trailing,
                DiscardedInteriorLines = interior,
                Warnings = warnings
            };
        }
        finally { _gate.Release(); }
    }

    private void TryQuarantineJournal()
    {
        try
        {
            Directory.CreateDirectory(_options.CorruptDirectory);
            var dest = System.IO.Path.Combine(_options.CorruptDirectory,
                $"checkpoints.{_time.GetUtcNow():yyyyMMddHHmmss}.corrupt");
            File.Copy(_path, dest, overwrite: true);
        }
        catch { }
    }

    public async Task CompactAsync(Func<IReadOnlyDictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry>, Task> commitSnapshotAsync, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await FlushLockedAsync(ct);
            var snapshot = new Dictionary<(Guid DownloadId, int SegmentIndex), CheckpointEntry>();
            foreach (var kv in _last)
                snapshot[kv.Key] = new CheckpointEntry(kv.Key.DownloadId, kv.Key.SegmentIndex, kv.Value.Offset, 0,
                    kv.Value.EntityTag, kv.Value.ContentHash);

            // Snapshot first. Only after it commits do we truncate the journal.
            await commitSnapshotAsync(snapshot);

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            await using var fs = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read,
                4096, FileOptions.WriteThrough | FileOptions.Asynchronous);
            await fs.FlushAsync(ct);
            fs.Flush(flushToDisk: true);
            _seq = 0;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        try { await FlushPendingAsync(); } catch { }
        _gate.Dispose();
    }
}

/// <summary>Standard IEEE CRC-32 (reflected polynomial 0xEDB88320).</summary>
internal static class Crc32Ieee
{
    private static readonly uint[] Table = Build();
    private static uint[] Build()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
    public static uint Compute(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}
