using System;
using System.Text.Json;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R5): a persisted deadline that survives a Gannet restart. The
// deadline is authoritative — aria2's surface error code (sometimes 2) is NOT
// used to decide timeout. deadline_source is always "resolver".
public sealed class ResolverDeadline
{
    public string reaadm_id { get; set; } = string.Empty;
    public string infohash { get; set; } = string.Empty;
    public DateTimeOffset deadline_utc { get; set; }
    public double timeout_s { get; set; } = 600;
    public string deadline_source { get; set; } = "resolver";
    public int peer_count_at_timeout { get; set; }
    public bool fired { get; set; }

    public bool IsExpired(DateTimeOffset now) => now >= deadline_utc;
    public double ElapsedSeconds(DateTimeOffset now) => Math.Max(0, (now - deadline_utc.AddSeconds(-timeout_s)).TotalSeconds);
}

// JSON-file-backed deadline map; explicit path keeps it unit-testable and
// under the single ProfileRoot in production.
public sealed class ResolverTimeoutTimer
{
    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, ResolverDeadline> _map = new(StringComparer.Ordinal);

    public ResolverTimeoutTimer(string path) { _path = path; Load(); }
    public string Path => _path;

    public void Set(ResolverDeadline deadline)
    {
        lock (_gate) { _map[deadline.reaadm_id] = deadline; Persist(); }
    }

    public ResolverDeadline? Get(string reaadmId)
    {
        lock (_gate) return _map.TryGetValue(reaadmId, out var d) ? d : null;
    }

    public bool TryFire(string reaadmId, int peerCount, DateTimeOffset now, out ResolverDeadline? deadline)
    {
        lock (_gate)
        {
            deadline = null;
            if (!_map.TryGetValue(reaadmId, out var d) || d.fired || !d.IsExpired(now)) return false;
            d.fired = true;
            d.peer_count_at_timeout = peerCount;
            deadline = d;
            Persist();
            return true;
        }
    }

    public void Remove(string reaadmId)
    {
        lock (_gate) { if (_map.Remove(reaadmId)) Persist(); }
    }

    public IReadOnlyList<string> Expired(DateTimeOffset now)
    {
        lock (_gate)
        {
            var list = new List<string>();
            foreach (var kv in _map) if (!kv.Value.fired && kv.Value.IsExpired(now)) list.Add(kv.Key);
            return list;
        }
    }

    private void Load()
    {
        try
        {
            if (!System.IO.File.Exists(_path)) return;
            var dto = JsonSerializer.Deserialize<DeadlineStoreDto>(System.IO.File.ReadAllText(_path));
            if (dto?.entries is null) return;
            foreach (var (k, v) in dto.entries) if (v is not null) _map[k] = v;
        }
        catch { _map = new Dictionary<string, ResolverDeadline>(StringComparer.Ordinal); }
    }

    private void Persist()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            var dto = new DeadlineStoreDto { entries = _map };
            System.IO.File.WriteAllText(_path, JsonSerializer.Serialize(dto, JsonOpts));
        }
        catch { /* best-effort; deadline stays in memory for this process */ }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private sealed class DeadlineStoreDto
    {
        public Dictionary<string, ResolverDeadline> entries { get; set; } = new(StringComparer.Ordinal);
    }
}
