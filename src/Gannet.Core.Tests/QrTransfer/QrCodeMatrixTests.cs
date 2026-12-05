using System.Text;
using Gannet.Core.QrTransfer;

namespace Gannet.Core.Tests.QrTransfer;

public sealed class QrCodeMatrixTests
{
    [Fact]
    public void Capacity_KnownVersions_MatchSpec()
    {
        Assert.Equal(14, QrCodeMatrix.MaxByteCapacity(1));
        Assert.Equal(213, QrCodeMatrix.MaxByteCapacity(10));
    }

    [Fact]
    public void Encode_Version1_HasExpectedGeometry()
    {
        QrMatrix matrix = QrCodeMatrix.Encode("HELLO");

        Assert.Equal(1, matrix.Version);
        Assert.Equal(21, matrix.ModuleCount);
        Assert.Equal(4, matrix.QuietZone);
        Assert.Equal(29, matrix.Modules.GetLength(0));
        Assert.Equal(29, matrix.Modules.GetLength(1));

        // Top-left, top-right, and bottom-left finder outer corners (with 4-module quiet zone).
        Assert.True(matrix.IsDark(4, 4));
        Assert.True(matrix.IsDark(4, 24));
        Assert.True(matrix.IsDark(24, 4));

        // Timing pattern on inner row 6: col 8 is dark (even), col 9 is light (odd).
        Assert.True(matrix.IsDark(4 + 6, 4 + 8));
        Assert.False(matrix.IsDark(4 + 6, 4 + 9));

        // Fixed dark module at inner (row size - 8, col 8) = (13, 8).
        Assert.True(matrix.IsDark(4 + 13, 4 + 8));

        // Entire 4-module quiet-zone border must be light (false).
        int outerSize = matrix.Modules.GetLength(0);
        for (int r = 0; r < outerSize; r++)
        {
            for (int c = 0; c < outerSize; c++)
            {
                bool inQuietZone = r < 4 || r >= outerSize - 4 || c < 4 || c >= outerSize - 4;
                if (inQuietZone)
                {
                    Assert.False(matrix.IsDark(r, c));
                }
            }
        }
    }

    [Fact]
    public void RoundTrip_Ascii()
    {
        const string input = "gannet-qr-ascii-payload-0123456789";

        QrMatrix encoded = QrCodeMatrix.Encode(input);
        QrDecodeResult decoded = QrCodeMatrix.Decode(encoded.Modules);

        Assert.True(decoded.Success);
        Assert.Equal(input, decoded.Text);
    }

    [Fact]
    public void RoundTrip_Unicode_AndEmoji()
    {
        const string input = "日本語テスト • Café ☕ • Rocket 🚀🎉 • Ελληνικά";

        QrMatrix encoded = QrCodeMatrix.Encode(input);
        QrDecodeResult decoded = QrCodeMatrix.Decode(encoded.Modules);

        Assert.True(decoded.Success);
        Assert.Equal(input, decoded.Text);
    }

    [Fact]
    public void RoundTrip_AcrossVersions()
    {
        string[] payloads =
        [
            new string('A', 10),   // Version 1
            new string('B', 75),   // Version 5
            new string('C', 200),  // Version 10
            new string('D', 600),  // Version ~19
        ];

        int previousVersion = 0;
        foreach (string payload in payloads)
        {
            QrMatrix encoded = QrCodeMatrix.Encode(payload);
            Assert.True(encoded.Version > previousVersion, $"Expected version > {previousVersion}, got {encoded.Version}.");
            previousVersion = encoded.Version;

            QrDecodeResult decoded = QrCodeMatrix.Decode(encoded.Modules);
            Assert.True(decoded.Success, $"Decode failed for version {encoded.Version}: {decoded.ErrorCode} {decoded.Reason}");
            Assert.Equal(payload, decoded.Text);
        }

        Assert.True(previousVersion >= 18);
    }

