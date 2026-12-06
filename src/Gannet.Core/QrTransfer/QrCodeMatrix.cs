using System.Text;

namespace Gannet.Core.QrTransfer;

/// <summary>
/// Represents an encoded QR code matrix including its surrounding quiet zone.
/// </summary>
public sealed record QrMatrix
{
    /// <summary>
    /// QR version in the range <see cref="QrCodeMatrix.MinVersion"/>..<see cref="QrCodeMatrix.MaxVersion"/>.
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    /// Side length of the inner QR symbol without the quiet zone (<c>21 + 4 * (Version - 1)</c>).
    /// </summary>
    public int ModuleCount { get; init; }

    /// <summary>
    /// Width of the light quiet-zone margin on each side in modules.
    /// </summary>
    public int QuietZone { get; init; } = QrCodeMatrix.QuietZoneModules;

    /// <summary>
    /// Square module grid of side <c>ModuleCount + 2 * QuietZone</c>, indexed as <c>[row, col]</c>,
    /// where <see langword="true"/> indicates a dark module and <see langword="false"/> indicates a light module.
    /// </summary>
    public bool[,] Modules { get; init; } = new bool[0, 0];

    /// <summary>
    /// Returns <see langword="true"/> if the module at <paramref name="row"/>, <paramref name="col"/> is dark;
    /// returns <see langword="false"/> for light modules or out-of-bounds coordinates.
    /// </summary>
    public bool IsDark(int row, int col)
    {
        if (row < 0 || col < 0 || row >= Modules.GetLength(0) || col >= Modules.GetLength(1))
        {
            return false;
        }

        return Modules[row, col];
    }
}

/// <summary>
/// Result of decoding a clean QR code matrix.
/// </summary>
public sealed record QrDecodeResult
{
    public bool Success { get; init; }
    public string? Text { get; init; }
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }

    public static QrDecodeResult Ok(string text) =>
        new() { Success = true, Text = text };

    public static QrDecodeResult Fail(string code, string reason) =>
        new() { Success = false, ErrorCode = code, Reason = reason };
}

/// <summary>
/// Self-contained QR matrix encoder and clean-matrix decoder.
/// </summary>
/// <remarks>
/// Only Error Correction Level M (ECC-M) and UTF-8 Byte mode (<c>0100</c>) across versions 1..25 are implemented.
/// Decoding expects clean, uncorrupted matrices and does not perform Reed-Solomon error correction.
/// </remarks>
public static class QrCodeMatrix
{
    public const int MinVersion = 1;
    public const int MaxVersion = 25;
    public const int QuietZoneModules = 4;

    private const int ByteModeIndicator = 0b0100;
    private const int FormatInfoEccMBits = 0;
    private const int FormatInfoMaskXor = 0x5412;
    private const int FormatBchGenerator = 0x537;
    private const int VersionBchGenerator = 0x1F25;
    private const int ReedSolomonPrimitivePoly = 0x11D;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Index 0 unused (-1); indices 1..25 correspond to QR versions 1..25 at ECC level M.
    private static readonly int[] EccPerBlockM =
    [
        -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28
    ];

    private static readonly int[] NumBlocksM =
    [
        -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21
    ];

    /// <summary>
    /// Returns the maximum UTF-8 byte-mode payload capacity at ECC level M for <paramref name="version"/>.
    /// </summary>
    public static int MaxByteCapacity(int version)
    {
        if (version < MinVersion || version > MaxVersion)
        {
            throw new ArgumentOutOfRangeException(
                nameof(version),
                version,
                $"QR version must be between {MinVersion} and {MaxVersion}.");
        }

        int dataCodewords = DataCodewordsForVersion(version);
        int countIndicatorBits = CountIndicatorBits(version);
        return (dataCodewords * 8 - 4 - countIndicatorBits) / 8;
    }

