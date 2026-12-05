namespace Gannet.Core.Security;

/// <summary>
/// RAM-only, origin-bound store for browser-forwarded Cookie / Authorization /
/// Proxy-Authorization headers. Nothing is ever written to disk (REQ-SEC-007).
/// </summary>
public interface IEphemeralSessionHeaderStore : IDisposable
{
    void SetHeaders(Guid downloadId, Uri originUri,
        EphemeralSecretBuffer? cookieHeader = null,
        EphemeralSecretBuffer? authorizationHeader = null,
        EphemeralSecretBuffer? proxyAuthorizationHeader = null,
        TimeSpan? ttl = null);

    bool TryUseOriginHeaders(Guid downloadId, Uri targetUri,
        OriginHeaderAction applyCookieAndAuth);

    bool TryUseProxyAuthorization(Guid downloadId, SecretAction applyProxyAuth);

    bool PurgeDownload(Guid downloadId);
    int PurgeExpired();
    void PurgeAll();
    int ActiveEntryCount { get; }
}