    [Fact]
    public void RoundTrip_TransferEnvelopes_EndToEnd()
    {
        var itemsJson = new StringBuilder();
        itemsJson.Append("{\"items\":[");
        for (int i = 0; i < 3; i++)
        {
            if (i > 0) itemsJson.Append(',');
            string tokenA = $"{i:D2}{Convert.ToHexString(Enumerable.Range(0, 64).Select(x => (byte)(x * 17 + i * 31)).ToArray())}";
            string tokenB = $"{i:D2}{Convert.ToHexString(Enumerable.Range(0, 64).Select(x => (byte)(x * 29 + i * 53)).ToArray())}";
            itemsJson.Append($"{{\"url\":\"https://example.invalid/downloads/item-{i}.bin?t={tokenA}\",\"note\":\"{tokenB}\"}}");
        }
        itemsJson.Append("]}");
        string originalJson = itemsJson.ToString();

        QrTransferBuildResult built = QrTransferProtocol.Build(originalJson);
        Assert.True(built.Envelopes.Count >= 2);

        var parsedEnvelopes = new List<QrTransferEnvelope>(built.Envelopes.Count);
        foreach (string envelope in built.Envelopes)
        {
            QrMatrix matrix = QrCodeMatrix.Encode(envelope);
            QrDecodeResult decoded = QrCodeMatrix.Decode(matrix.Modules);
            Assert.True(decoded.Success, $"QR decode failed: {decoded.ErrorCode} {decoded.Reason}");

            QrTransferParseResult parsed = QrTransferProtocol.Parse(decoded.Text!);
            Assert.True(parsed.Success, $"Envelope parse failed: {parsed.ErrorCode} {parsed.Reason}");
            Assert.NotNull(parsed.Envelope);
            parsedEnvelopes.Add(parsed.Envelope!);
        }

        List<QrTransferEnvelope> ordered = parsedEnvelopes.OrderBy(e => e.PartIndex).ToList();
        QrTransferReconstructionResult reconstructed = QrTransferProtocol.Reconstruct(ordered);

        Assert.True(reconstructed.Success, $"Reconstruction failed: {reconstructed.ErrorCode} {reconstructed.Reason}");
        Assert.Equal(originalJson, reconstructed.PayloadJson);
    }

    [Fact]
    public void Encode_Oversize_ThrowsERR_QR_TOO_LARGE()
    {
        int maxBytes = QrCodeMatrix.MaxByteCapacity(QrCodeMatrix.MaxVersion);
        string oversize = new('Z', maxBytes + 1);

        QrTransferException ex = Assert.Throws<QrTransferException>(() => QrCodeMatrix.Encode(oversize));
        Assert.Equal("ERR_QR_TOO_LARGE", ex.Code);
    }

    [Fact]
    public void Encode_Empty_ThrowsERR_QR_EMPTY()
    {
        QrTransferException emptyEx = Assert.Throws<QrTransferException>(() => QrCodeMatrix.Encode(string.Empty));
        Assert.Equal("ERR_QR_EMPTY", emptyEx.Code);

        QrTransferException nullEx = Assert.Throws<QrTransferException>(() => QrCodeMatrix.Encode(null!));
        Assert.Equal("ERR_QR_EMPTY", nullEx.Code);
    }

    [Fact]
    public void Decode_WrongDimensions_FailsERR_INVALID_MATRIX()
    {
        QrDecodeResult tooSmall = QrCodeMatrix.Decode(new bool[10, 10]);
        Assert.False(tooSmall.Success);
        Assert.Equal("ERR_INVALID_MATRIX", tooSmall.ErrorCode);

        QrDecodeResult nonSquare = QrCodeMatrix.Decode(new bool[29, 30]);
        Assert.False(nonSquare.Success);
        Assert.Equal("ERR_INVALID_MATRIX", nonSquare.ErrorCode);

        // Wrong quiet zone width (3 instead of 4 around a 21x21 symbol).
        QrMatrix valid = QrCodeMatrix.Encode("TEST");
        bool[,] wrongQuietZone = new bool[27, 27];
        for (int r = 0; r < 21; r++)
        {
            for (int c = 0; c < 21; c++)
            {
                wrongQuietZone[3 + r, 3 + c] = valid.Modules[4 + r, 4 + c];
            }
        }

        QrDecodeResult quietResult = QrCodeMatrix.Decode(wrongQuietZone);
        Assert.False(quietResult.Success);
        Assert.Equal("ERR_INVALID_MATRIX", quietResult.ErrorCode);
    }

    [Fact]
    public void Decode_TamperedFormatInfo_Fails()
    {
        const string original = "FORMAT-CHECK-PAYLOAD";
        QrMatrix encoded = QrCodeMatrix.Encode(original);
        bool[,] tampered = (bool[,])encoded.Modules.Clone();

        // Flip bit 0 of Copy A format info at inner (row 8, col 0) -> outer (12, 4).
        tampered[4 + 8, 4 + 0] = !tampered[4 + 8, 4 + 0];

        QrDecodeResult result = QrCodeMatrix.Decode(tampered);

        Assert.False(result.Success);
        Assert.Equal("ERR_INVALID_FORMAT", result.ErrorCode);
        Assert.NotEqual(original, result.Text);
    }

    [Fact]
    public void Encode_IsDeterministicForSameInput()
    {
        const string input = "Deterministic QR matrix encoding check 12345!";

        QrMatrix first = QrCodeMatrix.Encode(input);
        QrMatrix second = QrCodeMatrix.Encode(input);

        Assert.Equal(first.Version, second.Version);
        Assert.Equal(first.ModuleCount, second.ModuleCount);
        Assert.Equal(first.QuietZone, second.QuietZone);
        Assert.Equal(first.Modules.GetLength(0), second.Modules.GetLength(0));
        Assert.Equal(first.Modules.GetLength(1), second.Modules.GetLength(1));

        int size = first.Modules.GetLength(0);
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                Assert.Equal(first.Modules[r, c], second.Modules[r, c]);
            }
        }
    }
}
