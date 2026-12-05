using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using static Gannet.Core.Security.NativeWin32Secrets;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2 primary backend: Windows Credential Manager generic credentials,
/// local-machine persistence only, no cloud roaming (REQ-GOAL-006).
/// CredRead/CredEnumerate buffers are always released with CredFree.
/// </summary>
public sealed class WindowsCredentialManagerVault : ICredentialVault
{
    public const int MaxSecretBytes = 2048;
    private readonly string _targetPrefix;

    public WindowsCredentialManagerVault(string? targetPrefix = null)
        => _targetPrefix = string.IsNullOrWhiteSpace(targetPrefix) ? "Gannet:cred:v1:" : targetPrefix;

    private static readonly JsonSerializerOptions MetaOptions = new() { WriteIndented = false };

    public Task<CredentialMetadata> StoreAsync(CredentialScope scope, string host, int? port, string username,
        EphemeralSecretBuffer secret, CredentialRef? existingRef = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.IsDisposed) throw new ObjectDisposedException(nameof(EphemeralSecretBuffer));
        var refValue = existingRef.HasValue && CredentialRef.IsValid(existingRef.Value.Id) ? existingRef.Value : CredentialRef.CreateNew();
        var now = DateTimeOffset.UtcNow;
        CredentialMetadata metadata;
        if (existingRef.HasValue && CredentialRef.IsValid(existingRef.Value.Id))
        {
            var prior = GetMetadataAsync(refValue, ct).GetAwaiter().GetResult();
            metadata = new CredentialMetadata(refValue, scope, host, port, username, prior?.CreatedUtc ?? now, now);
        }
        else metadata = new CredentialMetadata(refValue, scope, host, port, username, now, now);

        var bytes = secret.Expose(static span => span.ToArray());
        if (bytes.Length > MaxSecretBytes)
            throw new ArgumentException($"Credential Manager payload exceeds {MaxSecretBytes} bytes.", nameof(secret));

        var target = Marshal.StringToHGlobalUni(_targetPrefix + refValue.Id);
        var comment = Marshal.StringToHGlobalUni(JsonSerializer.Serialize(metadata, MetaOptions));
        var user = Marshal.StringToHGlobalUni(username ?? "");
        var blob = Marshal.AllocHGlobal(bytes.Length == 0 ? 1 : bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new CREDENTIALW
            {
                Type = CredTypeGeneric,
                TargetName = target,
                Comment = comment,
                UserName = user,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine
            };
            if (!CredWrite(ref credential, 0)) throw new InvalidOperationException($"CredWrite failed ({Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(comment);
            Marshal.FreeHGlobal(user);
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
        return Task.FromResult(metadata);
    }

    public Task<bool> ExistsAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        if (!CredentialRef.IsValid(credentialRef.Id)) return Task.FromResult(false);
        var found = CredRead(_targetPrefix + credentialRef.Id, CredTypeGeneric, 0, out var ptr);
        if (found && ptr != IntPtr.Zero) CredFree(ptr);
        return Task.FromResult(found && ptr != IntPtr.Zero);
    }

    public Task<CredentialMetadata?> GetMetadataAsync(CredentialRef credentialRef, CancellationToken ct = default)
    {
        if (!CredentialRef.IsValid(credentialRef.Id)) return Task.FromResult<CredentialMetadata?>(null);
        if (!CredRead(_targetPrefix + credentialRef.Id, CredTypeGeneric, 0, out var ptr) || ptr == IntPtr.Zero)
            return Task.FromResult<CredentialMetadata?>(null);
        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIALW>(ptr);
            var comment = credential.Comment != IntPtr.Zero ? Marshal.PtrToStringUni(credential.Comment) : null;
            return Task.FromResult(ParseMetadata(comment));
        }
        finally { CredFree(ptr); }
    }

    public Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null, CancellationToken ct = default)
    {
        var result = new List<CredentialMetadata>();
        if (!CredEnumerate(_targetPrefix + "*", 0, out var count, out var array)) return Task.FromResult<IReadOnlyList<CredentialMetadata>>(result);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var targetPtr = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                var target = Marshal.PtrToStringUni(targetPtr);
                if (target is null || !CredRead(target, CredTypeGeneric, 0, out var ptr) || ptr == IntPtr.Zero) continue;
                try
                {
                    var credential = Marshal.PtrToStructure<CREDENTIALW>(ptr);
                    var meta = ParseMetadata(credential.Comment != IntPtr.Zero ? Marshal.PtrToStringUni(credential.Comment) : null);
                    if (meta is not null && (scope is null || meta.Scope == scope.Value)) result.Add(meta);
                }
                finally { CredFree(ptr); }
            }
        }
        finally { CredFree(array); }
        return Task.FromResult<IReadOnlyList<CredentialMetadata>>(result);
    }

    public Task<(bool Found, TResult? Result)> UseSecretAsync<TResult>(CredentialRef credentialRef,
        VaultSecretConsumer<TResult> consumer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        if (!CredentialRef.IsValid(credentialRef.Id) || !CredRead(_targetPrefix + credentialRef.Id, CredTypeGeneric, 0, out var ptr) || ptr == IntPtr.Zero)
            return Task.FromResult<(bool, TResult?)>((false, default));
        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIALW>(ptr);
            var meta = ParseMetadata(credential.Comment != IntPtr.Zero ? Marshal.PtrToStringUni(credential.Comment) : null)
                       ?? new CredentialMetadata(credentialRef, CredentialScope.SiteLogin, "", null, "", DateTimeOffset.MinValue, DateTimeOffset.MinValue);
            var bytes = credential.CredentialBlobSize > 0
                ? BlobCopy.Copy(credential.CredentialBlob, (int)credential.CredentialBlobSize)
                : Array.Empty<byte>();
            using var buffer = EphemeralSecretBuffer.FromBytes(bytes);
            CryptographicOperations.ZeroMemory(bytes);
            var exposed = buffer.Expose(static s => s.ToArray());
            try { return Task.FromResult<(bool, TResult?)>((true, consumer(meta, exposed))); }
            finally { CryptographicOperations.ZeroMemory(exposed); }
        }
        finally { CredFree(ptr); }
    }

    public Task<bool> DeleteAsync(CredentialRef credentialRef, CancellationToken ct = default)
        => Task.FromResult(CredentialRef.IsValid(credentialRef.Id) && CredDelete(_targetPrefix + credentialRef.Id, CredTypeGeneric, 0));

    public Task<int> PurgeAllAsync(CancellationToken ct = default)
    {
        var deleted = 0;
        if (CredEnumerate(_targetPrefix + "*", 0, out var count, out var array))
        {
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var target = Marshal.PtrToStringUni(Marshal.ReadIntPtr(array, i * IntPtr.Size));
                    if (target is not null && CredDelete(target, CredTypeGeneric, 0)) deleted++;
                }
            }
            finally { CredFree(array); }
        }
        return Task.FromResult(deleted);
    }

    private static CredentialMetadata? ParseMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<CredentialMetadata>(json, MetaOptions); }
        catch (JsonException) { return null; }
    }
}
