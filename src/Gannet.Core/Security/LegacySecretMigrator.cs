namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 legacy v0 helper: moves plaintext credentials into the vault,
/// zeroes input buffers immediately, and NEVER persists transient session
/// cookies or tokens (THR-006).
/// </summary>
public sealed class LegacySecretMigrator
{
    private readonly ICredentialVault _vault;

    public LegacySecretMigrator(ICredentialVault vault) => _vault = vault;

    public async Task<CredentialRef> MigrateProxyPasswordAsync(
        CredentialScope scope, string host, int? port, string username,
        string plaintextPassword, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(plaintextPassword);
        using var secret = EphemeralSecretBuffer.FromUtf8Chars(plaintextPassword.AsSpan());
        try { return (await _vault.StoreAsync(scope, host, port, username, secret, null, ct)).Ref; }
        finally { secret.Dispose(); }
    }

    /// <summary>
    /// Drops transient browser session fields. Returns false when any were
    /// present so callers can log "re-entry required" without storing them.
    /// </summary>
    public static bool DiscardTransientSessionFields(params string?[] values)
    {
        var found = false;
        foreach (var value in values)
        {
            if (string.IsNullOrEmpty(value)) continue;
            found = true;
            // Strings are immutable; we cannot scrub them, but we guarantee
            // they are never copied into a store or journal by this helper.
        }
        return found;
    }

    public static void ZeroUtf8(char[] chars) => Array.Clear(chars);
}
