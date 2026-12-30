using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("TestModeIsolation")]
public sealed class CredentialProtectionTests
{
    private static string CreateTempRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-cred-protect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteTempRoot(string dir)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(40 * (i + 1));
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(40 * (i + 1));
            }
        }
    }

    private static void WithIsolatedProfile(Action<string> action)
    {
        var root = CreateTempRoot();
        try
        {
            BrowserCookieStore.ResetForTesting();
            ProfileRoot.OverrideProductionRootForTests(root);
            action(root);
        }
        finally
        {
            BrowserCookieStore.ResetForTesting();
            ProfileRoot.ResetForTesting();
            DeleteTempRoot(root);
        }
    }

    private static DownloadRow MakeRow(string authPass, string cookieValue) => new()
    {
        Url = "https://example.com/archive.zip",
        TargetPath = Path.Combine(Path.GetTempPath(), "gannet-cred-target.bin"),
        AuthUser = "alice",
        AuthPass = authPass,
        BrowserCookies =
        [
            new BrowserCookie
            {
                Name = "sid",
                Value = cookieValue,
                Domain = "example.com",
                Path = "/",
                Secure = true,
                HttpOnly = true
            }
        ]
    };

    [Fact]
    public void ToPersisted_ProtectsAuthPassAndCookies_WithoutMutatingRuntimeRow()
    {
        const string clearPass = "row-password-987";
        const string clearCookie = "session-cookie-654";
        var row = MakeRow(clearPass, clearCookie);
        var originalCookieList = row.BrowserCookies;
        var originalCookie = originalCookieList[0];

        var persisted = PersistedDownload.ToPersisted(row);

        Assert.StartsWith(SecretProtector.Marker, persisted.AuthPass);
        Assert.DoesNotContain(clearPass, persisted.AuthPass);
        Assert.NotNull(persisted.BrowserCookies);
        Assert.Single(persisted.BrowserCookies!);
        Assert.StartsWith(SecretProtector.Marker, persisted.BrowserCookies![0].Value);
        Assert.DoesNotContain(clearCookie, persisted.BrowserCookies![0].Value);
        Assert.NotSame(originalCookieList, persisted.BrowserCookies);
        Assert.NotSame(originalCookie, persisted.BrowserCookies![0]);

        // Runtime row keeps clear values and original cookie instances.
        Assert.Equal(clearPass, row.AuthPass);
        Assert.Same(originalCookieList, row.BrowserCookies);
        Assert.Same(originalCookie, row.BrowserCookies[0]);
        Assert.Equal(clearCookie, row.BrowserCookies[0].Value);
    }

    [Fact]
    public void ToPersisted_JsonRoundTrip_FromPersistedReturnsClearValues()
    {
        const string clearPass = "roundtrip-pass-!@#";
        const string clearCookie = "roundtrip-cookie-xyz";
        var row = MakeRow(clearPass, clearCookie);

        var persisted = PersistedDownload.ToPersisted(row);
        var json = JsonSerializer.Serialize(persisted);
        Assert.DoesNotContain(clearPass, json);
        Assert.DoesNotContain(clearCookie, json);
        Assert.Contains(SecretProtector.Marker, json);

        var rehydrated = JsonSerializer.Deserialize<PersistedDownload>(json);
        Assert.NotNull(rehydrated);

        var restored = PersistedDownload.FromPersisted(rehydrated!);
        Assert.Equal(clearPass, restored.AuthPass);
        Assert.Single(restored.BrowserCookies);
        Assert.Equal(clearCookie, restored.BrowserCookies[0].Value);
        Assert.Null(restored.PreservedProtectedAuthPass);
        Assert.Null(restored.BrowserCookies[0].PreservedProtectedValue);
    }

    [Fact]
    public void LegacyPlaintextStore_MigratesStoreAndBackup_IdempotentAndValueFreeAudit()
    {
        WithIsolatedProfile(root =>
        {
            const string legacyPass = "legacy-plain-auth-secret-123";
            const string legacyCookie = "legacy-plain-cookie-secret-456";
            var storePath = Path.Combine(root, "downloads.json");
            var backupPath = storePath + ".bak";
            var auditPath = Path.Combine(root, "store-audit.log");

            var legacyRows = new List<PersistedDownload>
            {
                new()
                {
                    Url = "https://example.com/file.bin",
                    TargetPath = Path.Combine(root, "file.bin"),
                    AuthUser = "bob",
                    AuthPass = legacyPass,
                    BrowserCookies =
                    [
                        new BrowserCookie
                        {
                            Name = "auth",
                            Value = legacyCookie,
                            Domain = "example.com",
                            Path = "/",
                            Secure = true
                        }
                    ]
                }
            };
            var legacyJson = JsonSerializer.Serialize(legacyRows, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(storePath, legacyJson);
            File.WriteAllText(backupPath, legacyJson);

            var loaded = DownloadStore.Load();
            Assert.Single(loaded);
            Assert.Equal(legacyPass, loaded[0].AuthPass);
            Assert.Equal(legacyCookie, loaded[0].BrowserCookies![0].Value);

            var storeAfter = File.ReadAllText(storePath);
            var backupAfter = File.ReadAllText(backupPath);
            Assert.DoesNotContain(legacyPass, storeAfter);
            Assert.DoesNotContain(legacyCookie, storeAfter);
            Assert.DoesNotContain(legacyPass, backupAfter);
            Assert.DoesNotContain(legacyCookie, backupAfter);

            var storeParsed = JsonSerializer.Deserialize<List<PersistedDownload>>(storeAfter)!;
            var backupParsed = JsonSerializer.Deserialize<List<PersistedDownload>>(backupAfter)!;
            Assert.StartsWith(SecretProtector.Marker, storeParsed[0].AuthPass);
            Assert.StartsWith(SecretProtector.Marker, storeParsed[0].BrowserCookies![0].Value);
            Assert.StartsWith(SecretProtector.Marker, backupParsed[0].AuthPass);
            Assert.StartsWith(SecretProtector.Marker, backupParsed[0].BrowserCookies![0].Value);

            var audit = File.ReadAllText(auditPath);
            Assert.Contains("migrated-auth-secrets", audit);
            Assert.DoesNotContain(legacyPass, audit);
            Assert.DoesNotContain(legacyCookie, audit);

            // Second Load must be idempotent (no rewrite).
            var storeBytesBefore = File.ReadAllBytes(storePath);
            var backupBytesBefore = File.ReadAllBytes(backupPath);
            var storeTimeBefore = File.GetLastWriteTimeUtc(storePath);
            var backupTimeBefore = File.GetLastWriteTimeUtc(backupPath);

            var loadedAgain = DownloadStore.Load();
            Assert.Single(loadedAgain);
            Assert.Equal(legacyPass, loadedAgain[0].AuthPass);
            Assert.Equal(legacyCookie, loadedAgain[0].BrowserCookies![0].Value);

            Assert.Equal(storeBytesBefore, File.ReadAllBytes(storePath));
            Assert.Equal(backupBytesBefore, File.ReadAllBytes(backupPath));
            Assert.Equal(storeTimeBefore, File.GetLastWriteTimeUtc(storePath));
            Assert.Equal(backupTimeBefore, File.GetLastWriteTimeUtc(backupPath));
        });
    }

    [Fact]
    public void DecryptFailure_PreservesStoredBlobsAcrossLoadAndSave()
    {
        WithIsolatedProfile(root =>
        {
            const string badPassBlob = SecretProtector.Marker + "AAAA";
            const string badCookieBlob = SecretProtector.Marker + "BBBB";
            var storePath = Path.Combine(root, "downloads.json");
            var backupPath = storePath + ".bak";
            var auditPath = Path.Combine(root, "store-audit.log");

            var seeded = new List<PersistedDownload>
            {
                new()
                {
                    Url = "https://example.com/secure.bin",
                    TargetPath = Path.Combine(root, "secure.bin"),
                    AuthUser = "carol",
                    AuthPass = badPassBlob,
                    BrowserCookies =
                    [
                        new BrowserCookie
                        {
                            Name = "sid",
                            Value = badCookieBlob,
                            Domain = "example.com",
                            Path = "/"
                        }
                    ]
                }
            };
            var seededJson = JsonSerializer.Serialize(seeded, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(storePath, seededJson);
            File.WriteAllText(backupPath, seededJson);

            var loaded = DownloadStore.Load();
            Assert.Single(loaded);
            Assert.Equal("", loaded[0].AuthPass);
            Assert.Equal(badPassBlob, loaded[0].AuthPassPreservedProtected);
            Assert.Equal("", loaded[0].BrowserCookies![0].Value);
            Assert.Equal(badCookieBlob, loaded[0].BrowserCookies![0].PreservedProtectedValue);

            var audit = File.ReadAllText(auditPath);
            Assert.Contains("auth-unprotect-failed:2", audit);
            Assert.DoesNotContain(badPassBlob, audit);
            Assert.DoesNotContain(badCookieBlob, audit);

            // Both files still carry the original marker blobs after Load.
            Assert.Contains(badPassBlob, File.ReadAllText(storePath));
            Assert.Contains(badCookieBlob, File.ReadAllText(storePath));
            Assert.Contains(badPassBlob, File.ReadAllText(backupPath));
            Assert.Contains(badCookieBlob, File.ReadAllText(backupPath));

            // Restoring into runtime rows and saving must preserve the blobs verbatim.
            var rows = new ObservableCollection<DownloadRow>(loaded.Select(PersistedDownload.FromPersisted));
            Assert.Equal("", rows[0].AuthPass);
            Assert.Equal(badPassBlob, rows[0].PreservedProtectedAuthPass);
            Assert.Equal("", rows[0].BrowserCookies[0].Value);
            Assert.Equal(badCookieBlob, rows[0].BrowserCookies[0].PreservedProtectedValue);

            Assert.True(DownloadStore.Save(rows));
            var storeAfterSave = File.ReadAllText(storePath);
            var backupAfterSave = File.ReadAllText(backupPath);
            Assert.Contains(badPassBlob, storeAfterSave);
            Assert.Contains(badCookieBlob, storeAfterSave);
            Assert.Contains(badPassBlob, backupAfterSave);
            Assert.Contains(badCookieBlob, backupAfterSave);

            // Fresh user-entered password overrides the preserved fallback.
            rows[0].AuthPass = "fresh-replacement-pass";
            rows[0].PreservedProtectedAuthPass = null;
            var replaced = PersistedDownload.ToPersisted(rows[0]);
            Assert.StartsWith(SecretProtector.Marker, replaced.AuthPass);
            Assert.NotEqual(badPassBlob, replaced.AuthPass);
            Assert.Equal("fresh-replacement-pass", SecretProtector.Unprotect(replaced.AuthPass));
        });
    }

    [Fact]
    public void CorruptStore_FallsBackToValidBackup()
    {
        WithIsolatedProfile(root =>
        {
            const string clearPass = "backup-pass-321";
            var storePath = Path.Combine(root, "downloads.json");
            var backupPath = storePath + ".bak";

            File.WriteAllText(storePath, "{not valid json");
            var backupRows = new List<PersistedDownload>
            {
                new()
                {
                    Url = "https://example.com/from-backup.bin",
                    TargetPath = Path.Combine(root, "from-backup.bin"),
                    AuthUser = "dave",
                    AuthPass = SecretProtector.Protect(clearPass)
                }
            };
            File.WriteAllText(backupPath, JsonSerializer.Serialize(backupRows, new JsonSerializerOptions { WriteIndented = true }));

            var loaded = DownloadStore.Load();
            Assert.Single(loaded);
            Assert.Equal("https://example.com/from-backup.bin", loaded[0].Url);
            Assert.Equal(clearPass, loaded[0].AuthPass);
        });
    }

    [Fact]
    public void BrowserCookieStore_MigratesPlaintext_DropsCorruptFromMemory_LeavesCorruptOnDisk()
    {
        WithIsolatedProfile(root =>
        {
            const string plainValue = "cache-cookie-plaintext-777";
            const string badBlob = SecretProtector.Marker + "AAAA";
            var cachePath = Path.Combine(root, "cookie-cache.json");
            var auditPath = Path.Combine(root, "store-audit.log");
            var futureExpiry = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds();

            var seeded = new List<BrowserCookie>
            {
                new()
                {
                    Name = "good",
                    Value = plainValue,
                    Domain = "example.com",
                    Path = "/",
                    Secure = true,
                    ExpirationDate = futureExpiry
                },
                new()
                {
                    Name = "broken",
                    Value = badBlob,
                    Domain = "example.com",
                    Path = "/",
                    Secure = true,
                    ExpirationDate = futureExpiry
                }
            };
            File.WriteAllText(cachePath, JsonSerializer.Serialize(seeded, new JsonSerializerOptions { WriteIndented = true }));

            var cookies = BrowserCookieStore.GetCookiesForHost("example.com");
            var good = Assert.Single(cookies);
            Assert.Equal("good", good.Name);
            Assert.Equal(plainValue, good.Value);

            var diskAfterFirst = File.ReadAllText(cachePath);
            Assert.DoesNotContain(plainValue, diskAfterFirst);
            Assert.Contains(badBlob, diskAfterFirst);

            var diskParsed = JsonSerializer.Deserialize<List<BrowserCookie>>(diskAfterFirst)!;
            var goodOnDisk = diskParsed.Single(c => c.Name == "good");
            var brokenOnDisk = diskParsed.Single(c => c.Name == "broken");
            Assert.StartsWith(SecretProtector.Marker, goodOnDisk.Value);
            Assert.Equal(plainValue, SecretProtector.Unprotect(goodOnDisk.Value));
            Assert.Equal(badBlob, brokenOnDisk.Value);

            var audit = File.ReadAllText(auditPath);
            Assert.Contains("migrated-cookie-cache", audit);
            Assert.DoesNotContain(plainValue, audit);

            // Second call must not rewrite the file.
            var bytesBefore = File.ReadAllBytes(cachePath);
            var timeBefore = File.GetLastWriteTimeUtc(cachePath);

            BrowserCookieStore.ResetForTesting();
            var cookiesAgain = BrowserCookieStore.GetCookiesForHost("example.com");
            var goodAgain = Assert.Single(cookiesAgain);
            Assert.Equal(plainValue, goodAgain.Value);
            Assert.Equal(bytesBefore, File.ReadAllBytes(cachePath));
            Assert.Equal(timeBefore, File.GetLastWriteTimeUtc(cachePath));
        });
    }

    [Fact]
    public void StartupLogArgs_Mask_MasksSensitiveArgumentsAccordingToRules()
    {
        Assert.Equal("--smoke-auth user ***",
            StartupLogArgs.Mask(["--smoke-auth", "user", "pass"]));

        Assert.Equal("--smoke-token ***",
            StartupLogArgs.Mask(["--smoke-token", "abc"]));

        Assert.Equal("--smoke-pass *** --smoke-passwd *** --smoke-pwd *** --smoke-secret *** --api-key *** --session-cookie ***",
            StartupLogArgs.Mask([
                "--smoke-pass", "p1",
                "--smoke-passwd", "p2",
                "--smoke-pwd", "p3",
                "--smoke-secret", "s1",
                "--api-key", "k1",
                "--session-cookie", "c1"
            ]));

        Assert.Equal("--smoke-auth",
            StartupLogArgs.Mask(["--smoke-auth"]));

        Assert.Equal("--smoke-auth user",
            StartupLogArgs.Mask(["--smoke-auth", "user"]));

        Assert.Equal("--smoke-token --next-flag",
            StartupLogArgs.Mask(["--smoke-token", "--next-flag"]));

        Assert.Equal("--smoke-auth user --other",
            StartupLogArgs.Mask(["--smoke-auth", "user", "--other"]));

        Assert.Equal("--smoke-auth --smoke-token ***",
            StartupLogArgs.Mask(["--smoke-auth", "--smoke-token", "xyz"]));

        Assert.Equal("--background https://example.com/file.zip",
            StartupLogArgs.Mask(["--background", "https://example.com/file.zip"]));
    }

    [Fact]
    public void WriteNetscapeCookieFile_WritesUnderProfileTmp_AndSweepDeletesIt()
    {
        WithIsolatedProfile(_ =>
        {
            var expectedDir = ProfileRoot.UnderRoot("tmp");
            var cookiePath = DownloadManager.WriteNetscapeCookieFile([
                new BrowserCookie
                {
                    Name = "sid",
                    Value = "netscape-val-123",
                    Domain = ".example.com",
                    Path = "/",
                    Secure = true,
                    HttpOnly = true
                }
            ]);

            Assert.NotNull(cookiePath);
            Assert.StartsWith(expectedDir + Path.DirectorySeparatorChar, cookiePath!, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(cookiePath));
            var content = File.ReadAllText(cookiePath!);
            Assert.Contains("# Netscape HTTP Cookie File", content);
            Assert.Contains("#HttpOnly_.example.com\tTRUE\t/\tTRUE\t0\tsid\tnetscape-val-123", content);

            DownloadManager.SweepStaleCookieTempFiles();
            Assert.False(File.Exists(cookiePath));
        });
    }
}
