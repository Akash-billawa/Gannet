using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Gannet.Core.QrTransfer;

namespace Gannet.Core.Tests.QrTransfer;

public sealed class QrTransferProtocolTests
{
    [Fact]
    public void Build_SmallPayload_ProducesOneValidEnvelope()
    {
        const string payload = """{"items":[{"url":"https://example.com/file.zip"}]}""";

        QrTransferBuildResult built = QrTransferProtocol.Build(payload);

        Assert.Equal(1, built.PartCount);
        Assert.Single(built.Envelopes);
        Assert.StartsWith("{\"t\":\"gannet.download-transfer\",\"v\":1,", built.Envelopes[0], StringComparison.Ordinal);

        QrTransferParseResult parsed = QrTransferProtocol.Parse(built.Envelopes[0]);
        Assert.True(parsed.Success);
        Assert.NotNull(parsed.Envelope);
        Assert.Equal(QrTransferOptions.Default.Pbkdf2Iterations, parsed.Envelope!.Pbkdf2Iterations);
        Assert.Equal(built.Envelopes[0], QrTransferProtocol.Serialize(parsed.Envelope!));

        using (JsonDocument doc = JsonDocument.Parse(built.Envelopes[0]))
        {
            string[] actualKeys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(["t", "v", "id", "i", "n", "sha", "len", "cmp", "cry", "iter", "p"], actualKeys);
        }

        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(new[] { parsed.Envelope! });
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Build_LargePayload_SplitsIntoOrderedParts()
    {
        // Build an incompressible-ish or uncompressed ~500-byte JSON payload
        var sb = new StringBuilder();
        sb.Append("{\"entries\":[");
        for (int i = 0; i < 12; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append($"{{\"k\":\"item_{i:D2}_{Guid.NewGuid():N}\"}}");
        }
        sb.Append("]}");
        string payload = sb.ToString();
        Assert.True(Encoding.UTF8.GetByteCount(payload) >= 500);

        var options = new QrTransferOptions
        {
            TargetPayloadBytesPerPart = 64,
            UseGzip = false
        };

        QrTransferBuildResult built = QrTransferProtocol.Build(payload, options);

        Assert.True(built.PartCount > 1);
        Assert.Equal(built.PartCount, built.Envelopes.Count);
        Assert.False(built.Compressed);
        Assert.False(built.Encrypted);

        var parsedParts = new List<QrTransferEnvelope>(built.PartCount);
        for (int i = 0; i < built.Envelopes.Count; i++)
        {
            QrTransferParseResult parsed = QrTransferProtocol.Parse(built.Envelopes[i]);
            Assert.True(parsed.Success);
            Assert.NotNull(parsed.Envelope);
            Assert.Equal(i, parsed.Envelope!.PartIndex);
            Assert.Equal(built.PartCount, parsed.Envelope.PartCount);
            parsedParts.Add(parsed.Envelope);
        }

        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(parsedParts);
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Build_UnicodePayload_ChunkingIsByteAccurate()
    {
        var sb = new StringBuilder();
        sb.Append("{\"titles\":[");
        for (int i = 0; i < 30; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append($"\"テスト項目_{i}_🚀🎉_漢字\"");
        }
        sb.Append("]}");
        string payload = sb.ToString();

        const int targetBytes = 47;
        var options = new QrTransferOptions
        {
            TargetPayloadBytesPerPart = targetBytes,
            UseGzip = false
        };

        QrTransferBuildResult built = QrTransferProtocol.Build(payload, options);
        Assert.True(built.PartCount > 1);

        var parts = new List<QrTransferEnvelope>(built.PartCount);
        foreach (string raw in built.Envelopes)
        {
            QrTransferParseResult parsed = QrTransferProtocol.Parse(raw);
            Assert.True(parsed.Success);
            Assert.NotNull(parsed.Envelope);
            Assert.True(QrTransferProtocol.TryBase64UrlDecode(parsed.Envelope!.PayloadPart, out byte[] chunk));
            Assert.InRange(chunk.Length, 1, targetBytes);
            parts.Add(parsed.Envelope);
        }

        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(parts);
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Build_CompressiblePayload_UsesGzip_AndReconstructs()
    {
        string repeated = new('A', 1200);
        string payload = $"{{\"data\":\"{repeated}\"}}";

        QrTransferBuildResult built = QrTransferProtocol.Build(payload, new QrTransferOptions { UseGzip = true });

        Assert.True(built.Compressed);
        var parts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        Assert.All(parts, p => Assert.Equal(QrTransferConstants.CompressionGzip, p.Compression));

        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(parts);
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Build_WithPassphrase_EncryptsPayload_AndRequiresCorrectPassphrase()
    {
        const string secretMarker = "SUPER_SECRET_DOWNLOAD_TOKEN_987654321";
        string payload = $"{{\"secret\":\"{secretMarker}\",\"url\":\"https://example.com/private\"}}";
        const string passphrase = "test-only-passphrase-value";

        QrTransferBuildResult built = QrTransferProtocol.Build(
            payload,
            new QrTransferOptions { Passphrase = passphrase, UseGzip = false });

        Assert.True(built.Encrypted);
        foreach (string envelopeJson in built.Envelopes)
        {
            Assert.DoesNotContain(secretMarker, envelopeJson, StringComparison.Ordinal);
            Assert.DoesNotContain(passphrase, envelopeJson, StringComparison.Ordinal);
        }

        var parts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        Assert.All(parts, p => Assert.Equal(QrTransferConstants.CipherAesGcm, p.Cipher));

        QrTransferReconstructionResult missingPass = QrTransferProtocol.Reconstruct(parts);
        Assert.False(missingPass.Success);
        Assert.Equal("ERR_PASSPHRASE_REQUIRED", missingPass.ErrorCode);

        QrTransferReconstructionResult wrongPass = QrTransferProtocol.Reconstruct(parts, "wrong-passphrase");
        Assert.False(wrongPass.Success);
        Assert.Equal("ERR_DECRYPTION_FAILED", wrongPass.ErrorCode);

        QrTransferReconstructionResult okPass = QrTransferProtocol.Reconstruct(parts, passphrase);
        Assert.True(okPass.Success);
        Assert.Equal(payload, okPass.PayloadJson);
    }

    [Fact]
    public void Build_WithNonDefaultPbkdf2Iterations_ReconstructsWithNoCallerOptions()
    {
        const string payload = """{"secret":"NON_DEFAULT_ITER_TOKEN","items":[1,2,3]}""";
        const string passphrase = "custom-iter-passphrase";
        const int customIterations = 20_000;

        QrTransferBuildResult built = QrTransferProtocol.Build(
            payload,
            new QrTransferOptions
            {
                Passphrase = passphrase,
                Pbkdf2Iterations = customIterations
            });

        var parts = new List<QrTransferEnvelope>(built.Envelopes.Count);
        foreach (string raw in built.Envelopes)
        {
            QrTransferParseResult parsed = QrTransferProtocol.Parse(raw);
            Assert.True(parsed.Success);
            Assert.NotNull(parsed.Envelope);
            Assert.Equal(customIterations, parsed.Envelope!.Pbkdf2Iterations);
            Assert.Equal(raw, QrTransferProtocol.Serialize(parsed.Envelope));
            parts.Add(parsed.Envelope);
        }

        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(parts, passphrase);
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Build_4KiBCompressiblePayload_DefaultOptions_ProducesEnvelopesUnder800Chars()
    {
        Assert.Equal(100, QrTransferConstants.TargetPayloadBytesPerPart);
        Assert.Equal(100, QrTransferOptions.Default.TargetPayloadBytesPerPart);
        Assert.Equal(200, QrTransferConstants.MaxPartCount);

        var sb = new StringBuilder();
        sb.Append("{\"items\":[");
        int idx = 0;
        while (Encoding.UTF8.GetByteCount(sb.ToString()) < 4096)
        {
            if (idx > 0) sb.Append(',');
            sb.Append($"{{\"url\":\"https://example.com/downloads/archive-{idx:D4}.tar.gz\",\"category\":\"release\"}}");
            idx++;
        }
        sb.Append("]}");
        string payload = sb.ToString();
        Assert.True(Encoding.UTF8.GetByteCount(payload) >= 4096);

        QrTransferBuildResult built = QrTransferProtocol.Build(payload);

        Assert.True(built.Compressed);
        Assert.NotEmpty(built.Envelopes);
        Assert.All(built.Envelopes, envelope => Assert.True(envelope.Length <= 800, $"Envelope length {envelope.Length} exceeded 800."));

        var parts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(parts);
        Assert.True(reconstructed.Success);
        Assert.Equal(payload, reconstructed.PayloadJson);
    }

    [Fact]
    public void Reconstruct_TamperedPart_FailsChecksum()
    {
        const string payload = """{"file":"alpha.bin","size":42}""";
        QrTransferBuildResult built = QrTransferProtocol.Build(payload, new QrTransferOptions { UseGzip = false });
        QrTransferEnvelope original = QrTransferProtocol.Parse(built.Envelopes[0]).Envelope!;

        Assert.True(QrTransferProtocol.TryBase64UrlDecode(original.PayloadPart, out byte[] bytes));
        bytes[0] ^= 0x01;
        QrTransferEnvelope tampered = original with { PayloadPart = QrTransferProtocol.Base64UrlEncode(bytes) };

        QrTransferReconstructionResult result = QrTransferProtocol.Reconstruct(new[] { tampered });

        Assert.False(result.Success);
        Assert.Equal("ERR_CHECKSUM_MISMATCH", result.ErrorCode);
    }

    [Fact]
    public void Parse_RejectsUnsupportedVersion_AndWrongType_AndUnknownField_AndDuplicateKey()
    {
        QrTransferBuildResult built = QrTransferProtocol.Build("""{"ok":true}""");
        QrTransferEnvelope valid = QrTransferProtocol.Parse(built.Envelopes[0]).Envelope!;

        string wrongVersion = QrTransferProtocol.Serialize(valid with { Version = 2 });
        QrTransferParseResult rVersion = QrTransferProtocol.Parse(wrongVersion);
        Assert.False(rVersion.Success);
        Assert.Equal("ERR_UNSUPPORTED_VERSION", rVersion.ErrorCode);

        string wrongType = QrTransferProtocol.Serialize(valid with { Type = "other.type" });
        QrTransferParseResult rType = QrTransferProtocol.Parse(wrongType);
        Assert.False(rType.Success);
        Assert.Equal("ERR_INVALID_TYPE", rType.ErrorCode);

        string unknownField = built.Envelopes[0].Replace("\"p\":", "\"extra\":1,\"p\":", StringComparison.Ordinal);
        QrTransferParseResult rUnknown = QrTransferProtocol.Parse(unknownField);
        Assert.False(rUnknown.Success);
        Assert.Equal("ERR_INVALID_SCHEMA", rUnknown.ErrorCode);

        string duplicateKey = built.Envelopes[0].Replace("\"v\":1,", "\"v\":1,\"v\":1,", StringComparison.Ordinal);
        QrTransferParseResult rDuplicate = QrTransferProtocol.Parse(duplicateKey);
        Assert.False(rDuplicate.Success);
        Assert.Equal("ERR_INVALID_SCHEMA", rDuplicate.ErrorCode);

        string missingField = $"{{\"t\":\"{valid.Type}\",\"v\":1}}";
        QrTransferParseResult rMissing = QrTransferProtocol.Parse(missingField);
        Assert.False(rMissing.Success);
        Assert.Equal("ERR_INVALID_SCHEMA", rMissing.ErrorCode);
    }

    [Fact]
    public void Parse_RejectsBadMetadata()
    {
        QrTransferBuildResult built = QrTransferProtocol.Build("""{"ok":true}""");
        QrTransferEnvelope valid = QrTransferProtocol.Parse(built.Envelopes[0]).Envelope!;

        QrTransferParseResult badId = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { TransferId = valid.TransferId.ToUpperInvariant() }));
        Assert.False(badId.Success);
        Assert.Equal("ERR_INVALID_TRANSFER_ID", badId.ErrorCode);

        QrTransferParseResult badSha = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { PayloadSha256 = "not-a-sha" }));
        Assert.False(badSha.Success);
        Assert.Equal("ERR_INVALID_CHECKSUM", badSha.ErrorCode);

        QrTransferParseResult indexOutOfRange = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { PartIndex = 1, PartCount = 1 }));
        Assert.False(indexOutOfRange.Success);
        Assert.Equal("ERR_INVALID_PART_INDEX", indexOutOfRange.ErrorCode);

