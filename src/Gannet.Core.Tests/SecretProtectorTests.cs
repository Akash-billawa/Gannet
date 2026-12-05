using System.Text.Json;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class SecretProtectorTests
{
    private sealed class SecretHolder
    {
        public string Password { get; set; } = string.Empty;
    }

    [Fact]
    public void Protect_ProducesMarkerPrefixedNonPlaintext()
    {
        const string plaintext = "hunter2-proxy-pass";

        var stored = SecretProtector.Protect(plaintext);

        Assert.StartsWith(SecretProtector.Marker, stored);
        Assert.DoesNotContain(plaintext, stored);
    }

    [Fact]
    public void Protect_RoundTripsToOriginalPlaintext()
    {
        const string plaintext = "s3cret-with-ünicode-Ω-and-symbols-!@#$%^&*()";

        var stored = SecretProtector.Protect(plaintext);

        Assert.Equal(plaintext, SecretProtector.Unprotect(stored));
    }

    [Fact]
    public void Protect_EmptyInputStaysEmpty()
    {
        Assert.Equal(string.Empty, SecretProtector.Protect(string.Empty));
        Assert.Equal(string.Empty, SecretProtector.Protect(null));
        Assert.Equal(string.Empty, SecretProtector.Unprotect(string.Empty));
        Assert.Equal(string.Empty, SecretProtector.Unprotect(null));
    }

    [Fact]
    public void Unprotect_LegacyPlaintextReturnedUnchanged()
    {
        // A settings.json written by an older build has no marker.
        Assert.Equal("legacy-plaintext", SecretProtector.Unprotect("legacy-plaintext"));
        Assert.False(SecretProtector.IsProtected("legacy-plaintext"));
    }

    [Fact]
    public void Unprotect_CorruptMarkerValueDegradesToEmpty()
    {
        var corrupt = SecretProtector.Marker + "!!!not-base64!!!";

        Assert.Equal(string.Empty, SecretProtector.Unprotect(corrupt));
    }

    [Fact]
    public void Unprotect_WellFormedButForeignCiphertextDegradesToEmpty()
    {
        // Valid base64 that is not a DPAPI blob for this user.
        var foreign = SecretProtector.Marker + Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        Assert.Equal(string.Empty, SecretProtector.Unprotect(foreign));
    }

    [Fact]
    public void Normalize_ProtectsLegacyAndLeavesProtectedAlone()
    {
        var protectedValue = SecretProtector.Protect("already");
        var normalizedLegacy = SecretProtector.Normalize("legacy");

        Assert.StartsWith(SecretProtector.Marker, normalizedLegacy);
        Assert.Equal("legacy", SecretProtector.Unprotect(normalizedLegacy));
        Assert.Equal(protectedValue, SecretProtector.Normalize(protectedValue));
    }

    [Fact]
    public void Normalize_IsIdempotent()
    {
        var once = SecretProtector.Normalize("repeat-me");
        var twice = SecretProtector.Normalize(once);

        Assert.Equal(once, twice);
        Assert.Equal("repeat-me", SecretProtector.Unprotect(twice));
    }

    [Fact]
    public void ProtectedValue_SurvivesJsonRoundTripWithoutPlaintext()
    {
        var holder = new SecretHolder { Password = SecretProtector.Protect("json-secret") };

        var json = JsonSerializer.Serialize(holder);

        Assert.DoesNotContain("json-secret", json);
        Assert.Contains(SecretProtector.Marker, json);

        var back = JsonSerializer.Deserialize<SecretHolder>(json);
        Assert.Equal("json-secret", SecretProtector.Unprotect(back!.Password));
    }

    [Fact]
    public void PlaintextStartingWithMarkerLikeText_StillRoundTrips()
    {
        // A legacy password that happens to begin with similar characters must not be
        // mistaken for ciphertext and silently emptied.
        const string tricky = "dpapi-v2:not-really-protected";

        Assert.False(SecretProtector.IsProtected(tricky));
        Assert.Equal(tricky, SecretProtector.Unprotect(tricky));
    }
}
