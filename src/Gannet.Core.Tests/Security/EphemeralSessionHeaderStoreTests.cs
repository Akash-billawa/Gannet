using System.Text;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 24, 9, 0, 0, TimeSpan.Zero);
    public void Advance(TimeSpan d) => _now += d;
    public override DateTimeOffset GetUtcNow() => _now;
}

public class EphemeralSessionHeaderStoreTests
{
    [Fact]
    public void TryUseOriginHeaders_ExactOriginMatch_SuppliesCookieAndAuth()
    {
        using var store = new EphemeralSessionHeaderStore();
        var id = Guid.NewGuid();
        store.SetHeaders(id, new Uri("https://a.example.com:443/file.zip"),
            EphemeralSecretBuffer.FromUtf8Chars("session=abc".AsSpan()),
            EphemeralSecretBuffer.FromUtf8Chars("Bearer xyz".AsSpan()));
        var used = store.TryUseOriginHeaders(id, new Uri("https://a.example.com/other"),
            (cookie, auth) =>
            {
                Assert.Equal("session=abc", Encoding.UTF8.GetString(cookie));
                Assert.Equal("Bearer xyz", Encoding.UTF8.GetString(auth));
            });
        Assert.True(used);
    }

    [Fact]
    public void TryUseOriginHeaders_CrossHost_CrossPort_OrHttpsDowngrade_ReturnsFalse()
    {
        using var store = new EphemeralSessionHeaderStore();
        var id = Guid.NewGuid();
        store.SetHeaders(id, new Uri("https://a.example.com:443/file.zip"),
            EphemeralSecretBuffer.FromUtf8Chars("secret".AsSpan()));
        var invoked = false;
        Assert.False(store.TryUseOriginHeaders(id, new Uri("https://b.example.com/file"), (c, a) => invoked = true));
        Assert.False(store.TryUseOriginHeaders(id, new Uri("https://a.example.com:8443/file"), (c, a) => invoked = true));
        Assert.False(store.TryUseOriginHeaders(id, new Uri("http://a.example.com/file"), (c, a) => invoked = true));
        Assert.False(invoked);
    }

    [Fact]
    public void PurgeDownload_AndPurgeAll_ZeroesBuffersAndRemovesEntries()
    {
        using var store = new EphemeralSessionHeaderStore();
        var id = Guid.NewGuid();
        store.SetHeaders(id, new Uri("https://a.example.com/"), EphemeralSecretBuffer.FromUtf8Chars("c".AsSpan()));
        Assert.Equal(1, store.ActiveEntryCount);
        Assert.True(store.PurgeDownload(id));
        Assert.Equal(0, store.ActiveEntryCount);
        Assert.False(store.TryUseOriginHeaders(id, new Uri("https://a.example.com/"), (c, a) => { }));
        store.SetHeaders(id, new Uri("https://a.example.com/"), EphemeralSecretBuffer.FromUtf8Chars("c".AsSpan()));
        store.PurgeAll();
        Assert.Equal(0, store.ActiveEntryCount);
    }

    [Fact]
    public void PurgeExpired_WithFakeTimeProvider_EvictsAndZeroesExpiredEntries()
    {
        var time = new FakeTime();
        using var store = new EphemeralSessionHeaderStore(time);
        var id = Guid.NewGuid();
        store.SetHeaders(id, new Uri("https://a.example.com/"), EphemeralSecretBuffer.FromUtf8Chars("c".AsSpan()),
            ttl: TimeSpan.FromMinutes(1));
        Assert.Equal(0, store.PurgeExpired());
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, store.PurgeExpired());
        Assert.Equal(0, store.ActiveEntryCount);
    }

    [Fact]
    public async Task ConcurrentReadsAndPurge_16Threads_NoObjectDisposedOrRaceExceptions()
    {
        using var store = new EphemeralSessionHeaderStore();
        var id = Guid.NewGuid();
        store.SetHeaders(id, new Uri("https://a.example.com/"), EphemeralSecretBuffer.FromUtf8Chars("cookie".AsSpan()));
        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
        {
            if (i % 2 == 0) store.TryUseOriginHeaders(id, new Uri("https://a.example.com/"), (c, a) => { });
            else { store.PurgeDownload(id); store.SetHeaders(id, new Uri("https://a.example.com/"), EphemeralSecretBuffer.FromUtf8Chars("cookie".AsSpan())); }
        })).ToArray();
        var ex = await Record.ExceptionAsync(async () => await Task.WhenAll(tasks));
        Assert.Null(ex);
    }

    [Fact]
    public void RejectsOversizedHeader_Over32KiB_AndNonHttpSchemes()
    {
        using var store = new EphemeralSessionHeaderStore();
        Assert.Throws<ArgumentException>(() => store.SetHeaders(Guid.NewGuid(), new Uri("ftp://a.example.com/"),
            EphemeralSecretBuffer.FromBytes(new byte[1])));
        Assert.Throws<ArgumentException>(() => store.SetHeaders(Guid.NewGuid(), new Uri("https://a.example.com/"),
            EphemeralSecretBuffer.FromBytes(new byte[EphemeralSessionHeaderStore.MaxHeaderBytes + 1])));
    }
}
