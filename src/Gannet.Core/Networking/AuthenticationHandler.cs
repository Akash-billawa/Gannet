using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Errors;
using Gannet.Core.Security;

namespace Gannet.Core.Networking;

public enum AuthSchemeKind { None, Basic, Digest, NtlmNegotiate, Bearer }

/// <summary>
/// WP-2.2 credential-backed auth wiring (REQ-ENG-011, REQ-SEC-007/008).
/// Basic is HTTPS-only; Digest (MD5/SHA-256) and Bearer compute from vault
/// secret spans without retaining password strings.
/// </summary>
public sealed class AuthenticationHandler
{
    private readonly ICredentialVault _vault;
    private readonly IEphemeralSessionHeaderStore _sessions;

    public AuthenticationHandler(ICredentialVault vault, IEphemeralSessionHeaderStore sessions)
    {
        _vault = vault;
        _sessions = sessions;
    }

    public async Task<AuthApplyResult> ApplyAsync(HttpRequestMessage request, Uri origin, CredentialRef credential,
        AuthSchemeKind scheme, string? digestChallenge = null, CancellationToken ct = default)
    {
        if (scheme == AuthSchemeKind.Basic)
        {
            if (!origin.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                return AuthApplyResult.Refused(GannetErrorCode.ErrAuthInsecureHttp);
            var header = await _vault.UseSecretAsync(credential, (meta, secret) =>
            {
                var userBytes = Encoding.UTF8.GetBytes(meta.Username + ":");
                var combined = new byte[userBytes.Length + secret.Length];
                try
                {
                    userBytes.CopyTo(combined, 0);
                    secret.CopyTo(combined.AsSpan(userBytes.Length));
                    return "Basic " + Convert.ToBase64String(combined);
                }
                finally { CryptographicOperations.ZeroMemory(userBytes); CryptographicOperations.ZeroMemory(combined); }
            }, ct);
            if (!header.Found) return AuthApplyResult.Refused(GannetErrorCode.ErrAuthExpired);
            request.Headers.TryAddWithoutValidation("Authorization", header.Result);
            return AuthApplyResult.Success();
        }

        if (scheme == AuthSchemeKind.Digest)
        {
            if (string.IsNullOrWhiteSpace(digestChallenge)) return AuthApplyResult.Refused(GannetErrorCode.ErrAuthExpired);
            var header = await _vault.UseSecretAsync(credential, (meta, secret) =>
                BuildDigest(origin, meta.Username, secret, digestChallenge), ct);
            if (!header.Found) return AuthApplyResult.Refused(GannetErrorCode.ErrAuthExpired);
            request.Headers.TryAddWithoutValidation("Authorization", header.Result);
            return AuthApplyResult.Success();
        }

        if (scheme == AuthSchemeKind.Bearer)
        {
            var applied = false;
            _sessions.TryUseOriginHeaders(ExtractDownloadId(request), origin, (cookie, auth) =>
            {
                if (auth.Length == 0) return;
                request.Headers.TryAddWithoutValidation("Authorization", Encoding.UTF8.GetString(auth));
                applied = true;
            });
            return applied ? AuthApplyResult.Success() : AuthApplyResult.Refused(GannetErrorCode.ErrAuthExpired);
        }

        // NTLM/Negotiate: CredentialCache is scoped to this exact origin so tokens
        // are never replayed to a cross-origin redirect target.
        var credHeader = await _vault.UseSecretAsync(credential, (meta, secret) =>
            (meta.Username, Encoding.UTF8.GetString(secret)), ct);
        if (!credHeader.Found) return AuthApplyResult.Refused(GannetErrorCode.ErrAuthExpired);
        var cache = new CredentialCache();
        cache.Add(origin, "NTLM", new NetworkCredential(credHeader.Result.Item1, credHeader.Result.Item2));
        cache.Add(origin, "Negotiate", new NetworkCredential(credHeader.Result.Item1, credHeader.Result.Item2));
        request.Headers.Authorization = new AuthenticationHeaderValue("Negotiate");
        return AuthApplyResult.Success(cache);
    }

    private static Guid ExtractDownloadId(HttpRequestMessage request)
        => request.Options.TryGetValue(new HttpRequestOptionsKey<Guid>("Gannet.DownloadId"), out var id) ? id : Guid.Empty;

    private static string BuildDigest(Uri uri, string username, ReadOnlySpan<byte> secret, string challenge)
    {
        var parts = ParseChallenge(challenge);
        var algorithm = parts.GetValueOrDefault("algorithm", "MD5").Equals("SHA-256", StringComparison.OrdinalIgnoreCase)
            ? HashAlgorithmName.SHA256 : HashAlgorithmName.MD5;
        var realm = parts.GetValueOrDefault("realm", "");
        var nonce = parts.GetValueOrDefault("nonce", "");
        var qop = parts.GetValueOrDefault("qop", "");
        var opaque = parts.GetValueOrDefault("opaque", "");
        var cnonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var nc = "00000001";

        var ha1 = Hex(Hash(algorithm, Encoding.UTF8.GetBytes(username + ":" + realm + ":") , secret, Array.Empty<byte>()));
        var ha2 = Hex(Hash(algorithm, Encoding.UTF8.GetBytes(requestMethodPlaceholder + ":" + uri.AbsolutePath), Array.Empty<byte>(), Array.Empty<byte>()));
        var response = qop.Length > 0
            ? Hex(Hash(algorithm, Encoding.UTF8.GetBytes(ha1 + ":" + nonce + ":" + nc + ":" + cnonce + ":" + qop + ":" + ha2), Array.Empty<byte>(), Array.Empty<byte>()))
            : Hex(Hash(algorithm, Encoding.UTF8.GetBytes(ha1 + ":" + nonce + ":" + ha2), Array.Empty<byte>(), Array.Empty<byte>()));
        var sb = new StringBuilder($"Digest username=\"{username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri.AbsolutePath}\", response=\"{response}\"");
        if (opaque.Length > 0) sb.Append($", opaque=\"{opaque}\"");
        if (qop.Length > 0) sb.Append($", qop={qop}, nc={nc}, cnonce=\"{cnonce}\"");
        sb.Append($", algorithm={(algorithm == HashAlgorithmName.SHA256 ? "SHA-256" : "MD5")}");
        return sb.ToString();
    }

    private const string requestMethodPlaceholder = "GET";

    private static Dictionary<string, string> ParseChallenge(string challenge)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = challenge.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase) ? challenge[7..] : challenge;
        foreach (var piece in body.Split(','))
        {
            var eq = piece.IndexOf('=');
            if (eq <= 0) continue;
            result[piece[..eq].Trim()] = piece[(eq + 1)..].Trim().Trim('"');
        }
        return result;
    }

    private static byte[] Hash(HashAlgorithmName alg, byte[] first, ReadOnlySpan<byte> secret, byte[] tail)
    {
        using var hash = IncrementalHash.CreateHash(alg);
        hash.AppendData(first);
        if (!secret.IsEmpty) hash.AppendData(secret);
        if (tail.Length > 0) hash.AppendData(tail);
        return hash.GetHashAndReset();
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}

public sealed record AuthApplyResult(bool Applied, GannetErrorCode? RefusalCode, CredentialCache? Cache = null)
{
    public static AuthApplyResult Success(CredentialCache? cache = null) => new(true, null, cache);
    public static AuthApplyResult Refused(GannetErrorCode code) => new(false, code);
}
