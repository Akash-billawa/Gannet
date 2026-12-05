using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1): persisted magnet_attempts and gid_history stores. These are
// JSON-file-backed with an explicit root, mirroring TorrentJournal's seam so
// unit tests never touch production %LOCALAPPDATA%\Gannet.
public sealed class GidRoleEntry
{
    public string gid { get; set; } = string.Empty;
    public string reaadm_id { get; set; } = string.Empty;
    public string role { get; set; } = "metadata"; // metadata | payload
    public DateTimeOffset linked_at { get; set; }
}

public sealed class ResolverStore
{
    private readonly string _root;
    private readonly string _attemptsPath;
    private readonly string _gidsPath;
    private readonly object _gate = new();
    private Dictionary<string, MagnetAttempt> _attempts = new(StringComparer.Ordinal);
    private Dictionary<string, GidRoleEntry> _gids = new(StringComparer.Ordinal);

    public ResolverStore(string root)
    {
        _root = root;
        _attemptsPath = Path.Combine(root, "magnet_attempts.json");
        _gidsPath = Path.Combine(root, "gid_history.json");
        Directory.CreateDirectory(root);
        Load();
    }

    public MagnetAttempt? Get(string reaadmId)
    {
        lock (_gate) return _attempts.TryGetValue(reaadmId, out var a) ? a : null;
    }

    public void Put(MagnetAttempt attempt)
    {
        lock (_gate) { _attempts[attempt.reaadm_id] = attempt; PersistAttempts(); }
    }

    public IReadOnlyList<MagnetAttempt> All()
    {
        lock (_gate) return _attempts.Values.ToList();
    }

    public MagnetAttempt? FindByInfoHash(string infohash)
    {
        lock (_gate) return _attempts.Values.FirstOrDefault(a => string.Equals(a.infohash, infohash, StringComparison.OrdinalIgnoreCase));
    }

    public void BindGid(string gid, string reaadmId, string role, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(gid)) return;
        lock (_gate)
        {
            _gids[gid] = new GidRoleEntry { gid = gid, reaadm_id = reaadmId, role = role, linked_at = now ?? DateTimeOffset.UtcNow };
            PersistGids();
        }
    }

    public GidRoleEntry? Gid(string gid)
    {
        lock (_gate) return _gids.TryGetValue(gid, out var e) ? e : null;
    }

    public IReadOnlyList<GidRoleEntry> GidsFor(string reaadmId)
    {
        lock (_gate) return _gids.Values.Where(g => g.reaadm_id == reaadmId).ToList();
    }

    public string? ResolveReaadmId(string gid)
    {
        lock (_gate) return _gids.TryGetValue(gid, out var e) ? e.reaadm_id : null;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_attemptsPath))
            {
                var dto = JsonSerializer.Deserialize<AttemptDto>(File.ReadAllText(_attemptsPath));
                if (dto?.entries is not null) foreach (var (k, v) in dto.entries) if (v is not null) _attempts[k] = v;
            }
            if (File.Exists(_gidsPath))
            {
                var dto = JsonSerializer.Deserialize<GidDto>(File.ReadAllText(_gidsPath));
                if (dto?.entries is not null) foreach (var (k, v) in dto.entries) if (v is not null) _gids[k] = v;
            }
        }
        catch { _attempts = new Dictionary<string, MagnetAttempt>(StringComparer.Ordinal); _gids = new Dictionary<string, GidRoleEntry>(StringComparer.Ordinal); }
    }

    private void PersistAttempts() => Persist(_attemptsPath, new AttemptDto { entries = _attempts });
    private void PersistGids() => Persist(_gidsPath, new GidDto { entries = _gids });
    private static void Persist<T>(string path, T dto)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JsonSerializer.Serialize(dto, JsonOpts)); } catch { }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private sealed class AttemptDto { public Dictionary<string, MagnetAttempt> entries { get; set; } = new(StringComparer.Ordinal); }
    private sealed class GidDto { public Dictionary<string, GidRoleEntry> entries { get; set; } = new(StringComparer.Ordinal); }
}
