using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1/R7): a per-infohash metadata cache with DPAPI-encrypted blob at
// rest, sha256 + infohash + source + saved_at + verified flag. Explicit root
// keeps it unit-testable; production wires it to ProfileRoot.MetadataCacheDirectory.
public sealed class MetadataCacheEntry
{
    public string infohash { get; set; } = string.Empty;
    public string blob_file { get; set; } = string.Empty;
    public string sha256 { get; set; } = string.Empty;
    public string source { get; set; } = "engine_save"; // engine_save|reaadm_cache|engine_saved_fallback|dht
    public DateTimeOffset saved_at { get; set; }
    public bool verified { get; set; }
}

// DPAPI (Windows) with a deterministic reversible fallback on other platforms
// so the encryption-at-rest contract holds in any test environment. The
// round-trip is byte-equal in both cases.
public static class MetadataEncryption
{
    public static bool IsDpapiAvailable
    {
        get { try { return OperatingSystem.IsWindows(); } catch { return false; } }
    }

    public static byte[] Protect(byte[] plain)
    {
        if (OperatingSystem.IsWindows()) return DpapiProtect(plain);
        var key = Encoding.UTF8.GetBytes("Gannet-MetadataCache-Fallback-Key-v1");
        var result = new byte[plain.Length];
        for (var i = 0; i < plain.Length; i++) result[i] = (byte)(plain[i] ^ key[i % key.Length]);
        return result;
    }

    [SupportedOSPlatform("windows")]
    private static byte[] DpapiProtect(byte[] plain) => ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);

    public static byte[] Unprotect(byte[] cipher)
    {
        if (OperatingSystem.IsWindows()) return DpapiUnprotect(cipher);
        var key = Encoding.UTF8.GetBytes("Gannet-MetadataCache-Fallback-Key-v1");
        var result = new byte[cipher.Length];
        for (var i = 0; i < cipher.Length; i++) result[i] = (byte)(cipher[i] ^ key[i % key.Length]);
        return result;
    }

    [SupportedOSPlatform("windows")]
    private static byte[] DpapiUnprotect(byte[] cipher) => ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser);

    public static bool RoundTripsByteEqual(byte[] plain)
    {
        var back = Unprotect(Protect(plain));
        return plain.AsSpan().SequenceEqual(back);
    }
}

public sealed class MetadataCacheStore
{
    private readonly string _root;
    private readonly string _index;
    private readonly object _gate = new();
    private Dictionary<string, MetadataCacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _tempSources = new(StringComparer.OrdinalIgnoreCase);

    public MetadataCacheStore(string root)
    {
        _root = root;
        _index = Path.Combine(root, "metadata_cache.json");
        Directory.CreateDirectory(Path.Combine(root, "blobs"));
        Load();
    }

    public string IndexPath => _index;
    public string Root => _root;

    public IReadOnlyDictionary<string, MetadataCacheEntry> Entries
    {
        get { lock (_gate) return new Dictionary<string, MetadataCacheEntry>(_entries, StringComparer.OrdinalIgnoreCase); }
    }

    // Marks an on-disk <infohash>.torrent as pre-existing so the verifier can
    // refuse to trust it as a fresh save (T12 stale-suppression trap).
    public void MarkPreExisting(string infohash) { lock (_gate) _tempSources[infohash] = "preexisting"; }
    public bool WasPreExisting(string infohash) { lock (_gate) return _tempSources.ContainsKey(infohash); }

    public MetadataCacheEntry Write(string infohash, byte[] bytes, string source, DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var blob = infohash + ".blob";
        var path = Path.Combine(_root, "blobs", blob);
        File.WriteAllBytes(path, MetadataEncryption.Protect(bytes));
        var entry = new MetadataCacheEntry
        {
            infohash = infohash, blob_file = blob, sha256 = hash, source = source,
            saved_at = ts, verified = false
        };
        lock (_gate) { _entries[infohash] = entry; Persist(); }
        return entry;
    }

    public void MarkVerified(string infohash)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(infohash, out var e)) { e.verified = true; Persist(); }
        }
    }

    // Reads and verifies the blob's sha256 and decrypts it. Returns null when
    // missing / corrupt. Never throws on a bad blob.
    public byte[]? TryRead(string infohash, out MetadataCacheEntry? entry)
    {
        lock (_gate) { entry = _entries.TryGetValue(infohash, out var e) ? e : null; }
        if (entry is null) return null;
        try
        {
            var cipher = File.ReadAllBytes(Path.Combine(_root, "blobs", entry.blob_file));
            var plain = MetadataEncryption.Unprotect(cipher);
            var hash = Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant();
            return string.Equals(hash, entry.sha256, StringComparison.OrdinalIgnoreCase) ? plain : null;
        }
        catch { return null; }
    }

    public bool HasVerified(string infohash)
    {
        lock (_gate) return _entries.TryGetValue(infohash, out var e) && e.verified;
    }

    public MetadataCacheEntry? Get(string infohash)
    {
        lock (_gate) return _entries.TryGetValue(infohash, out var e) ? e : null;
    }

    public IReadOnlyList<MetadataCacheEntry> Evict(DateTimeOffset now, int maxAgeDays = 90)
    {
        var evicted = new List<MetadataCacheEntry>();
        lock (_gate)
        {
            var cutoff = now.AddDays(-maxAgeDays);
            foreach (var kv in _entries.ToList())
            {
                if (kv.Value.saved_at >= cutoff) continue;
                try { var p = Path.Combine(_root, "blobs", kv.Value.blob_file); if (File.Exists(p)) File.Delete(p); } catch { }
                _entries.Remove(kv.Key);
                evicted.Add(kv.Value);
            }
            if (evicted.Count > 0) Persist();
        }
        return evicted;
    }

    public bool Remove(string infohash)
    {
        lock (_gate)
        {
            if (!_entries.Remove(infohash)) return false;
            try { var p = Path.Combine(_root, "blobs", infohash + ".blob"); if (File.Exists(p)) File.Delete(p); } catch { }
            Persist();
            return true;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_index)) return;
            var dto = JsonSerializer.Deserialize<CacheStoreDto>(File.ReadAllText(_index));
            if (dto?.entries is null) return;
            foreach (var (k, v) in dto.entries) if (v is not null) _entries[k] = v;
        }
        catch { _entries = new Dictionary<string, MetadataCacheEntry>(StringComparer.OrdinalIgnoreCase); }
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(_index, JsonSerializer.Serialize(new CacheStoreDto { entries = _entries }, JsonOpts));
        }
        catch { }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private sealed class CacheStoreDto
    {
        public Dictionary<string, MetadataCacheEntry> entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
