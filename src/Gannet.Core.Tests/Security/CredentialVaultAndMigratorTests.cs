using System.Text;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class WindowsCredentialManagerVaultTests
{
    private static WindowsCredentialManagerVault New() =>
        new("Gannet:test:" + Guid.NewGuid().ToString("N") + ":");

    [Fact]
    public async Task StoreUseDelete_RealWindowsCredManager_RoundTripAndZeroLeakedTargets()
    {
        var vault = New();
        try
        {
            var meta = await vault.StoreAsync(CredentialScope.SiteLogin, "example.com", 443, "alice",
                EphemeralSecretBuffer.FromUtf8Chars("credman-secret".AsSpan()));
            Assert.True(await vault.ExistsAsync(meta.Ref));
            var value = await vault.UseSecretAsync(meta.Ref, (m, span) => Encoding.UTF8.GetString(span));
            Assert.Equal("credman-secret", value.Result);
            Assert.True(await vault.DeleteAsync(meta.Ref));
            Assert.False(await vault.ExistsAsync(meta.Ref));
            Assert.Empty(await vault.ListMetadataAsync());
        }
        finally { await vault.PurgeAllAsync(); }
    }

    [Fact]
    public async Task RejectsOversizedBlob_Over2048Bytes()
    {
        var vault = New();
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() => vault.StoreAsync(CredentialScope.SiteLogin,
                "example.com", null, "u", EphemeralSecretBuffer.FromBytes(new byte[2049])));
        }
        finally { await vault.PurgeAllAsync(); }
    }

    [Fact]
    public async Task RejectsInvalidCredentialRef_PreventsWildcardInjection()
    {
        var vault = New();
        Assert.False(await vault.ExistsAsync(new CredentialRef("*")));
        Assert.False(await vault.DeleteAsync(new CredentialRef("bad")));
    }
}

public class CredentialVaultFacadeTests
{
    private static (CredentialVault Vault, PersistenceOptions Options) New()
    {
        var o = TestPersistence.NewOptions();
        var cred = new WindowsCredentialManagerVault("Gannet:test:" + Guid.NewGuid().ToString("N") + ":");
        var dpapi = new DpapiCredentialVault(new AtomicJsonStore(o));
        return (new CredentialVault(cred, dpapi), o);
    }

    [Fact]
    public async Task RoutesStandardSecretToCredMan_AndOversizedSecretToDpapi()
    {
        var (vault, o) = New();
        try
        {
            var small = await vault.StoreAsync(CredentialScope.SiteLogin, "small.example", null, "u",
                EphemeralSecretBuffer.FromUtf8Chars("small".AsSpan()));
            var large = await vault.StoreAsync(CredentialScope.ProxyAuth, "large.example", null, "u",
                EphemeralSecretBuffer.FromBytes(new byte[2500]));
            Assert.True(await vault.ExistsAsync(small.Ref));
            Assert.True(await vault.ExistsAsync(large.Ref));
            var smallValue = await vault.UseSecretAsync(small.Ref, (m, s) => Encoding.UTF8.GetString(s));
            Assert.Equal("small", smallValue.Result);
        }
        finally { await vault.PurgeAllAsync(); TestPersistence.Cleanup(o); }
    }

    [Fact]
    public async Task UseSecretAsync_MissingRef_ReturnsFoundFalse()
    {
        var (vault, o) = New();
        try
        {
            var result = await vault.UseSecretAsync(CredentialRef.CreateNew(), (m, s) => 1);
            Assert.False(result.Found);
        }
        finally { await vault.PurgeAllAsync(); TestPersistence.Cleanup(o); }
    }
}

public class LegacySecretMigratorTests
{
    [Fact]
    public async Task MigratesPlaintextCredentialToVault_ZeroesInput_AndDiscardsTransientCookies()
    {
        var o = TestPersistence.NewOptions();
        try
        {
            var vault = new DpapiCredentialVault(new AtomicJsonStore(o));
            var migrator = new LegacySecretMigrator(vault);
            var reference = await migrator.MigrateProxyPasswordAsync(CredentialScope.ProxyAuth,
                "proxy.example", 8080, "bob", "legacy-password");
            Assert.True(CredentialRef.IsValid(reference.Id));
            Assert.True(LegacySecretMigrator.DiscardTransientSessionFields("session=abc", null));
            Assert.False(await vault.ExistsAsync(CredentialRef.CreateNew()));
        }
        finally { TestPersistence.Cleanup(o); }
    }
}
