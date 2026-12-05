namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 vault abstraction. Secrets are only ever exposed inside a scoped
/// callback; metadata listing never touches secret blobs and no reveal API exists.
/// </summary>
public interface ICredentialVault
{
    Task<CredentialMetadata> StoreAsync(
        CredentialScope scope,
        string host,
        int? port,
        string username,
        EphemeralSecretBuffer secret,
        CredentialRef? existingRef = null,
        CancellationToken ct = default);

    Task<bool> ExistsAsync(CredentialRef credentialRef, CancellationToken ct = default);

    Task<CredentialMetadata?> GetMetadataAsync(CredentialRef credentialRef, CancellationToken ct = default);

    Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null, CancellationToken ct = default);

    Task<(bool Found, TResult? Result)> UseSecretAsync<TResult>(
        CredentialRef credentialRef,
        VaultSecretConsumer<TResult> consumer,
        CancellationToken ct = default);

    Task<bool> DeleteAsync(CredentialRef credentialRef, CancellationToken ct = default);

    Task<int> PurgeAllAsync(CancellationToken ct = default);
}