    /// <summary>
    /// Encodes <paramref name="text"/> as UTF-8 bytes into the smallest ECC-M QR matrix (versions 1..25).
    /// </summary>
    /// <remarks>
    /// Only ECC level M and byte mode (<c>0100</c>) are supported.
    /// </remarks>
    /// <exception cref="QrTransferException">
    /// Thrown with <c>ERR_QR_EMPTY</c> if <paramref name="text"/> is null or empty, or
    /// <c>ERR_QR_TOO_LARGE</c> if its UTF-8 encoding exceeds <see cref="MaxByteCapacity"/> for <see cref="MaxVersion"/>.
    /// </exception>
    public static QrMatrix Encode(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new QrTransferException("ERR_QR_EMPTY", "QR input text cannot be null or empty.");
        }

        byte[] payloadBytes = Encoding.UTF8.GetBytes(text);
        int maxCapacity = MaxByteCapacity(MaxVersion);
        if (payloadBytes.Length > maxCapacity)
        {
            throw new QrTransferException(
                "ERR_QR_TOO_LARGE",
                $"UTF-8 byte length ({payloadBytes.Length}) exceeds maximum ECC-M byte capacity ({maxCapacity}) for version {MaxVersion}.");
        }

        int version = SelectVersion(payloadBytes.Length);
        int size = SymbolSize(version);
        byte[] dataCodewords = BuildDataCodewords(version, payloadBytes);
        byte[] allCodewords = AppendEccAndInterleave(version, dataCodewords);

