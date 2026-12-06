using System.Reflection;
using System.Text.Json;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class EphemeralSecretBufferTests
{
    [Fact]
    public void Dispose_ZeroesBackingMemoryAndBlocksSubsequentAccess()
    {
        var secret = EphemeralSecretBuffer.FromUtf8Chars("S3cr3t!Pass#99".AsSpan());
        var field = typeof(EphemeralSecretBuffer).GetField("_buffer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var bytes = (byte[])field.GetValue(secret)!;
        secret.Dispose();
        Assert.All(bytes, b => Assert.Equal(0, b));
        Assert.Throws<ObjectDisposedException>(() => secret.Expose(static s => s.Length));
    }

    [Fact]
    public void ToString_ReturnsRedactedNeverPlaintext()
    {
        using var secret = EphemeralSecretBuffer.FromUtf8Chars("plain-text-secret".AsSpan());
        Assert.Equal("[REDACTED]", secret.ToString());
        Assert.DoesNotContain("plain-text-secret", string.Format("{0}", secret));
    }

    [Fact]
    public void JsonSerialize_ThrowsInvalidOperationException()
    {
        using var secret = EphemeralSecretBuffer.FromBytes(new byte[] { 1, 2, 3 });
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(secret));
    }

    [Fact]
    public void FixedTimeEquals_MatchesIdenticalAndRejectsDifferent()
    {
        using var a = EphemeralSecretBuffer.FromBytes(new byte[] { 1, 2, 3, 4 });
        using var b = EphemeralSecretBuffer.FromBytes(new byte[] { 1, 2, 3, 4 });
        using var c = EphemeralSecretBuffer.FromBytes(new byte[] { 1, 2, 3, 5 });
        Assert.True(a.FixedTimeEquals(b));
        Assert.False(a.FixedTimeEquals(c));
    }
}
