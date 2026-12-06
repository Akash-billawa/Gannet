using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.Persistence;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 DPAPI fallback backend: ciphertext + random salt + non-secret
/// metadata only, persisted through WP-1.1's atomic checksummed JSON store.
/// </summary>
public sealed class DpapiCredentialVault : ICredentialVault
{
    private const string StoreFile = "vault.dpapi.json";
    private static readonly JsonSerializerOptions MetaOptions = new() { WriteIndented = false };
    private readonly IAtomicJsonStore _store;

    private sealed record VaultFile(List<VaultRecord> Records);
    private sealed record VaultRecord(
        string Ref, string Scope, string Host, int? Port, string Username,
        string CreatedUtc, string UpdatedUtc, string Salt, string Ciphertext);

    public DpapiCredentialVault(IAtomicJsonStore store) => _store = store;

    public async Task<CredentialMetadata> StoreAsync(CredentialScope scope, string host, int? port, string username,
        EphemeralSecretBuffer secret, CredentialRef? existingRef = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.IsDisposed) throw new ObjectDisposedException(nameof(EphemeralSecretBuffer));
        var now = DateTimeOffset.UtcNow;
        var existing = existingRef.HasValue && CredentialRef.IsValid(existingRef.Value.Id)
            ? await GetMetadataAsync(existingRef.Value, ct) : null;
        var refValue = existing?.Ref ?? CredentialRef.CreateNew();
        var metadata = new CredentialMetadata(refValue, scope, host, port, username,
            existing?.CreatedUtc ?? now, now);

        var bytes = secret.Expose(static s => s.ToArray());
        var salt = RandomNumberGenerator.GetBytes(16);
        try
        {
            var entropy = Entropy(refValue.Id, salt);
            var ciphertext = NativeWin32Secrets.Protect(bytes, entropy);
            var file = await LoadAsync(ct);
            file.Records.RemoveAll(r => r.Ref == refValue.Id);
            file.Records.Add(new VaultRecord(refValue.Id, scope.ToString(), host, port, username ?? "",
                metadata.CreatedUtc.ToString("O"), metadata.UpdatedUtc.ToString("O"),
                Convert.ToBase64String(salt), Convert.ToBase64String(ciphertext)));
            await _store.SaveAsync(StoreFile, "vault", 1, file, ct);
            CryptographicOperations.ZeroMemory(ciphertext);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        return metadata;
    }

    public async Task<bool> ExistsAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        if (!CredentialRef.IsValid(credentialRef.Id)) return false;
        var file = await LoadAsync(ct);
        return file.Records.Any(r => r.Ref == credentialRef.Id);
    }

    public async Task<CredentialMetadata?> GetMetadataAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        if (!CredentialRef.IsValid(credentialRef.Id)) return null;
        var file = await LoadAsync(ct);
        var record = file.Records.FirstOrDefault(r => r.Ref == credentialRef.Id);
        return record is null ? null : ToMetadata(record);
    }

    public async Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null, CancellationToken ct = default)
    {
        var file = await LoadAsync(ct);
        return file.Records.Select(ToMetadata)
            .Where(m => scope is null || m.Scope == scope.Value).ToArray();
    }

    public async Task<(bool Found, TResult? Result)> UseSecretAsync<TResult>(CredentialRef credentialRef,
        VaultSecretConsumer<TResult> consumer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        if (!CredentialRef.IsValid(credentialRef.Id)) return (false, default);
        var file = await LoadAsync(ct);
        var record = file.Records.FirstOrDefault(r => r.Ref == credentialRef.Id);
        if (record is null) return (false, default);
        var salt = Convert.FromBase64String(record.Salt);
        var ciphertext = Convert.FromBase64String(record.Ciphertext);
        byte[] plain;
        try { plain = NativeWin32Secrets.Unprotect(ciphertext, Entropy(record.Ref, salt)); }
        catch (CryptographicException) { return (false, default); }
        finally { CryptographicOperations.ZeroMemory(ciphertext); }

        using var buffer = EphemeralSecretBuffer.FromBytes(plain);
        CryptographicOperations.ZeroMemory(plain);
        var exposed = buffer.Expose(static s => s.ToArray());
        try { return (true, consumer(ToMetadata(record), exposed)); }
        finally { CryptographicOperations.ZeroMemory(exposed); }
    }

    public async Task<bool> DeleteAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        var file = await LoadAsync(ct);
        var removed = file.Records.RemoveAll(r => r.Ref == credentialRef.Id) > 0;
        if (removed) await _store.SaveAsync(StoreFile, "vault", 1, file, ct);
        return removed;
    }

    public async Task<int> PurgeAllAsync(CancellationToken ct = default)
    {
        var file = await LoadAsync(ct);
        var count = file.Records.Count;
        file.Records.Clear();
        if (count > 0) await _store.SaveAsync(StoreFile, "vault", 1, file, ct);
        return count;
    }

    private static byte[] Entropy(string refId, byte[] salt)
        => SHA256.HashData(Encoding.UTF8.GetBytes("Gannet.DpapiVault.v1|" + refId + "|" + Convert.ToHexString(salt)));

    private async Task<VaultFile> LoadAsync(CancellationToken ct)
    {
        var loaded = await _store.LoadAsync<VaultFile>(StoreFile, ct);
        return loaded.Status == StoreLoadStatus.Valid && loaded.Value?.Records is not null
            ? loaded.Value : new VaultFile(new List<VaultRecord>());
    }

    private static CredentialMetadata ToMetadata(VaultRecord r)
        => new(new CredentialRef(r.Ref), Enum.Parse<CredentialScope>(r.Scope), r.Host, r.Port, r.Username,
            DateTimeOffset.Parse(r.CreatedUtc), DateTimeOffset.Parse(r.UpdatedUtc));
}
