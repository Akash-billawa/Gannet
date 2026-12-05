using System.Text.Json;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

/// <summary>
/// FF-0004 end-to-end proof at the file level: an AppSettings-shaped document
/// written to disk must contain no readable proxy or login password, and must
/// reload with the original plaintext.
/// </summary>
public sealed class SettingsSecretAtRestTests
{
    // Mirrors the persisted shape of Gannet.Shell.AppSettings for the two secret
    // collections, so the test runs in Core without a WPF reference.
    private sealed class SettingsShape
    {
        public List<ProxyShape> ProxyProfiles { get; set; } = new();
        public List<SavedLogin> SavedLogins { get; set; } = new();
        public string DefaultDirectory { get; set; } = "C:\\Downloads";
    }

    private sealed class ProxyShape
    {
        private string _password = string.Empty;

        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public int Port { get; set; }
        public string Username { get; set; } = "";

        [System.Text.Json.Serialization.JsonIgnore]
        public string Password
        {
            get => _password;
            set => _password = value ?? "";
        }

        [System.Text.Json.Serialization.JsonPropertyName("Password")]
        public string ProtectedPassword
        {
            get => SecretProtector.Protect(_password);
            set => _password = SecretProtector.Unprotect(value);
        }
    }

    private const string ProxySecret = "proxy-p@ss-9911";
    private const string LoginSecret = "site-login-p@ss-2277";

    private static SettingsShape Sample() => new()
    {
        ProxyProfiles =
        {
            new ProxyShape { Name = "Corp", Address = "10.0.0.5", Port = 8080, Username = "svc", Password = ProxySecret },
        },
        SavedLogins =
        {
            new SavedLogin { HostPattern = "files.example.com", Username = "alice", Password = LoginSecret },
        },
    };

    [Fact]
    public void WrittenSettingsFile_ContainsNoReadableSecret()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gannet-settings-{Guid.NewGuid():N}.json");
        try
        {
            var json = JsonSerializer.Serialize(Sample(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);

            var onDisk = File.ReadAllText(path);

            Assert.DoesNotContain(ProxySecret, onDisk);
            Assert.DoesNotContain(LoginSecret, onDisk);
            Assert.Contains(SecretProtector.Marker, onDisk);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void WrittenSettingsFile_ReloadsWithOriginalPlaintext()
    {
        var json = JsonSerializer.Serialize(Sample());

        var back = JsonSerializer.Deserialize<SettingsShape>(json)!;

        Assert.Equal(ProxySecret, back.ProxyProfiles[0].Password);
        Assert.Equal(LoginSecret, back.SavedLogins[0].Password);
        Assert.Equal("C:\\Downloads", back.DefaultDirectory);
    }

    [Fact]
    public void LegacySettingsFile_MigratesToCiphertextOnResave()
    {
        // Exactly what an older build wrote: readable passwords.
        var legacy = $$"""
            {
              "ProxyProfiles": [
                { "Name": "Corp", "Address": "10.0.0.5", "Port": 8080, "Username": "svc", "Password": "{{ProxySecret}}" }
              ],
              "SavedLogins": [
                { "HostPattern": "files.example.com", "Username": "alice", "Password": "{{LoginSecret}}" }
              ],
              "DefaultDirectory": "C:\\Downloads"
            }
            """;

        var loaded = JsonSerializer.Deserialize<SettingsShape>(legacy)!;

        // Loads as plaintext for the user...
        Assert.Equal(ProxySecret, loaded.ProxyProfiles[0].Password);
        Assert.Equal(LoginSecret, loaded.SavedLogins[0].Password);

        // ...and the next save writes ciphertext.
        var resaved = JsonSerializer.Serialize(loaded);
        Assert.DoesNotContain(ProxySecret, resaved);
        Assert.DoesNotContain(LoginSecret, resaved);
        Assert.Equal(ProxySecret, JsonSerializer.Deserialize<SettingsShape>(resaved)!.ProxyProfiles[0].Password);
        Assert.Equal(LoginSecret, JsonSerializer.Deserialize<SettingsShape>(resaved)!.SavedLogins[0].Password);
    }

    [Fact]
    public void CorruptStoredSecret_DoesNotBreakTheRestOfTheSettings()
    {
        var corrupt = $$"""
            {
              "ProxyProfiles": [
                { "Name": "Corp", "Address": "10.0.0.5", "Port": 8080, "Username": "svc", "Password": "{{SecretProtector.Marker}}!!!bad!!!" }
              ],
              "SavedLogins": [],
              "DefaultDirectory": "C:\\Keep\\Me"
            }
            """;

        var loaded = JsonSerializer.Deserialize<SettingsShape>(corrupt)!;

        Assert.Equal(string.Empty, loaded.ProxyProfiles[0].Password);
        Assert.Equal("C:\\Keep\\Me", loaded.DefaultDirectory);
        Assert.Equal("Corp", loaded.ProxyProfiles[0].Name);
    }
}
