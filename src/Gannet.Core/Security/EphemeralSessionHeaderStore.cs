using System.Security.Cryptography;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 origin-bound session header store. Cross-origin or scheme-downgrade
/// requests return false without ever exposing Cookie/Authorization (REQ-SEC-002).
/// </summary>
public sealed class EphemeralSessionHeaderStore : IEphemeralSessionHeaderStore
{
    public const int MaxHeaderBytes = 32 * 1024;
    public const int MaxEntries = 500;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(30);

    private sealed class Entry
    {
        public required OriginKey Origin;
        public EphemeralSecretBuffer? Cookie;
        public EphemeralSecretBuffer? Authorization;
        public EphemeralSecretBuffer? ProxyAuthorization;
        public DateTimeOffset ExpiresUtc;
        public DateTimeOffset CreatedUtc;
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = new();
    private readonly TimeProvider _time;
    private bool _disposed;

    public EphemeralSessionHeaderStore(TimeProvider? timeProvider = null) => _time = timeProvider ?? TimeProvider.System;

    public int ActiveEntryCount { get { lock (_gate) return _entries.Count; } }

    public void SetHeaders(Guid downloadId, Uri originUri,
        EphemeralSecretBuffer? cookieHeader = null,
        EphemeralSecretBuffer? authorizationHeader = null,
        EphemeralSecretBuffer? proxyAuthorizationHeader = null,
        TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(originUri);
        if (originUri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Session headers require an http/https origin.", nameof(originUri));
        Validate(cookieHeader);
        Validate(authorizationHeader);
        Validate(proxyAuthorizationHeader);

        lock (_gate)
        {
            ThrowIfDisposed();
            PurgeExpiredLocked();
            var origin = OriginKey.FromUri(originUri);
            if (_entries.TryGetValue(downloadId, out var prior)) DisposeEntry(prior);
            else if (_entries.Count >= MaxEntries)
                throw new InvalidOperationException("Session header store is saturated.");

            _entries[downloadId] = new Entry
            {
                Origin = origin,
                Cookie = Copy(cookieHeader),
                Authorization = Copy(authorizationHeader),
                ProxyAuthorization = Copy(proxyAuthorizationHeader),
                CreatedUtc = _time.GetUtcNow(),
                ExpiresUtc = _time.GetUtcNow() + (ttl ?? DefaultTtl)
            };
        }
    }

    private static void Validate(EphemeralSecretBuffer? buffer)
    {
        if (buffer is null) return;
        if (buffer.IsDisposed) throw new ObjectDisposedException(nameof(EphemeralSecretBuffer));
        if (buffer.Length > MaxHeaderBytes) throw new ArgumentException("Header exceeds 32 KiB.", nameof(buffer));
    }

    private static EphemeralSecretBuffer? Copy(EphemeralSecretBuffer? source)
    {
        if (source is null) return null;
        var temp = source.Expose(static s => s.ToArray());
        try { return EphemeralSecretBuffer.FromBytes(temp); }
        finally { CryptographicOperations.ZeroMemory(temp); }
    }

    public bool TryUseOriginHeaders(Guid downloadId, Uri targetUri,
        OriginHeaderAction applyCookieAndAuth)
    {
        ArgumentNullException.ThrowIfNull(targetUri);
        ArgumentNullException.ThrowIfNull(applyCookieAndAuth);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_entries.TryGetValue(downloadId, out var entry)) return false;
            if (entry.ExpiresUtc <= _time.GetUtcNow()) { RemoveLocked(downloadId); return false; }
            if (!entry.Origin.Matches(targetUri)) return false; // cross-origin / downgrade -> no headers

            var cookie = entry.Cookie?.Expose(static s => s.ToArray()) ?? Array.Empty<byte>();
            var auth = entry.Authorization?.Expose(static s => s.ToArray()) ?? Array.Empty<byte>();
            try { applyCookieAndAuth(cookie, auth); return true; }
            finally
            {
                CryptographicOperations.ZeroMemory(cookie);
                CryptographicOperations.ZeroMemory(auth);
            }
        }
    }

    public bool TryUseProxyAuthorization(Guid downloadId, SecretAction applyProxyAuth)
    {
        ArgumentNullException.ThrowIfNull(applyProxyAuth);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_entries.TryGetValue(downloadId, out var entry) || entry.ProxyAuthorization is null) return false;
            if (entry.ExpiresUtc <= _time.GetUtcNow()) { RemoveLocked(downloadId); return false; }
            var bytes = entry.ProxyAuthorization.Expose(static s => s.ToArray());
            try { applyProxyAuth(bytes); return true; }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }

    public bool PurgeDownload(Guid downloadId)
    {
        lock (_gate) { ThrowIfDisposed(); return RemoveLocked(downloadId); }
    }

    public int PurgeExpired()
    {
        lock (_gate) { ThrowIfDisposed(); return PurgeExpiredLocked(); }
    }

    private int PurgeExpiredLocked()
    {
        var now = _time.GetUtcNow();
        var expired = _entries.Where(kv => kv.Value.ExpiresUtc <= now).Select(kv => kv.Key).ToArray();
        foreach (var id in expired) RemoveLocked(id);
        return expired.Length;
    }

    private bool RemoveLocked(Guid id)
    {
        if (!_entries.Remove(id, out var entry)) return false;
        DisposeEntry(entry);
        return true;
    }

    private static void DisposeEntry(Entry entry)
    {
        entry.Cookie?.Dispose();
        entry.Authorization?.Dispose();
        entry.ProxyAuthorization?.Dispose();
    }

    public void PurgeAll()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            foreach (var entry in _entries.Values) DisposeEntry(entry);
            _entries.Clear();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EphemeralSessionHeaderStore));
    }

    public void Dispose()
    {
        if (_disposed) return;
        PurgeAll();
        _disposed = true;
    }
}
