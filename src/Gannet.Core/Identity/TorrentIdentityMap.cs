using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Identity;

// TASK 0.72 (Phase B): stable reaadm_id <-> gid mapping with per-torrent GID
// history (C4). Rebuilt on add/restore; a GID remap keeps the same reaadm_id so
// the Journal timeline stays continuous across an engine restart / re-add.
public sealed class TorrentIdentityMap
{
    private readonly Dictionary<string, string> _gidToId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _idToGid = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _history = new(StringComparer.Ordinal);
    // TASK 0.73: a GID can be a metadata-phase GID or the payload GID that
    // aria2 creates after resolution (followedBy). Both map to ONE reaadm_id.
    private readonly Dictionary<string, string> _gidRoles = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public string Allocate(string? preferredId = null)
    {
        lock (_gate)
        {
            var id = string.IsNullOrWhiteSpace(preferredId) ? "reaadm-" + Guid.NewGuid().ToString("N") : preferredId!;
            if (!_history.ContainsKey(id)) _history[id] = new List<string>();
            return id;
        }
    }

    public void Bind(string reaadmId, string gid)
    {
        if (string.IsNullOrWhiteSpace(gid)) return;
        lock (_gate)
        {
            _gidToId[gid] = reaadmId;
            _idToGid[reaadmId] = gid;
            if (!_history.TryGetValue(reaadmId, out var h)) { h = new List<string>(); _history[reaadmId] = h; }
            if (!h.Contains(gid)) h.Add(gid);
        }
    }

    public string? Resolve(string gid)
    {
        lock (_gate) return _gidToId.TryGetValue(gid, out var id) ? id : null;
    }

    public string? CurrentGid(string reaadmId)
    {
        lock (_gate) return _idToGid.TryGetValue(reaadmId, out var gid) ? gid : null;
    }

    public IReadOnlyList<string> History(string reaadmId)
    {
        lock (_gate) return _history.TryGetValue(reaadmId, out var h) ? h.ToList() : Array.Empty<string>();
    }

    // True when this gid was already seen for the torrent (a re-add / remap).
    public bool IsRemap(string reaadmId, string gid)
    {
        lock (_gate) return _history.TryGetValue(reaadmId, out var h) && h.Contains(gid) && CurrentGid(reaadmId) != gid;
    }

    // TASK 0.73: bind a GID with its resolver role ("metadata" | "payload").
    public void BindWithRole(string reaadmId, string gid, string role)
    {
        Bind(reaadmId, gid);
        if (string.IsNullOrWhiteSpace(gid)) return;
        lock (_gate) _gidRoles[gid] = role;
    }

    public string? RoleOf(string gid)
    {
        lock (_gate) return _gidRoles.TryGetValue(gid, out var r) ? r : null;
    }

    // One torrent has at most one metadata GID and one payload GID; both
    // resolve to the same reaadm_id so the Timeline never shows two torrents.
    public bool LinksTwoRolesToOneTorrent(string reaadmId)
    {
        lock (_gate)
        {
            if (!_history.TryGetValue(reaadmId, out var h)) return false;
            var roles = h.Select(g => _gidRoles.TryGetValue(g, out var r) ? r : null)
                         .Where(r => r is not null).Distinct().Count();
            return roles >= 2;
        }
    }
}
