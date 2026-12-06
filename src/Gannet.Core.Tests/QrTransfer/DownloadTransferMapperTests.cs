using System.Text;
using System.Text.Json;
using Gannet.Core.QrTransfer;

namespace Gannet.Core.Tests.QrTransfer;

public sealed class DownloadTransferMapperTests
{
    private static readonly DateTimeOffset FixedTimestamp = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreatePayload_RoundTripsHttpItem()
    {
        var items = new[]
        {
            new DownloadTransferItem
            {
                Kind = "http",
                Url = "https://example.com/archive/release.zip",
                FileName = "release.zip",
                Category = "Archives",
                Connections = 4,
                SpeedLimitKbPerSec = 512,
                ExpectedSha256 = new string('a', 64),
                Description = "Release bundle"
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        Assert.Equal(DownloadTransferMapper.PayloadKind, parsed.Kind);
        Assert.Equal(DownloadTransferMapper.PayloadVersion, parsed.Version);
        Assert.Equal("2026-11-29T12:00:00.0000000Z", parsed.CreatedUtc);
        Assert.Single(parsed.Items);

        DownloadTransferItem item = parsed.Items[0];
        Assert.True(item.IsImportable);
        Assert.Null(item.ErrorCode);
        Assert.Equal("http", item.Kind);
        Assert.Equal("https://example.com/archive/release.zip", item.Url);
        Assert.Equal("https://example.com/archive/release.zip", item.NormalizedUrl);
        Assert.Equal("release.zip", item.FileName);
        Assert.Equal("release.zip", item.SafeFileName);
        Assert.Equal("Archives", item.Category);
        Assert.Equal(4, item.Connections);
        Assert.Equal(512, item.SpeedLimitKbPerSec);
        Assert.Equal(new string('a', 64), item.ExpectedSha256);
        Assert.Equal("Release bundle", item.Description);
        Assert.False(item.HasSensitiveData);
        Assert.False(DownloadTransferMapper.ContainsSensitiveData(parsed));
    }

    [Fact]
    public void CreatePayload_IncludesRefererAndUserAgent_AndFlagsSensitive()
    {
        var items = new[]
        {
            new DownloadTransferItem
            {
                Url = "https://cdn.example.com/data.bin",
                FileName = "data.bin",
                SourceUrl = "https://example.com/downloads",
                Referrer = "https://example.com/page",
                UserAgent = "GannetTestAgent/1.0"
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        DownloadTransferItem item = Assert.Single(parsed.Items);
        Assert.True(item.IsImportable);
        Assert.Equal("https://example.com/downloads", item.SourceUrl);
        Assert.Equal("https://example.com/page", item.Referrer);
        Assert.Equal("GannetTestAgent/1.0", item.UserAgent);
        Assert.True(item.HasSensitiveData);
        Assert.True(DownloadTransferMapper.ContainsSensitiveData(parsed));
        Assert.Contains("Transfer contains sensitive credentials", item.Warnings);
    }

    [Fact]
    public void CreatePayload_IncludesAuthAndCookies_AndFlagsSensitive()
    {
        var items = new[]
        {
            new DownloadTransferItem
            {
                Url = "https://files.example.com/protected.tar.gz",
                FileName = "protected.tar.gz",
                AuthUser = "test_user_not_real",
                AuthPass = "TEST_TOKEN_NOT_REAL",
                Cookies =
                [
                    new DownloadTransferCookie
                    {
                        Name = "session",
                        Value = "TEST_COOKIE_NOT_REAL",
                        Domain = "files.example.com",
                        Path = "/download",
                        Secure = true,
                        HttpOnly = true,
                        ExpirationDate = 1893456000.5
                    }
                ]
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        DownloadTransferItem item = Assert.Single(parsed.Items);
        Assert.True(item.IsImportable);
        Assert.True(item.HasSensitiveData);
        Assert.True(DownloadTransferMapper.ContainsSensitiveData(parsed));
        Assert.Equal("test_user_not_real", item.AuthUser);
        Assert.Equal("TEST_TOKEN_NOT_REAL", item.AuthPass);

        DownloadTransferCookie cookie = Assert.Single(item.Cookies);
        Assert.Equal("session", cookie.Name);
        Assert.Equal("TEST_COOKIE_NOT_REAL", cookie.Value);
        Assert.Equal("files.example.com", cookie.Domain);
        Assert.Equal("/download", cookie.Path);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(1893456000.5, cookie.ExpirationDate);
        Assert.Contains("Transfer contains sensitive credentials", item.Warnings);
    }

    [Fact]
    public void CreatePayload_RecordsOmissions_WhenCredentialsExcluded()
    {
        var items = new[]
        {
            new DownloadTransferItem
            {
                Url = "https://example.com/public.iso",
                FileName = "public.iso"
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        DownloadTransferItem item = Assert.Single(parsed.Items);
        Assert.False(item.HasSensitiveData);
        Assert.Contains("Authentication information not included", item.Omissions);
        Assert.Contains("Cookies not included", item.Omissions);
        Assert.Contains("User-Agent header not included", item.Omissions);
        Assert.Contains("Authentication information not included", parsed.GlobalOmissions);
    }

    [Fact]
    public void CreatePayload_UnicodeFileName_IsPreservedInFormC()
    {
        string decomposedName = "e\u0301tude_\u65e5\u672c\u8a9e_report.pdf";
        string expectedFormC = decomposedName.Normalize(NormalizationForm.FormC);

        var items = new[]
        {
            new DownloadTransferItem
            {
                Url = "https://example.com/docs/report.pdf",
                FileName = decomposedName
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        DownloadTransferItem item = Assert.Single(parsed.Items);
        Assert.True(item.IsImportable);
        Assert.True(item.FileName.IsNormalized(NormalizationForm.FormC));
        Assert.Equal(expectedFormC, item.FileName);
        Assert.Equal(expectedFormC, item.SafeFileName);
    }

    [Fact]
    public void CreatePayload_SanitizesTraversalAndBiDi_AndRecordsWarning()
    {
        var items = new[]
        {
            new DownloadTransferItem
            {
                Url = "https://example.com/files/doc.pdf",
                FileName = "../../evil_\u202Efdp.exe"
            }
        };

        string json = DownloadTransferMapper.CreatePayloadJson(items, FixedTimestamp);
        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(json);

        DownloadTransferItem item = Assert.Single(parsed.Items);
        Assert.True(item.IsImportable);
        Assert.Equal("evil_fdp.exe", item.FileName);
        Assert.Equal("evil_fdp.exe", item.SafeFileName);
        Assert.Contains("StrippedDirectoryComponents", item.Omissions);
        Assert.Contains("StrippedBiDiControlCharacter", item.Omissions);

        // When untrusted JSON directly carries an unsanitized filename, ParsePayload keeps original
        // in FileName, puts sanitized output in SafeFileName, and emits a warning.
        string rawPayload = """
            {
              "kind": "gannet.download-list",
              "version": 1,
              "createdUtc": "2026-11-29T12:00:00Z",
              "items": [
                {
                  "kind": "http",
                  "url": "https://example.com/files/doc.pdf",
                  "fileName": "../..\u202Eevil.exe"
                }
              ]
            }
            """;

        DownloadTransferPayload untrustedParsed = DownloadTransferMapper.ParsePayload(rawPayload);
        DownloadTransferItem untrustedItem = Assert.Single(untrustedParsed.Items);
        Assert.True(untrustedItem.IsImportable);
        Assert.Equal("../..\u202Eevil.exe", untrustedItem.FileName);
        Assert.Equal("evil.exe", untrustedItem.SafeFileName);
        Assert.Contains(untrustedItem.Warnings, w => w.Contains("StrippedBiDiControlCharacter", StringComparison.Ordinal));
    }

    [Fact]
    public void CreatePayload_RejectsInvalidUrl_AndTooManyItems_AndOversizedCookie()
    {
        var invalidUrlEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.CreatePayloadJson(
                [
                    new DownloadTransferItem
                    {
                        Url = "file:///C:/secret/TEST_TOKEN_NOT_REAL.txt",
                        FileName = "secret.txt"
                    }
                ],
                FixedTimestamp));
        Assert.Equal("ERR_INVALID_ITEM_URL", invalidUrlEx.Code);
        Assert.Contains("ERR_FORBIDDEN_SCHEME", invalidUrlEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("TEST_TOKEN_NOT_REAL", invalidUrlEx.Message, StringComparison.Ordinal);

        var emptyEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.CreatePayloadJson(Array.Empty<DownloadTransferItem>(), FixedTimestamp));
        Assert.Equal("ERR_NO_ITEMS", emptyEx.Code);

        var tooMany = Enumerable.Range(0, QrTransferConstants.MaxTransferItems + 1)
            .Select(i => new DownloadTransferItem
            {
                Url = $"https://example.com/file_{i}.bin",
                FileName = $"file_{i}.bin"
            })
            .ToArray();

        var tooManyEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.CreatePayloadJson(tooMany, FixedTimestamp));
        Assert.Equal("ERR_TOO_MANY_ITEMS", tooManyEx.Code);

        var oversizedCookieEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.CreatePayloadJson(
                [
                    new DownloadTransferItem
                    {
                        Url = "https://example.com/file.bin",
                        FileName = "file.bin",
                        Cookies =
                        [
                            new DownloadTransferCookie
                            {
                                Name = "big",
                                Value = new string('x', 4097),
                                Domain = "example.com"
                            }
                        ]
                    }
                ],
                FixedTimestamp));
        Assert.Equal("ERR_ITEM_LIMIT", oversizedCookieEx.Code);
    }

    [Fact]
    public void ParsePayload_UnsupportedTypesAreNotImportable()
    {
        string rawPayload = """
            {
              "kind": "gannet.download-list",
              "version": 1,
              "createdUtc": "2026-11-29T12:00:00Z",
              "items": [
                { "kind": "torrent", "url": "https://example.com/file.torrent", "fileName": "file.torrent" },
                { "kind": "magnet", "url": "magnet:?xt=urn:btih:0123456789abcdef", "fileName": "linux.iso" },
                { "kind": "hls", "url": "https://example.com/stream.m3u8", "fileName": "stream.m3u8" },
                { "kind": "http", "url": "file:///C:/Windows/win.ini", "fileName": "win.ini" },
                { "kind": "HTTPS", "url": "javascript:alert(1)", "fileName": "xss.html" }
              ]
            }
            """;

        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(rawPayload);

        Assert.Equal(5, parsed.Items.Count);
        Assert.All(parsed.Items, item => Assert.False(item.IsImportable));

        Assert.Equal("ERR_UNSUPPORTED_TYPE", parsed.Items[0].ErrorCode);
        Assert.Contains("torrent", parsed.Items[0].Reason, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("ERR_UNSUPPORTED_TYPE", parsed.Items[1].ErrorCode);
        Assert.Contains("magnet", parsed.Items[1].Reason, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("ERR_UNSUPPORTED_TYPE", parsed.Items[2].ErrorCode);
        Assert.Contains("hls", parsed.Items[2].Reason, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("ERR_UNSAFE_URL", parsed.Items[3].ErrorCode);
        Assert.Equal("ERR_UNSAFE_URL", parsed.Items[4].ErrorCode);
    }

    [Fact]
    public void ParsePayload_SsrfAndPrivateUrlsRejected()
    {
        string rawPayload = """
            {
              "kind": "gannet.download-list",
              "version": 1,
              "createdUtc": "2026-11-29T12:00:00Z",
              "items": [
                { "kind": "http", "url": "http://127.0.0.1/admin", "fileName": "a.txt" },
                { "kind": "http", "url": "http://localhost:8080/secret", "fileName": "b.txt" },
                { "kind": "http", "url": "http://192.168.1.1/router.cfg", "fileName": "c.txt" },
                { "kind": "https", "url": "https://example.com/valid.zip", "fileName": "valid.zip" }
              ]
            }
            """;

        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(rawPayload);

        Assert.Equal(4, parsed.Items.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.False(parsed.Items[i].IsImportable);
            Assert.Equal("ERR_UNSAFE_URL", parsed.Items[i].ErrorCode);
            Assert.Equal("", parsed.Items[i].NormalizedUrl);
        }

        Assert.True(parsed.Items[3].IsImportable);
        Assert.Null(parsed.Items[3].ErrorCode);
        Assert.Equal("https://example.com/valid.zip", parsed.Items[3].NormalizedUrl);
    }

    [Fact]
    public void ParsePayload_InvalidJson_AndWrongKind_AndWrongVersion_Throw()
    {
        var malformedEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.ParsePayload("{not-json"));
        Assert.Equal("ERR_INVALID_PAYLOAD_JSON", malformedEx.Code);

        var nonObjectEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.ParsePayload("[1,2,3]"));
        Assert.Equal("ERR_INVALID_PAYLOAD_JSON", nonObjectEx.Code);

        var wrongKindEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.ParsePayload("""{"kind":"other.kind","version":1,"items":[]}"""));
        Assert.Equal("ERR_INVALID_PAYLOAD_JSON", wrongKindEx.Code);

        var wrongVersionEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.ParsePayload("""{"kind":"gannet.download-list","version":2,"items":[]}"""));
        Assert.Equal("ERR_INVALID_PAYLOAD_JSON", wrongVersionEx.Code);

        var missingItemsEx = Assert.Throws<QrTransferException>(() =>
            DownloadTransferMapper.ParsePayload("""{"kind":"gannet.download-list","version":1}"""));
        Assert.Equal("ERR_INVALID_PAYLOAD_JSON", missingItemsEx.Code);
    }

    [Fact]
    public void ParsePayload_ItemLimitsEnforced()
    {
        string oversizedUrl = "https://example.com/" + new string('a', 8200);
        string oversizedName = new string('f', 200) + ".zip";
        string oversizedUa = new string('u', 513);

        string rawPayload = JsonSerializer.Serialize(new
        {
            kind = "gannet.download-list",
            version = 1,
            createdUtc = "2026-11-29T12:00:00Z",
            items = new object[]
            {
                new { kind = "http", url = oversizedUrl, fileName = "ok.zip" },
                new { kind = "http", url = "https://example.com/1.zip", fileName = oversizedName },
                new { kind = "http", url = "https://example.com/2.zip", fileName = "ok2.zip", userAgent = oversizedUa },
                new { kind = "http", url = "https://example.com/3.zip", fileName = "ok3.zip", connections = 64 },
                new { kind = "http", url = "https://example.com/4.zip", fileName = "ok4.zip", speedLimitKbPerSec = -1 },
                new { kind = "http", url = "https://example.com/5.zip", fileName = "ok5.zip", expectedSha256 = "not-hex" }
            }
        });

        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(rawPayload);

        Assert.Equal(6, parsed.Items.Count);
        Assert.All(parsed.Items, item =>
        {
            Assert.False(item.IsImportable);
            Assert.Equal("ERR_ITEM_LIMIT", item.ErrorCode);
        });
    }

    [Fact]
    public void ParsePayload_SensitiveFlag_AndValidateResults()
    {
        string rawPayload = """
            {
              "kind": "gannet.download-list",
              "version": 1,
              "createdUtc": "2026-11-29T12:00:00Z",
              "items": [
                {
                  "kind": "https",
                  "url": "https://example.com/private.zip",
                  "fileName": "private.zip",
                  "authUser": "demo",
                  "authPass": "TEST_TOKEN_NOT_REAL"
                },
                {
                  "kind": "http",
                  "url": "http://127.0.0.1/blocked.zip",
                  "fileName": "../blocked.zip"
                }
              ]
            }
            """;

        DownloadTransferPayload parsed = DownloadTransferMapper.ParsePayload(rawPayload);
        Assert.True(DownloadTransferMapper.ContainsSensitiveData(parsed));

        IReadOnlyList<DownloadTransferValidationResult> results = DownloadTransferMapper.Validate(parsed);
        Assert.Equal(2, results.Count);

        Assert.True(results[0].IsValid);
        Assert.Null(results[0].ErrorCode);
        Assert.Equal("private.zip", results[0].SafeFileName);
        Assert.Equal("https://example.com/private.zip", results[0].NormalizedUrl);
        Assert.Contains("Transfer contains sensitive credentials", results[0].Warnings);

        Assert.False(results[1].IsValid);
        Assert.Equal("ERR_UNSAFE_URL", results[1].ErrorCode);
        Assert.Equal("blocked.zip", results[1].SafeFileName);
        Assert.Equal("", results[1].NormalizedUrl);
        Assert.Contains(results[1].Warnings, w => w.Contains("StrippedDirectoryComponents", StringComparison.Ordinal));
    }

    [Fact]
    public void EndToEnd_ProtocolRoundTrip_WithMapperPayload()
    {
        const string fakeToken = "TEST_TOKEN_NOT_REAL";
        string unicodeFileName = "e\u0301tude_\u65e5\u672c\u8a9e_bundle.tar.gz";
        string expectedFormC = unicodeFileName.Normalize(NormalizationForm.FormC);

        // 1. Built without a passphrase (credentials excluded)
        var publicItems = new[]
        {
            new DownloadTransferItem
            {
                Kind = "https",
                Url = "https://downloads.example.com/releases/bundle.tar.gz",
                FileName = unicodeFileName,
                Category = "Docs",
                Connections = 4
            }
        };

        string publicJson = DownloadTransferMapper.CreatePayloadJson(publicItems, FixedTimestamp);
        QrTransferBuildResult publicBuilt = QrTransferProtocol.Build(
            publicJson,
            new QrTransferOptions { UseGzip = false, Passphrase = null });

        foreach (string envelopeJson in publicBuilt.Envelopes)
        {
            Assert.DoesNotContain(fakeToken, envelopeJson, StringComparison.Ordinal);
        }

        var publicParts = publicBuilt.Envelopes
            .Select(e => QrTransferProtocol.Parse(e).Envelope!)
            .ToList();
        QrTransferReconstructionResult publicReconstructed = QrTransferProtocol.Reconstruct(publicParts);
        Assert.True(publicReconstructed.Success);
        Assert.DoesNotContain(fakeToken, publicReconstructed.PayloadJson!, StringComparison.Ordinal);

        DownloadTransferPayload publicParsed = DownloadTransferMapper.ParsePayload(publicReconstructed.PayloadJson!);
        DownloadTransferItem publicItem = Assert.Single(publicParsed.Items);
        Assert.True(publicItem.IsImportable);
        Assert.False(publicItem.HasSensitiveData);
        Assert.Null(publicItem.AuthPass);
        Assert.Equal(expectedFormC, publicItem.FileName);
        Assert.Equal(expectedFormC, publicItem.SafeFileName);
        Assert.Contains("Authentication information not included", publicItem.Omissions);

        // 2. Caller explicitly supplies credentials and protects transfer with a passphrase
        var authItems = new[]
        {
            new DownloadTransferItem
            {
                Kind = "https",
                Url = "https://downloads.example.com/releases/bundle.tar.gz",
                FileName = unicodeFileName,
                AuthUser = "test_user_not_real",
                AuthPass = fakeToken,
                Category = "Docs",
                Connections = 4
            }
        };

        const string passphrase = "test-qr-passphrase-not-real";
        string authJson = DownloadTransferMapper.CreatePayloadJson(authItems, FixedTimestamp);
        QrTransferBuildResult authBuilt = QrTransferProtocol.Build(
            authJson,
            new QrTransferOptions { UseGzip = true, Passphrase = passphrase });

        Assert.True(authBuilt.Encrypted);
        foreach (string envelopeJson in authBuilt.Envelopes)
        {
            Assert.DoesNotContain(fakeToken, envelopeJson, StringComparison.Ordinal);
        }

        var authParts = authBuilt.Envelopes
            .Select(e => QrTransferProtocol.Parse(e).Envelope!)
            .ToList();
        QrTransferReconstructionResult authReconstructed = QrTransferProtocol.Reconstruct(authParts, passphrase);
        Assert.True(authReconstructed.Success);
        Assert.Contains(fakeToken, authReconstructed.PayloadJson!, StringComparison.Ordinal);

        DownloadTransferPayload authParsed = DownloadTransferMapper.ParsePayload(authReconstructed.PayloadJson!);
        DownloadTransferItem authItem = Assert.Single(authParsed.Items);
        Assert.True(authItem.IsImportable);
        Assert.True(authItem.HasSensitiveData);
        Assert.Equal("https://downloads.example.com/releases/bundle.tar.gz", authItem.Url);
        Assert.Equal(expectedFormC, authItem.FileName);
        Assert.Equal(expectedFormC, authItem.SafeFileName);
        Assert.Equal("test_user_not_real", authItem.AuthUser);
        Assert.Equal(fakeToken, authItem.AuthPass);
        Assert.Equal("Docs", authItem.Category);
        Assert.Equal(4, authItem.Connections);
    }
}
