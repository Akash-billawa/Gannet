using System.Security.Cryptography;
using System.Text;

namespace Gannet.Core.Security;

public enum CredentialScope { SiteLogin, ProxyAuth, FtpLogin }

/// <summary>Opaque, validated credential identifier. Never contains a secret.</summary>
public readonly record struct CredentialRef(string Id)
{
    private const string Prefix = "cred_v1_";
    public static CredentialRef CreateNew()
        => new(Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());

    public static bool IsValid(string? id)
        => id is not null && id.Length == Prefix.Length + 32
           && id.StartsWith(Prefix, StringComparison.Ordinal)
           && id.AsSpan(Prefix.Length).ToArray().All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

}

public sealed record CredentialMetadata(
    CredentialRef Ref,
    CredentialScope Scope,
    string Host,
    int? Port,
    string Username,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public readonly record struct OriginKey(string Scheme, string Host, int Port)
{
    public static OriginKey FromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var scheme = uri.Scheme.ToLowerInvariant();
        var host = uri.Host.ToLowerInvariant();
        var port = uri.IsDefaultPort
            ? scheme switch { "https" => 443, "ftp" => 21, _ => 80 }
            : uri.Port;
        return new OriginKey(scheme, host, port);
    }

    public bool Matches(Uri target) => FromUri(target).Equals(this);
}

public sealed record SessionHeaderSnapshot(
    Guid DownloadId,
    OriginKey Origin,
    int CookieLength,
    int AuthorizationLength,
    int ProxyAuthorizationLength,
    DateTimeOffset ExpiresUtc);
