using System.Text.Json;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

/// <summary>
/// Guards FF-0004: saved-login passwords must be DPAPI-protected at rest while every
/// consumer still receives the original plaintext.
/// </summary>
public sealed class SavedLoginProtectionTests
{
    private const string Secret = "login-pass-42";

    private static SavedLogin Sample() => new()
    {
        HostPattern = "httpbin.org",
        Username = "alice",
        Password = Secret,
    };

    [Fact]
    public void Password_GetReturnsPlaintextAfterSet()
    {
        var login = Sample();

        Assert.Equal(Secret, login.Password);
    }

    [Fact]
    public void Serialize_WritesCiphertextNotPlaintext()
    {
        var json = JsonSerializer.Serialize(Sample());

        Assert.DoesNotContain(Secret, json);
        Assert.Contains(SecretProtector.Marker, json);
        Assert.Contains("\"Password\"", json);
    }

    [Fact]
    public void Serialize_DoesNotEmitThePlainPropertyTwice()
    {
        var json = JsonSerializer.Serialize(Sample());
        var count = json.Split("\"Password\"").Length - 1;

        Assert.Equal(1, count);
    }

    [Fact]
    public void RoundTrip_RestoresOriginalPlaintext()
    {
        var json = JsonSerializer.Serialize(Sample());

        var back = JsonSerializer.Deserialize<SavedLogin>(json);

        Assert.NotNull(back);
        Assert.Equal(Secret, back!.Password);
        Assert.Equal("alice", back.Username);
        Assert.Equal("httpbin.org", back.HostPattern);
    }

    [Fact]
    public void Deserialize_LegacyPlaintextStillWorks()
    {
        // A settings file written before this change holds a readable password.
        const string legacyJson = """
            {"HostPattern":"httpbin.org","Username":"alice","Password":"legacy-pass"}
            """;

        var back = JsonSerializer.Deserialize<SavedLogin>(legacyJson);

        Assert.Equal("legacy-pass", back!.Password);
    }

    [Fact]
    public void LegacyLoad_ThenSave_WritesCiphertext()
    {
        const string legacyJson = """
            {"HostPattern":"httpbin.org","Username":"alice","Password":"legacy-pass"}
            """;

        var login = JsonSerializer.Deserialize<SavedLogin>(legacyJson)!;
        var resaved = JsonSerializer.Serialize(login);

        Assert.DoesNotContain("legacy-pass", resaved);
        Assert.Contains(SecretProtector.Marker, resaved);
        Assert.Equal("legacy-pass", JsonSerializer.Deserialize<SavedLogin>(resaved)!.Password);
    }

    [Fact]
    public void EmptyPassword_StaysEmptyThroughRoundTrip()
    {
        var login = new SavedLogin { HostPattern = "example.com", Username = "u" };

        var json = JsonSerializer.Serialize(login);
        var back = JsonSerializer.Deserialize<SavedLogin>(json)!;

        Assert.Equal(string.Empty, back.Password);
        Assert.DoesNotContain(SecretProtector.Marker, json);
    }

    [Fact]
    public void Matches_StillResolvesAndExposesPlaintextPassword()
    {
        var login = Sample();

        Assert.True(login.Matches("https://httpbin.org/basic-auth/alice/" + Secret));
        Assert.Equal(Secret, login.Password);
    }

    [Fact]
    public void SettingPasswordTwice_DoesNotDoubleWrap()
    {
        var login = Sample();
        login.Password = Secret;

        var json = JsonSerializer.Serialize(login);

        Assert.Equal(1, json.Split(SecretProtector.Marker).Length - 1);
        Assert.Equal(Secret, JsonSerializer.Deserialize<SavedLogin>(json)!.Password);
    }
}