        QrTransferParseResult zeroPartCount = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { PartCount = 0 }));
        Assert.False(zeroPartCount.Success);
        Assert.Equal("ERR_INVALID_PART_COUNT", zeroPartCount.ErrorCode);

        QrTransferParseResult tooHighPartCount = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { PartCount = QrTransferConstants.MaxPartCount + 1 }));
        Assert.False(tooHighPartCount.Success);
        Assert.Equal("ERR_INVALID_PART_COUNT", tooHighPartCount.ErrorCode);

        string oversize = new('x', QrTransferConstants.MaxEnvelopeChars + 1);
        QrTransferParseResult rOversize = QrTransferProtocol.Parse(oversize);
        Assert.False(rOversize.Success);
        Assert.Equal("ERR_ENVELOPE_TOO_LARGE", rOversize.ErrorCode);

        QrTransferParseResult badBase64Url = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { PayloadPart = "AQI=" }));
        Assert.False(badBase64Url.Success);
        Assert.Equal("ERR_INVALID_PAYLOAD", badBase64Url.ErrorCode);

        QrTransferParseResult iterTooLow = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { Pbkdf2Iterations = 9_999 }));
        Assert.False(iterTooLow.Success);
        Assert.Equal("ERR_INVALID_OPTIONS", iterTooLow.ErrorCode);

        QrTransferParseResult iterTooHigh = QrTransferProtocol.Parse(
            QrTransferProtocol.Serialize(valid with { Pbkdf2Iterations = 600_001 }));
        Assert.False(iterTooHigh.Success);
        Assert.Equal("ERR_INVALID_OPTIONS", iterTooHigh.ErrorCode);

        string iterNotNumber = built.Envelopes[0].Replace("\"iter\":100000,", "\"iter\":\"100000\",", StringComparison.Ordinal);
        QrTransferParseResult rIterNotNumber = QrTransferProtocol.Parse(iterNotNumber);
        Assert.False(rIterNotNumber.Success);
        Assert.Equal("ERR_INVALID_OPTIONS", rIterNotNumber.ErrorCode);
    }

    [Fact]
    public void Build_RejectsOversizePayload_AndTooManyParts_AndEmptyPayload()
    {
        QrTransferException emptyEx = Assert.Throws<QrTransferException>(() => QrTransferProtocol.Build(""));
        Assert.Equal("ERR_EMPTY_PAYLOAD", emptyEx.Code);

        QrTransferException nullEx = Assert.Throws<QrTransferException>(() => QrTransferProtocol.Build(null!));
        Assert.Equal("ERR_EMPTY_PAYLOAD", nullEx.Code);

        string oversizePayload = $"{{\"d\":\"{new string('a', QrTransferConstants.MaxPayloadBytes)}\"}}";
        QrTransferException oversizeEx = Assert.Throws<QrTransferException>(() => QrTransferProtocol.Build(oversizePayload));
        Assert.Equal("ERR_PAYLOAD_TOO_LARGE", oversizeEx.Code);

        string tooManyPartsPayload = $"{{\"d\":\"{new string('x', 250)}\"}}";
        QrTransferException tooManyEx = Assert.Throws<QrTransferException>(() =>
            QrTransferProtocol.Build(tooManyPartsPayload, new QrTransferOptions
            {
                UseGzip = false,
                TargetPayloadBytesPerPart = 1
            }));
        Assert.Equal("ERR_TOO_MANY_PARTS", tooManyEx.Code);
    }

    [Fact]
    public void Build_TransferIdsAreRandomAndValidFormat()
    {
        const string payload = """{"id":1}""";

        QrTransferBuildResult first = QrTransferProtocol.Build(payload);
        QrTransferBuildResult second = QrTransferProtocol.Build(payload);

        Assert.NotEqual(first.TransferId, second.TransferId);
        Assert.Equal(32, first.TransferId.Length);
        Assert.Equal(32, second.TransferId.Length);
        Assert.All(first.TransferId, c => Assert.True((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
        Assert.All(second.TransferId, c => Assert.True((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
    }

    [Fact]
    public void Reconstruct_MismatchedMetadataBetweenParts_Fails()
    {
        string payload = $"{{\"items\":[{string.Join(',', Enumerable.Range(0, 15).Select(i => $"\"{Guid.NewGuid():N}\""))}]}}";
        QrTransferBuildResult built = QrTransferProtocol.Build(
            payload,
            new QrTransferOptions { UseGzip = false, TargetPayloadBytesPerPart = 64 });

        var parts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        Assert.True(parts.Count >= 2);

        parts[1] = parts[1] with { PayloadSha256 = new string('0', 64) };

        QrTransferReconstructionResult result = QrTransferProtocol.Reconstruct(parts);
        Assert.False(result.Success);
        Assert.Equal("ERR_METADATA_MISMATCH", result.ErrorCode);

        var iterMismatchParts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        iterMismatchParts[1] = iterMismatchParts[1] with { Pbkdf2Iterations = 20_000 };
        QrTransferReconstructionResult iterMismatchResult = QrTransferProtocol.Reconstruct(iterMismatchParts);
        Assert.False(iterMismatchResult.Success);
        Assert.Equal("ERR_METADATA_MISMATCH", iterMismatchResult.ErrorCode);
    }

    [Fact]
    public void Reconstruct_MissingPart_FailsERR_MISSING_PARTS()
    {
        string payload = $"{{\"items\":[{string.Join(',', Enumerable.Range(0, 15).Select(i => $"\"{Guid.NewGuid():N}\""))}]}}";
        QrTransferBuildResult built = QrTransferProtocol.Build(
            payload,
            new QrTransferOptions { UseGzip = false, TargetPayloadBytesPerPart = 64 });

        var parts = built.Envelopes.Select(e => QrTransferProtocol.Parse(e).Envelope!).ToList();
        Assert.True(parts.Count >= 2);

        QrTransferReconstructionResult subsetResult = QrTransferProtocol.Reconstruct(parts.Take(parts.Count - 1).ToList());
        Assert.False(subsetResult.Success);
        Assert.Equal("ERR_MISSING_PARTS", subsetResult.ErrorCode);

        parts[1] = parts[0];
        QrTransferReconstructionResult duplicateIndexResult = QrTransferProtocol.Reconstruct(parts);
        Assert.False(duplicateIndexResult.Success);
        Assert.Equal("ERR_MISSING_PARTS", duplicateIndexResult.ErrorCode);
    }

    [Fact]
    public void Reconstruct_DecompressionLimit_FailsERR_DECOMPRESSION_LIMIT()
    {
        byte[] oversizePlaintext = Encoding.UTF8.GetBytes(new string('A', QrTransferConstants.MaxPayloadBytes + 1));
        byte[] gzipped;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                gz.Write(oversizePlaintext, 0, oversizePlaintext.Length);
            }
            gzipped = ms.ToArray();
        }

        var envelope = new QrTransferEnvelope
        {
            Type = QrTransferConstants.TypeTag,
            Version = QrTransferConstants.Version,
            TransferId = new string('a', 32),
            PartIndex = 0,
            PartCount = 1,
            PayloadSha256 = new string('b', 64),
            PlaintextLength = 10,
            Compression = QrTransferConstants.CompressionGzip,
            Cipher = QrTransferConstants.CipherNone,
            Pbkdf2Iterations = QrTransferOptions.Default.Pbkdf2Iterations,
            PayloadPart = QrTransferProtocol.Base64UrlEncode(gzipped)
        };

        QrTransferReconstructionResult result = QrTransferProtocol.Reconstruct(new[] { envelope });
        Assert.False(result.Success);
        Assert.Equal("ERR_DECOMPRESSION_LIMIT", result.ErrorCode);
    }

    [Fact]
    public void Base64UrlHelpers_RoundTripAndRejectInvalid()
    {
        byte[] sample = [0x00, 0xFB, 0xFF, 0x10, 0x20];
        string encoded = QrTransferProtocol.Base64UrlEncode(sample);

        Assert.DoesNotContain('=', encoded);
        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.True(QrTransferProtocol.TryBase64UrlDecode(encoded, out byte[] decoded));
        Assert.Equal(sample, decoded);

        Assert.False(QrTransferProtocol.TryBase64UrlDecode(null, out _));
        Assert.False(QrTransferProtocol.TryBase64UrlDecode("A", out _));
        Assert.False(QrTransferProtocol.TryBase64UrlDecode("AA==", out _));
        Assert.False(QrTransferProtocol.TryBase64UrlDecode("AB+D", out _));
        Assert.False(QrTransferProtocol.TryBase64UrlDecode("AB/D", out _));
    }
}