        bool[,] isFunction = new bool[size, size];
        bool[,] baseInner = new bool[size, size];
        DrawFunctionPatterns(version, size, isFunction, baseInner);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,] bestInner = baseInner;

        for (int mask = 0; mask < 8; mask++)
        {
            bool[,] candidate = (bool[,])baseInner.Clone();
            PlaceCodewords(size, isFunction, candidate, allCodewords, mask);
            DrawFormatBits(size, candidate, mask);

            int penalty = ComputePenaltyScore(size, candidate);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestInner = candidate;
            }
        }

        _ = bestMask;
        bool[,] withQuietZone = AddQuietZone(size, bestInner);
        return new QrMatrix
        {
            Version = version,
            ModuleCount = size,
            QuietZone = QuietZoneModules,
            Modules = withQuietZone
        };
    }

    /// <summary>
    /// Decodes a clean <see cref="QrMatrix"/> encoded in ECC-M byte mode.
    /// </summary>
    /// <remarks>
    /// Does not perform Reed-Solomon error correction; corrupted modules will fail validation or decoding.
    /// </remarks>
    public static QrDecodeResult Decode(QrMatrix matrix)
    {
        if (matrix is null || matrix.Modules is null)
        {
            return QrDecodeResult.Fail("ERR_INVALID_MATRIX", "QR matrix cannot be null.");
        }

        if (matrix.QuietZone != QuietZoneModules ||
            matrix.Version < MinVersion ||
            matrix.Version > MaxVersion ||
            matrix.ModuleCount != SymbolSize(matrix.Version))
        {
            return QrDecodeResult.Fail("ERR_INVALID_MATRIX", "QR matrix metadata is invalid.");
        }

        int expectedOuter = matrix.ModuleCount + QuietZoneModules * 2;
        if (matrix.Modules.GetLength(0) != expectedOuter || matrix.Modules.GetLength(1) != expectedOuter)
        {
            return QrDecodeResult.Fail("ERR_INVALID_MATRIX", "QR module dimensions do not match ModuleCount and QuietZone.");
        }

        QrDecodeResult result = Decode(matrix.Modules);
        return result;
    }

    /// <summary>
    /// Decodes a clean boolean module grid (including a 4-module quiet zone on each side) encoded in ECC-M byte mode.
    /// </summary>
    /// <remarks>
    /// Infers the inner symbol by trimming fully-light borders and requires exactly 4 quiet modules on every side.
    /// Does not perform Reed-Solomon error correction; corrupted modules will fail validation or decoding.
    /// </remarks>
    public static QrDecodeResult Decode(bool[,] modulesWithQuietZone)
    {
        if (!TryExtractInnerMatrix(modulesWithQuietZone, out int version, out int size, out bool[,] inner))
        {
            return QrDecodeResult.Fail(
                "ERR_INVALID_MATRIX",
                "Matrix must be square with a valid inner symbol (21..117, 1 mod 4) surrounded by exactly 4 light quiet-zone modules on every side.");
        }

        if (!TryReadAndValidateFormatMask(size, inner, out int mask))
        {
            return QrDecodeResult.Fail(
                "ERR_INVALID_FORMAT",
                "Format information is invalid, unsupported (requires ECC-M), or disagrees between copies.");
        }

        if (version >= 7 && !ValidateVersionInfo(version, size, inner))
        {
            return QrDecodeResult.Fail(
                "ERR_INVALID_VERSION",
                "Version information failed BCH validation or does not match inferred symbol size.");
        }

        bool[,] isFunction = new bool[size, size];
        bool[,] dummy = new bool[size, size];
        DrawFunctionPatterns(version, size, isFunction, dummy);

        int totalCodewords = TotalCodewords(version);
        byte[] interleaved = ReadCodewords(size, isFunction, inner, mask, totalCodewords);
        byte[] dataStream = DeinterleaveDataCodewords(version, interleaved);

        return ParseByteModePayload(version, dataStream);
    }

    private static int SymbolSize(int version) => 21 + 4 * (version - 1);

    private static int CountIndicatorBits(int version) => version <= 9 ? 8 : 16;

    private static int TotalCodewords(int version)
    {
        int raw = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            int n = version / 7 + 2;
            raw -= (25 * n - 10) * n - 55;
            if (version >= 7)
            {
                raw -= 36;
            }
        }

        return raw / 8;
    }

    private static int DataCodewordsForVersion(int version) =>
        TotalCodewords(version) - EccPerBlockM[version] * NumBlocksM[version];

    private static int SelectVersion(int byteLength)
    {
        for (int v = MinVersion; v <= MaxVersion; v++)
        {
            if (MaxByteCapacity(v) >= byteLength)
            {
                return v;
            }
        }

        throw new QrTransferException("ERR_QR_TOO_LARGE", "Payload exceeds maximum supported QR version.");
    }

    private static byte[] BuildDataCodewords(int version, byte[] payloadBytes)
    {
        int dataCodewords = DataCodewordsForVersion(version);
        int capacityBits = dataCodewords * 8;
        var bits = new List<bool>(capacityBits);

        AppendBits(bits, ByteModeIndicator, 4);
        AppendBits(bits, payloadBytes.Length, CountIndicatorBits(version));
        foreach (byte b in payloadBytes)
        {
            AppendBits(bits, b, 8);
        }

        int terminatorBits = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminatorBits);

        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }

        byte[] result = new byte[dataCodewords];
        int byteIndex = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte value = 0;
            for (int b = 0; b < 8; b++)
            {
                if (bits[i + b])
                {
                    value |= (byte)(1 << (7 - b));
                }
            }

            result[byteIndex++] = value;
        }

        bool useEc = true;
        while (byteIndex < dataCodewords)
        {
            result[byteIndex++] = useEc ? (byte)0xEC : (byte)0x11;
            useEc = !useEc;
        }

        return result;
    }

    private static void AppendBits(List<bool> target, int value, int bitCount)
    {
        for (int i = bitCount - 1; i >= 0; i--)
        {
            target.Add(((value >> i) & 1) != 0);
        }
    }

    private static byte[] AppendEccAndInterleave(int version, byte[] dataCodewords)
    {
        int total = TotalCodewords(version);
        int eccPerBlock = EccPerBlockM[version];
        int numBlocks = NumBlocksM[version];
        int shortDataLen = dataCodewords.Length / numBlocks;
        int numShortBlocks = numBlocks - (dataCodewords.Length % numBlocks);

        byte[] divisor = ComputeReedSolomonDivisor(eccPerBlock);
        byte[][] dataBlocks = new byte[numBlocks][];
        byte[][] eccBlocks = new byte[numBlocks][];

        int offset = 0;
        for (int b = 0; b < numBlocks; b++)
        {
            int len = b < numShortBlocks ? shortDataLen : shortDataLen + 1;
            byte[] block = new byte[len];
            Array.Copy(dataCodewords, offset, block, 0, len);
            offset += len;

            dataBlocks[b] = block;
            eccBlocks[b] = ComputeReedSolomonRemainder(block, divisor);
        }

        byte[] interleaved = new byte[total];
        int outIndex = 0;
        int maxDataLen = numShortBlocks < numBlocks ? shortDataLen + 1 : shortDataLen;

        for (int i = 0; i < maxDataLen; i++)
        {
            for (int b = 0; b < numBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                {
                    interleaved[outIndex++] = dataBlocks[b][i];
                }
            }
        }

        for (int i = 0; i < eccPerBlock; i++)
        {
            for (int b = 0; b < numBlocks; b++)
            {
                interleaved[outIndex++] = eccBlocks[b][i];
            }
        }

        return interleaved;
    }

    private static byte[] ComputeReedSolomonDivisor(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;

        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                result[j] = ReedSolomonMultiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = ReedSolomonMultiply(root, 0x02);
        }

        return result;
    }

    private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        byte[] remainder = new byte[divisor.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ remainder[0]);
            Array.Copy(remainder, 1, remainder, 0, remainder.Length - 1);
            remainder[^1] = 0;

            for (int i = 0; i < divisor.Length; i++)
            {
                remainder[i] ^= ReedSolomonMultiply(divisor[i], factor);
            }
        }

        return remainder;
    }

    private static byte ReedSolomonMultiply(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * ReedSolomonPrimitivePoly);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static void DrawFunctionPatterns(int version, int size, bool[,] isFunction, bool[,] modules)
    {
        // Three 7x7 finder patterns with 1-module light separators.
        DrawFinderWithSeparator(size, isFunction, modules, 3, 3);
        DrawFinderWithSeparator(size, isFunction, modules, 3, size - 4);
        DrawFinderWithSeparator(size, isFunction, modules, size - 4, 3);

        // Timing patterns along row 6 and column 6.
        for (int i = 8; i <= size - 9; i++)
        {
            bool dark = i % 2 == 0;
            SetFunctionModule(isFunction, modules, 6, i, dark);
            SetFunctionModule(isFunction, modules, i, 6, dark);
        }

        // Alignment patterns (versions 2+).
        int[] alignPositions = GetAlignmentPatternPositions(version, size);
        int n = alignPositions.Length;
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                bool isFinderCorner =
                    (i == 0 && j == 0) ||
                    (i == 0 && j == n - 1) ||
                    (i == n - 1 && j == 0);
                if (isFinderCorner)
                {
                    continue;
                }

                DrawAlignmentPattern(isFunction, modules, alignPositions[i], alignPositions[j]);
            }
        }

        // Reserve format-info regions (populated per mask).
        ReserveFormatRegions(size, isFunction);

        // Fixed dark module.
        SetFunctionModule(isFunction, modules, size - 8, 8, true);

        // Version info blocks for versions 7..25.
        if (version >= 7)
        {
            int versionBits = ComputeVersionBits(version);
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((versionBits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                SetFunctionModule(isFunction, modules, a, b, dark);
                SetFunctionModule(isFunction, modules, b, a, dark);
            }
        }
    }

    private static void DrawFinderWithSeparator(int size, bool[,] isFunction, bool[,] modules, int centerRow, int centerCol)
    {
        for (int dr = -4; dr <= 4; dr++)
        {
            int r = centerRow + dr;
            if (r < 0 || r >= size)
            {
                continue;
            }

            for (int dc = -4; dc <= 4; dc++)
            {
                int c = centerCol + dc;
                if (c < 0 || c >= size)
                {
                    continue;
                }

                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                bool dark = dist != 2 && dist != 4;
                SetFunctionModule(isFunction, modules, r, c, dark);
            }
        }
    }

    private static void DrawAlignmentPattern(bool[,] isFunction, bool[,] modules, int centerRow, int centerCol)
    {
        for (int dr = -2; dr <= 2; dr++)
        {
            for (int dc = -2; dc <= 2; dc++)
            {
                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                bool dark = dist != 1;
                SetFunctionModule(isFunction, modules, centerRow + dr, centerCol + dc, dark);
            }
        }
    }

    private static int[] GetAlignmentPatternPositions(int version, int size)
    {
        if (version == 1)
        {
            return [];
        }

        int n = version / 7 + 2;
        int step = (version * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
        int[] positions = new int[n];
        positions[0] = 6;
        for (int i = n - 1, pos = size - 7; i >= 1; i--, pos -= step)
        {
            positions[i] = pos;
        }

        return positions;
    }

    private static void ReserveFormatRegions(int size, bool[,] isFunction)
    {
        for (int i = 0; i <= 5; i++)
        {
            isFunction[8, i] = true;
            isFunction[i, 8] = true;
        }

        isFunction[8, 7] = true;
        isFunction[8, 8] = true;
        isFunction[7, 8] = true;

        for (int i = 0; i <= 7; i++)
        {
            isFunction[8, size - 1 - i] = true;
        }

        for (int i = 8; i <= 14; i++)
        {
            isFunction[size - 15 + i, 8] = true;
        }
    }

    private static void SetFunctionModule(bool[,] isFunction, bool[,] modules, int row, int col, bool dark)
    {
        isFunction[row, col] = true;
        modules[row, col] = dark;
    }

    private static int ComputeFormatBits(int mask)
    {
        int data = (FormatInfoEccMBits << 3) | mask;
        int rem = ComputeBchRemainder(data, 10, 9, FormatBchGenerator);
        return ((data << 10) | rem) ^ FormatInfoMaskXor;
    }

    private static int ComputeVersionBits(int version)
    {
        int rem = ComputeBchRemainder(version, 12, 11, VersionBchGenerator);
        return (version << 12) | rem;
    }

    private static int ComputeBchRemainder(int data, int degree, int topBitShift, int generatorPoly)
    {
        int rem = data;
        for (int i = 0; i < degree; i++)
        {
            rem = (rem << 1) ^ ((rem >> topBitShift) * generatorPoly);
        }

        return rem;
    }

    private static void DrawFormatBits(int size, bool[,] modules, int mask)
    {
        int bits = ComputeFormatBits(mask);

        // Copy A (ISO 18004 / Nayuki, indexed as [row, col])
        for (int i = 0; i <= 5; i++)
        {
            modules[i, 8] = GetBit(bits, i);
        }

        modules[7, 8] = GetBit(bits, 6);
        modules[8, 8] = GetBit(bits, 7);
        modules[8, 7] = GetBit(bits, 8);
        for (int i = 9; i <= 14; i++)
        {
            modules[8, 14 - i] = GetBit(bits, i);
        }

        // Copy B (ISO 18004 / Nayuki, indexed as [row, col])
        for (int i = 0; i <= 7; i++)
        {
            modules[8, size - 1 - i] = GetBit(bits, i);
        }

        for (int i = 8; i <= 14; i++)
        {
            modules[size - 15 + i, 8] = GetBit(bits, i);
        }

        // Fixed dark module at (size - 8, 8).
        modules[size - 8, 8] = true;
    }

    private static bool GetBit(int value, int bitIndex) => ((value >> bitIndex) & 1) != 0;

    private static void PlaceCodewords(int size, bool[,] isFunction, bool[,] modules, byte[] codewords, int mask)
    {
        int totalBits = codewords.Length * 8;
        int bitIndex = 0;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;

                    if (!isFunction[y, x] && bitIndex < totalBits)
                    {
                        bool dark = ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        if (EvaluateMask(mask, x, y))
                        {
                            dark = !dark;
                        }

                        modules[y, x] = dark;
                        bitIndex++;
                    }
                }
            }
        }
    }

    private static byte[] ReadCodewords(int size, bool[,] isFunction, bool[,] modules, int mask, int totalCodewords)
    {
        byte[] codewords = new byte[totalCodewords];
        int totalBits = totalCodewords * 8;
        int bitIndex = 0;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;

                    if (!isFunction[y, x] && bitIndex < totalBits)
                    {
                        bool dark = modules[y, x];
                        if (EvaluateMask(mask, x, y))
                        {
                            dark = !dark;
                        }

                        if (dark)
                        {
                            codewords[bitIndex >> 3] |= (byte)(1 << (7 - (bitIndex & 7)));
                        }

                        bitIndex++;
                    }
                }
            }
        }

        return codewords;
    }

    private static bool EvaluateMask(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (y / 2 + x / 3) % 2 == 0,
        5 => (x * y) % 2 + (x * y) % 3 == 0,
        6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
        7 => ((x + y) % 2 + (x * y) % 3) % 2 == 0,
        _ => throw new ArgumentOutOfRangeException(nameof(mask))
    };

    private static int ComputePenaltyScore(int size, bool[,] modules)
    {
        int penalty = 0;

        // N1 (runs >= 5) and N3 (finder-like 1:1:3:1:1 with 4-light margin) for rows and columns.
        for (int i = 0; i < size; i++)
        {
            penalty += ComputeLinePenaltyN1AndN3(size, modules, i, isRow: true);
            penalty += ComputeLinePenaltyN1AndN3(size, modules, i, isRow: false);
        }

        // N2 (2x2 same-color blocks) and dark count for N4.
        int n2Count = 0;
        int darkCount = 0;
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                bool color = modules[r, c];
                if (color)
                {
                    darkCount++;
                }

                if (r + 1 < size &&
                    c + 1 < size &&
                    modules[r, c + 1] == color &&
                    modules[r + 1, c] == color &&
                    modules[r + 1, c + 1] == color)
                {
                    n2Count++;
                }
            }
        }

        penalty += n2Count * 3;

        // N4 (dark-ratio deviation from 50% in 5% steps, weighted by 10).
        int totalModules = size * size;
        int k = Math.Abs(darkCount * 20 - totalModules * 10) / totalModules;
        penalty += k * 10;

        return penalty;
    }

    private static int ComputeLinePenaltyN1AndN3(int size, bool[,] modules, int fixedIndex, bool isRow)
    {
        int penalty = 0;
        int runLength = 0;
        bool currentColor = false;
        int[] runHistory = new int[7];

        for (int k = 0; k < size; k++)
        {
            bool color = isRow ? modules[fixedIndex, k] : modules[k, fixedIndex];
            if (k == 0)
            {
                currentColor = color;
                runLength = 1;
                if (color)
                {
                    // Leading quiet-zone margin is light before the first dark module.
                    PushRunHistory(runHistory, size);
                }
            }
            else if (color == currentColor)
            {
                runLength++;
                if (runLength == 5)
                {
                    penalty += 3;
                }
                else if (runLength > 5)
                {
                    penalty += 1;
                }
            }
            else
            {
                PushRunHistory(runHistory, runLength);
                if (!color)
                {
                    penalty += CountFinderPatternsInHistory(runHistory) * 40;
                }

                currentColor = color;
                runLength = 1;
            }
        }

        if (currentColor)
        {
            PushRunHistory(runHistory, runLength);
            PushRunHistory(runHistory, size);
            penalty += CountFinderPatternsInHistory(runHistory) * 40;
        }
        else
        {
            PushRunHistory(runHistory, runLength + size);
            penalty += CountFinderPatternsInHistory(runHistory) * 40;
        }

        return penalty;
    }

    private static void PushRunHistory(int[] history, int runLength)
    {
        if (history[0] == 0)
        {
            history[0] = runLength;
            return;
        }

        for (int i = history.Length - 1; i >= 1; i--)
        {
            history[i] = history[i - 1];
        }

        history[0] = runLength;
    }

    private static int CountFinderPatternsInHistory(int[] history)
    {
        // history[0] is trailing light run, history[1..5] is dark:light:dark:light:dark, history[6] is leading light run.
        int n = history[1];
        if (n <= 0 ||
            history[2] != n ||
            history[3] != n * 3 ||
            history[4] != n ||
            history[5] != n)
        {
            return 0;
        }

        int count = 0;
        if (history[0] >= n * 4)
        {
            count++;
        }

        if (history[6] >= n * 4)
        {
            count++;
        }

        return count;
    }

    private static bool[,] AddQuietZone(int size, bool[,] inner)
    {
        int outerSize = size + QuietZoneModules * 2;
        bool[,] result = new bool[outerSize, outerSize];

        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                result[r + QuietZoneModules, c + QuietZoneModules] = inner[r, c];
            }
        }

        return result;
    }

    private static bool TryExtractInnerMatrix(
        bool[,] modulesWithQuietZone,
        out int version,
        out int size,
        out bool[,] inner)
    {
        version = 0;
        size = 0;
        inner = new bool[0, 0];

        if (modulesWithQuietZone is null)
        {
            return false;
        }

        int totalRows = modulesWithQuietZone.GetLength(0);
        int totalCols = modulesWithQuietZone.GetLength(1);
        if (totalRows != totalCols)
        {
            return false;
        }

        int minRow = int.MaxValue;
        int maxRow = -1;
        int minCol = int.MaxValue;
        int maxCol = -1;

        for (int r = 0; r < totalRows; r++)
        {
            for (int c = 0; c < totalCols; c++)
            {
                if (modulesWithQuietZone[r, c])
                {
                    if (r < minRow) minRow = r;
                    if (r > maxRow) maxRow = r;
                    if (c < minCol) minCol = c;
                    if (c > maxCol) maxCol = c;
                }
            }
        }

        if (maxRow < 0)
        {
            return false;
        }

        int topQuiet = minRow;
        int leftQuiet = minCol;
        int bottomQuiet = totalRows - 1 - maxRow;
        int rightQuiet = totalCols - 1 - maxCol;

        if (topQuiet != QuietZoneModules ||
            leftQuiet != QuietZoneModules ||
            bottomQuiet != QuietZoneModules ||
            rightQuiet != QuietZoneModules)
        {
            return false;
        }

        int innerRows = maxRow - minRow + 1;
        int innerCols = maxCol - minCol + 1;
        if (innerRows != innerCols ||
            innerRows < 21 ||
            innerRows > 117 ||
            (innerRows - 21) % 4 != 0)
        {
            return false;
        }

        version = (innerRows - 21) / 4 + 1;
        if (version < MinVersion || version > MaxVersion)
        {
            return false;
        }

        size = innerRows;
        inner = new bool[size, size];
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                inner[r, c] = modulesWithQuietZone[minRow + r, minCol + c];
            }
        }

        return true;
    }

    private static bool TryReadAndValidateFormatMask(int size, bool[,] inner, out int mask)
    {
        mask = -1;

        int bitsB = 0;
        for (int i = 0; i <= 7; i++)
        {
            if (inner[8, size - 1 - i])
            {
                bitsB |= 1 << i;
            }
        }

        for (int i = 8; i <= 14; i++)
        {
            if (inner[size - 15 + i, 8])
            {
                bitsB |= 1 << i;
            }
        }

        if (!TryParseFormatBits(bitsB, out int maskB))
        {
            return false;
        }

        int bitsA = 0;
        for (int i = 0; i <= 5; i++)
        {
            if (inner[i, 8])
            {
                bitsA |= 1 << i;
            }
        }

        if (inner[7, 8]) bitsA |= 1 << 6;
        if (inner[8, 8]) bitsA |= 1 << 7;
        if (inner[8, 7]) bitsA |= 1 << 8;

        for (int i = 9; i <= 14; i++)
        {
            if (inner[8, 14 - i])
            {
                bitsA |= 1 << i;
            }
        }

        if (!TryParseFormatBits(bitsA, out int maskA) || maskA != maskB)
        {
            return false;
        }

        mask = maskB;
        return true;
    }

    private static bool TryParseFormatBits(int rawBits, out int mask)
    {
        mask = -1;
        int unmasked = rawBits ^ FormatInfoMaskXor;
        int data = (unmasked >> 10) & 0x1F;
        int actualRemainder = unmasked & 0x3FF;

        int expectedRemainder = ComputeBchRemainder(data, 10, 9, FormatBchGenerator);
        if (expectedRemainder != actualRemainder)
        {
            return false;
        }

        int eccLevelBits = (data >> 3) & 0x3;
        if (eccLevelBits != FormatInfoEccMBits)
        {
            return false;
        }

        mask = data & 0x7;
        return true;
    }

    private static bool ValidateVersionInfo(int expectedVersion, int size, bool[,] inner)
    {
        int bits1 = 0;
        int bits2 = 0;

        for (int i = 0; i < 18; i++)
        {
            int a = size - 11 + (i % 3);
            int b = i / 3;

            if (inner[a, b])
            {
                bits1 |= 1 << i;
            }

            if (inner[b, a])
            {
                bits2 |= 1 << i;
            }
        }

        return TryParseVersionBits(bits1, out int v1) &&
               TryParseVersionBits(bits2, out int v2) &&
               v1 == expectedVersion &&
               v2 == expectedVersion;
    }

    private static bool TryParseVersionBits(int rawBits, out int version)
    {
        version = (rawBits >> 12) & 0x3F;
        int actualRemainder = rawBits & 0xFFF;
        int expectedRemainder = ComputeBchRemainder(version, 12, 11, VersionBchGenerator);
        return expectedRemainder == actualRemainder && version >= 7 && version <= MaxVersion;
    }

    private static byte[] DeinterleaveDataCodewords(int version, byte[] interleaved)
    {
        int dataCodewords = DataCodewordsForVersion(version);
        int numBlocks = NumBlocksM[version];
        int shortDataLen = dataCodewords / numBlocks;
        int numShortBlocks = numBlocks - (dataCodewords % numBlocks);

        byte[][] blocks = new byte[numBlocks][];
        for (int b = 0; b < numBlocks; b++)
        {
            int len = b < numShortBlocks ? shortDataLen : shortDataLen + 1;
            blocks[b] = new byte[len];
        }

        int maxDataLen = numShortBlocks < numBlocks ? shortDataLen + 1 : shortDataLen;
        int codewordIndex = 0;
        for (int i = 0; i < maxDataLen; i++)
        {
            for (int b = 0; b < numBlocks; b++)
            {
                if (i < blocks[b].Length)
                {
                    blocks[b][i] = interleaved[codewordIndex++];
                }
            }
        }

        byte[] result = new byte[dataCodewords];
        int offset = 0;
        for (int b = 0; b < numBlocks; b++)
        {
            Array.Copy(blocks[b], 0, result, offset, blocks[b].Length);
            offset += blocks[b].Length;
        }

        return result;
    }

    private static QrDecodeResult ParseByteModePayload(int version, byte[] dataBytes)
    {
        int bitPos = 0;
        int mode = ReadBits(dataBytes, ref bitPos, 4);
        if (mode != ByteModeIndicator)
        {
            return QrDecodeResult.Fail(
                "ERR_UNSUPPORTED_MODE",
                $"Unsupported QR data mode ({mode}); only byte mode (4) is supported.");
        }

        int countBits = CountIndicatorBits(version);
        int byteLength = ReadBits(dataBytes, ref bitPos, countBits);
        int maxCapacity = MaxByteCapacity(version);
        if (byteLength < 0 || byteLength > maxCapacity || bitPos + byteLength * 8 > dataBytes.Length * 8)
        {
            return QrDecodeResult.Fail(
                "ERR_INVALID_LENGTH",
                $"Decoded byte length ({byteLength}) exceeds capacity ({maxCapacity}) or available data.");
        }

        byte[] payload = new byte[byteLength];
        for (int i = 0; i < byteLength; i++)
        {
            payload[i] = (byte)ReadBits(dataBytes, ref bitPos, 8);
        }

        try
        {
            string text = StrictUtf8.GetString(payload);
            return QrDecodeResult.Ok(text);
        }
        catch (DecoderFallbackException ex)
        {
            return QrDecodeResult.Fail("ERR_INVALID_UTF8", $"Decoded byte stream is not valid UTF-8: {ex.Message}");
        }
    }

    private static int ReadBits(byte[] data, ref int bitPos, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
        {
            int byteIndex = bitPos >> 3;
            int bitOffset = 7 - (bitPos & 7);
            int bit = (data[byteIndex] >> bitOffset) & 1;
            value = (value << 1) | bit;
            bitPos++;
        }

        return value;
    }
}
