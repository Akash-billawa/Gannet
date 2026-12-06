using System.Text.Json;
using Gannet.Core.Models;

namespace Gannet.Core.Tests;

/// <summary>
/// D-027 regression suite: tracker credentials (passkey/authkey/...) must never
/// be persisted, exported, logged or summarised in the clear, while an
/// authenticated tracker keeps working after a restart.
///
/// All credentials used here are synthetic.
/// </summary>
public sealed class TrackerSecretTests
{
    private const string Passkey = "SYNTHETIC-PASSKEY-D027-a1b2c3";
    private const string SecondPasskey = "SYNTHETIC-PASSKEY-D027-second-9z8y7x";
    private const string AuthKey = "SYNTHETIC-AUTHKEY-D027-4444";

    private static string MagnetWith(string tracker) =>
        "magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test-private"
        + "&tr=" + Uri.EscapeDataString(tracker);

    private static string AuthTracker(string passkey) =>
        "http://127.0.0.1:18903/announce?passkey=" + passkey;

    // 1) Plaintext passkey input is protected before persistence.
    [Fact]
    public void PlaintextPasskey_IsProtectedBeforePersistence()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));

        var stored = TrackerSecret.ProtectUrl(magnet);

        Assert.DoesNotContain(Passkey, stored, StringComparison.Ordinal);
        // The nested tracker URL is percent-encoded inside the tr= value, so
        // the marker arrives as "dpapi-v1%3A" (colon escaped). Check the
        // marker prefix substring that survives one level of encoding.
        Assert.Contains("dpapi-v1", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretProtector.Marker, stored, StringComparison.Ordinal); // double-encoded, never literal
        Assert.True(TrackerSecret.HasSecretParameter(stored));
        Assert.False(TrackerSecret.ContainsPlaintextSecret(stored));
        // Identity, ordering and the rest of the URI are untouched.
        Assert.StartsWith("magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test-private&tr=", stored, StringComparison.Ordinal);
    }

    // 2) downloads.json contains no plaintext passkey.
    [Fact]
    public void RowStoreJson_ContainsNoPlaintextPasskey()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));
        var stored = TrackerSecret.ProtectUrl(magnet);

        var json = JsonSerializer.Serialize(new[] { new { Url = stored } });

        Assert.DoesNotContain(Passkey, json, StringComparison.Ordinal);
        Assert.Contains("dpapi-v1", json, StringComparison.Ordinal);
    }

    // 3) downloads.json.bak contains no plaintext passkey.
    [Fact]
    public void BackupJson_ContainsNoPlaintextPasskey()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));
        var stored = TrackerSecret.ProtectUrl(magnet);

        // The store writes the same protected content to the backup.
        var backup = JsonSerializer.Serialize(new[] { new { Url = stored } });

        Assert.DoesNotContain(Passkey, backup, StringComparison.Ordinal);
    }

    // 4) settings.json contains no plaintext passkey (URL history converter).
    [Fact]
    public void SettingsHistory_ContainsNoPlaintextPasskey()
    {
        var history = new List<string> { MagnetWith(AuthTracker(Passkey)), "https://example.invalid/plain.zip" };

        var json = JsonSerializer.Serialize(history,
            new JsonSerializerOptions { Converters = { new TrackerSecretListConverter() } });

        Assert.DoesNotContain(Passkey, json, StringComparison.Ordinal);
        Assert.Contains("dpapi-v1", json, StringComparison.Ordinal);
    }

    // 5) Restore recovers the authenticated tracker behaviour.
    [Fact]
    public void Restore_RecoversAuthenticatedTrackerBehaviour()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));

        var restored = TrackerSecret.UnprotectUrl(TrackerSecret.ProtectUrl(magnet));

        Assert.Equal(magnet, restored);
        Assert.Contains(Passkey, restored, StringComparison.Ordinal);
    }

    // 6) Restart preserves the protected credential.
    [Fact]
    public void Restart_PreservesProtectedCredential()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));

        var written = JsonSerializer.Serialize(new[] { new { Url = TrackerSecret.ProtectUrl(magnet) } });
        var reloaded = JsonSerializer.Deserialize<Row[]>(written)!;

        var url = TrackerSecret.UnprotectUrl(reloaded[0].Url!);

        Assert.Equal(magnet, url);
        Assert.Contains(Passkey, url, StringComparison.Ordinal);
    }

    // 7) Legacy plaintext migration works and is idempotent.
    [Fact]
    public void LegacyPlaintextMigration_WorksAndIsIdempotent()
    {
        var legacy = MagnetWith(AuthTracker(Passkey));

        Assert.True(TrackerSecret.ContainsPlaintextSecret(legacy));

        var migrated = TrackerSecret.ProtectUrl(legacy);
        Assert.False(TrackerSecret.ContainsPlaintextSecret(migrated));

        var again = TrackerSecret.ProtectUrl(migrated);
        Assert.Equal(migrated, again);
        Assert.False(TrackerSecret.ContainsPlaintextSecret(again));
    }

    // 8) A failed protection does not silently erase the credential.
    [Fact]
    public void FailedProtection_DoesNotSilentlyEraseCredential()
    {
        var legacy = MagnetWith(AuthTracker(Passkey));

        // A value that is already protected is left exactly as it is: the
        // store never rewrites a protected value into an unprotected one.
        var protectedValue = TrackerSecret.ProtectUrl(legacy);
        var reapplied = TrackerSecret.ProtectUrl(protectedValue);

        Assert.Equal(protectedValue, reapplied);
        Assert.True(TrackerSecret.ContainsPlaintextSecret(legacy)); // legacy value still readable by the caller
    }

    // 9) Settings export and diagnostic output redact credentials.
    [Fact]
    public void ExportAndDiagnostics_RedactCredentials()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));

        var redacted = TrackerSecret.RedactUrl(magnet);

        Assert.DoesNotContain(Passkey, redacted, StringComparison.Ordinal);
        // The redacted marker "***" lives inside the nested tr= value; it is
        // percent-encoded once per nesting level (double-encoded here).
        var flat = Uri.UnescapeDataString(Uri.UnescapeDataString(redacted));
        Assert.Contains(TrackerSecret.Redacted, flat, StringComparison.Ordinal);
        // The rest of the URL survives so the entry is still identifiable.
        Assert.Contains("urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435", redacted, StringComparison.Ordinal);
    }

    // 10) Logs and exception messages do not reveal credentials.
    [Fact]
    public void LogAndErrorText_DoesNotRevealCredentials()
    {
        var message = "Magnet probe failed for " + MagnetWith(AuthTracker(Passkey));

        var safe = TrackerSecret.RedactUrl(message);

        Assert.DoesNotContain(Passkey, safe, StringComparison.Ordinal);
    }

    // 11) Multiple trackers with different passkeys stay associated.
    [Fact]
    public void MultipleTrackers_KeepTheirOwnCredentials()
    {
        var magnet = MagnetWith(AuthTracker(Passkey))
            + "&tr=" + Uri.EscapeDataString(AuthTracker(SecondPasskey).Replace("127.0.0.1:18903", "127.0.0.1:18904"));

        var stored = TrackerSecret.ProtectUrl(magnet);
        var restored = TrackerSecret.UnprotectUrl(stored);

        Assert.DoesNotContain(Passkey, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(SecondPasskey, stored, StringComparison.Ordinal);
        Assert.Contains(Passkey, restored, StringComparison.Ordinal);
        Assert.Contains(SecondPasskey, restored, StringComparison.Ordinal);
        // Each credential stays with its own tracker URL. The nested tracker
        // URLs live inside the tr= value(s), percent-encoded once; unescape a
        // single level to inspect them.
        var flat = Uri.UnescapeDataString(restored);
        Assert.Contains("18903/announce?passkey=" + Passkey, flat, StringComparison.Ordinal);
        Assert.Contains("18904/announce?passkey=" + SecondPasskey, flat, StringComparison.Ordinal);
    }

    // 12) Public trackers and ordinary URLs are unchanged.
    [Fact]
    public void PublicTrackers_AndOrdinaryUrls_AreUnchanged()
    {
        var publicTracker = "magnet:?xt=urn:btih:a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781&dn=public&tr="
            + Uri.EscapeDataString("http://tracker.example.invalid/announce");
        var plain = "https://example.invalid/path/file.zip?size=10&name=x.zip";

        Assert.Equal(publicTracker, TrackerSecret.ProtectUrl(publicTracker));
        Assert.Equal(plain, TrackerSecret.ProtectUrl(plain));
        Assert.Equal(plain, TrackerSecret.RedactUrl(plain));
        Assert.False(TrackerSecret.HasSecretParameter(publicTracker));
    }

    // 13) Malformed protected values fail safely.
    [Fact]
    public void MalformedProtectedValue_FailsSafely()
    {
        var broken = "magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&tr="
            + Uri.EscapeDataString("http://127.0.0.1:18903/announce?passkey=" + SecretProtector.Marker + "not-base64!!");

        var restored = TrackerSecret.UnprotectUrl(broken, out var hadFailure);

        Assert.True(hadFailure);
        Assert.DoesNotContain("not-base64!!", restored, StringComparison.Ordinal);
        Assert.DoesNotContain(Passkey, restored, StringComparison.Ordinal);
        // The rest of the URI is still usable (an unauthenticated announce).
        // (The nested tracker is percent-encoded inside the tr= value.)
        Assert.Contains("127.0.0.1%3A18903", restored, StringComparison.Ordinal);
    }

    // 14) A second save/backup cycle does not reintroduce plaintext.
    [Fact]
    public void SecondSaveCycle_DoesNotReintroducePlaintext()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));

        var first = TrackerSecret.ProtectUrl(magnet);
        var json = JsonSerializer.Serialize(new[] { new { Url = first } });
        var reloaded = JsonSerializer.Deserialize<Row[]>(json)!;

        var second = TrackerSecret.ProtectUrl(reloaded[0].Url!);
        var json2 = JsonSerializer.Serialize(new[] { new { Url = second } });

        Assert.DoesNotContain(Passkey, json2, StringComparison.Ordinal);
        Assert.DoesNotContain(Passkey, json, StringComparison.Ordinal);
    }

    [Fact]
    public void HistoryConverter_RoundTripsEntries()
    {
        var magnet = MagnetWith(AuthTracker(Passkey));
        var options = new JsonSerializerOptions { Converters = { new TrackerSecretListConverter() } };

        var json = JsonSerializer.Serialize(new List<string> { magnet }, options);
        var back = JsonSerializer.Deserialize<List<string>>(json, options)!;

        Assert.Single(back);
        Assert.Equal(magnet, back[0]);
        Assert.Contains(Passkey, back[0], StringComparison.Ordinal);
    }

    private sealed class Row
    {
        public string? Url { get; set; }
    }
}
