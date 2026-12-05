using System.Text.Json;
using System.Text.Json.Nodes;
using Gannet.Core.Persistence;
using Gannet.Core.Security;

namespace Gannet.Shell.Services;

/// <summary>WP-M3a / DEBT-1.2-SHELL: Shell credentials live only in the Core vault.</summary>
public sealed class ShellCredentialStore
{
    private readonly ICredentialVault _vault;
    private readonly IAtomicJsonStore _store;

    public ShellCredentialStore(ICredentialVault vault, IAtomicJsonStore store)
    {
        _vault = vault;
        _store = store;
    }

    public async Task<CredentialMetadata> StoreProxyAsync(string host, int? port, string username,
        string password, CredentialRef? existing = null, CancellationToken ct = default)
    {
        using var secret = EphemeralSecretBuffer.FromUtf8Chars(password.AsSpan());
        var metadata = await _vault.StoreAsync(CredentialScope.ProxyAuth, host, port, username, secret, existing, ct)
            .ConfigureAwait(false);
        return metadata;
    }

    public async Task<CredentialMetadata> StoreSiteLoginAsync(string host, int? port, string username,
        string password, CredentialRef? existing = null, CancellationToken ct = default)
    {
        using var secret = EphemeralSecretBuffer.FromUtf8Chars(password.AsSpan());
        return await _vault.StoreAsync(CredentialScope.SiteLogin, host, port, username, secret, existing, ct)
            .ConfigureAwait(false);
    }

    public Task<IReadOnlyList<CredentialMetadata>> ListMetadataAsync(CredentialScope? scope = null,
        CancellationToken ct = default) => _vault.ListMetadataAsync(scope, ct);

    public Task<bool> DeleteAsync(CredentialRef reference, CancellationToken ct = default)
        => _vault.DeleteAsync(reference, ct);

    /// <summary>Migrates a legacy plaintext password field into the vault and scrubs the JSON file.</summary>
    public async Task<int> MigrateLegacyPlaintextAsync(string settingsFileName,
        IReadOnlyDictionary<string, (CredentialScope Scope, string Host, int? Port, string Username)> fields,
        CancellationToken ct = default)
    {
        var raw = await _store.LoadAsync<JsonElement>(settingsFileName, ct).ConfigureAwait(false);
        if (raw.Status != StoreLoadStatus.Valid || raw.Value.ValueKind == JsonValueKind.Undefined) return 0;
        var root = JsonNode.Parse(raw.Value.GetRawText()) as JsonObject;
        if (root is null) return 0;
        var migrated = 0;
        foreach (var pair in fields)
        {
            var matchedKey = pair.Key;
            if (!root.TryGetPropertyValue(matchedKey, out var node))
            {
                matchedKey = char.ToLowerInvariant(pair.Key[0]) + pair.Key[1..];
                root.TryGetPropertyValue(matchedKey, out node);
            }
            if (node is not JsonValue value) continue;
            var plaintext = value.TryGetValue<string>(out var text) ? text : null;
            if (string.IsNullOrEmpty(plaintext)) continue;
            using var secret = EphemeralSecretBuffer.FromUtf8Chars(plaintext.AsSpan());
            var metadata = await _vault.StoreAsync(pair.Value.Scope, pair.Value.Host, pair.Value.Port,
                pair.Value.Username, secret, null, ct).ConfigureAwait(false);
            root[matchedKey] = metadata.Ref.Id;
            migrated++;
        }
        using var document = JsonDocument.Parse(root.ToJsonString());
        await _store.SaveElementAsync(settingsFileName, "settings", 1, document.RootElement, ct)
            .ConfigureAwait(false);
        return migrated;
    }
}
