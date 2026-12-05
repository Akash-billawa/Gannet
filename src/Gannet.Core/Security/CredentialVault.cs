namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 facade: Credential Manager for normal secrets, automatic DPAPI
/// fallback for oversized blobs or unavailable Credential Manager. Deletes
/// always clean both backends.
/// </summary>
public sealed class CredentialVault : ICredentialVault
{
    private readonly WindowsCredentialManagerVault _credMan;
    private readonly DpapiCredentialVault _dpapi;

    public CredentialVault(WindowsCredentialManagerVault credMan, DpapiCredentialVault dpapi)
    {
        _credMan = credMan;
        _dpapi = dpapi;
    }

    public async Task<CredentialMetadata> StoreAsync(CredentialScope scope, string host, int? port, string username,
        EphemeralSecretBuffer secret, CredentialRef? existingRef = null, CancellationToken ct = default)
    {
        var length = secret.Length;
        if (length > WindowsCredentialManagerVault.MaxSecretBytes)
            return await _dpapi.StoreAsync(scope, host, port, username, secret, existingRef, ct);
        try { return await _credMan.StoreAsync(scope, host, port, username, secret, existingRef, ct); }
        catch (InvalidOperationException) { return await _dpapi.StoreAsync(scope, host, port, username, secret, existingRef, ct); }
    }

    public async Task<bool> ExistsAsync(CredentialRef credentialRef, CancellationToken ct = default)
        => await _credMan.ExistsAsync(credentialRef, ct) || await _dpapi.ExistsAsync(credentialRef, ct);

    public async Task<CredentialMetadata?> GetMetadataAsync(CredentialRef credentialRef, CancellationToken ct = default)
        => await _credMan.GetMetadataAsync(credentialRef, ct) ?? await _dpapi.GetMetadataAsync(credentialRef, ct);

    public async Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null, CancellationToken ct = default)
    {
        var a = await _credMan.ListMetadataAsync(scope, ct);
        var b = await _dpapi.ListMetadataAsync(scope, ct);
        return a.Concat(b).GroupBy(m => m.Ref.Id).Select(g => g.First()).ToArray();
    }

    public async Task<(bool Found, TResult? Result)> UseSecretAsync<TResult>(CredentialRef credentialRef,
        VaultSecretConsumer<TResult> consumer, CancellationToken ct = default)
    {
        var credMan = await _credMan.UseSecretAsync(credentialRef, consumer, ct);
        return credMan.Found ? credMan : await _dpapi.UseSecretAsync(credentialRef, consumer, ct);
    }

    public async Task<bool> DeleteAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        var a = await _credMan.DeleteAsync(credentialRef, ct);
        var b = await _dpapi.DeleteAsync(credentialRef, ct);
        return a || b;
    }

    public async Task<int> PurgeAllAsync(CancellationToken ct = default)
        => await _credMan.PurgeAllAsync(ct) + await _dpapi.PurgeAllAsync(ct);
}
