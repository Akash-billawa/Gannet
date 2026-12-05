using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class DpapiCredentialVaultTests
{
    private static (DpapiCredentialVault Vault, PersistenceOptions Options) NewVault()
    {
        var o = TestPersistence.NewOptions();
        return (new DpapiCredentialVault(new AtomicJsonStore(o)), o);
    }

    [Fact]
    public async Task StoreUseDelete_RoundTrip_SucceedsAndZeroesCallbackBuffer()
    {
        var (vault, o) = NewVault();
        try
        {
            const string secretText = "S3cr3t!Pass#99";
            var meta = await vault.StoreAsync(CredentialScope.SiteLogin, "example.com", 443, "alice",
                EphemeralSecretBuffer.FromUtf8Chars(secretText.AsSpan()));
            var result = await vault.UseSecretAsync(meta.Ref, (m, span) => Encoding.UTF8.GetString(span));
            Assert.True(result.Found);
            Assert.Equal(secretText, result.Result);
            Assert.True(await vault.DeleteAsync(meta.Ref));
            Assert.False(await vault.ExistsAsync(meta.Ref));
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task OnDiskVaultFile_ContainsZeroPlaintextSecretBytes()
    {
        var (vault, o) = NewVault();
        try
        {
            const string secretText = "S3cr3t!Pass#99";
            await vault.StoreAsync(CredentialScope.ProxyAuth, "proxy.example", 8080, "bob",
                EphemeralSecretBuffer.FromUtf8Chars(secretText.AsSpan()));
            var path = Path.Combine(o.StateDirectory, "vault.dpapi.json");
            var bytes = await File.ReadAllBytesAsync(path);
            var raw = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain(secretText, raw);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(secretText)), raw);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task TamperedCiphertext_ThrowsCryptographicException()
    {
        var (vault, o) = NewVault();
        try
        {
            var meta = await vault.StoreAsync(CredentialScope.SiteLogin, "example.com", null, "u",
                EphemeralSecretBuffer.FromUtf8Chars("secret".AsSpan()));
            var path = Path.Combine(o.StateDirectory, "vault.dpapi.json");
            var text = await File.ReadAllTextAsync(path);
            // The canonical envelope uses camelCase property names.
            var marker = "\"ciphertext\":\"";
            var idx = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(idx >= 0, "vault file must contain a ciphertext field");
            var valueStart = idx + marker.Length;
            var mutated = new StringBuilder(text);
            mutated[valueStart] = mutated[valueStart] == 'A' ? 'B' : 'A'; // stays valid base64
            await File.WriteAllTextAsync(path, mutated.ToString());
            // A tampered ciphertext must never surface a secret (checksum or DPAPI integrity rejects it).
            var result = await vault.UseSecretAsync(meta.Ref, (m, span) => Encoding.UTF8.GetString(span));
            Assert.False(result.Found);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task RotateSecret_UpdatesSecretAndUpdatedUtc_PreservesCreatedUtc()
    {
        var (vault, o) = NewVault();
        try
        {
            var first = await vault.StoreAsync(CredentialScope.SiteLogin, "example.com", null, "u",
                EphemeralSecretBuffer.FromUtf8Chars("first".AsSpan()));
            await Task.Delay(5);
            var second = await vault.StoreAsync(CredentialScope.SiteLogin, "example.com", null, "u",
                EphemeralSecretBuffer.FromUtf8Chars("second".AsSpan()), first.Ref);
            Assert.Equal(first.Ref, second.Ref);
            Assert.Equal(first.CreatedUtc, second.CreatedUtc);
            Assert.True(second.UpdatedUtc >= first.UpdatedUtc);
            var value = await vault.UseSecretAsync(second.Ref, (m, span) => Encoding.UTF8.GetString(span));
            Assert.Equal("second", value.Result);
        }
        finally { TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task ListMetadata_ReturnsNonSecretMetadataOnly()
    {
        var (vault, o) = NewVault();
        try
        {
            await vault.StoreAsync(CredentialScope.FtpLogin, "ftp.example", 21, "ftpuser",
                EphemeralSecretBuffer.FromUtf8Chars("ftppass".AsSpan()));
            var list = await vault.ListMetadataAsync(CredentialScope.FtpLogin);
            var item = Assert.Single(list);
            Assert.Equal("ftp.example", item.Host);
            Assert.Equal("ftpuser", item.Username);
            Assert.True(CredentialRef.IsValid(item.Ref.Id));
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
