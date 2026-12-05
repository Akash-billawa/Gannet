using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.QrTransfer;

/// <summary>
/// Versioned protocol for encoding, validating, and reconstructing multi-QR download transfer envelopes.
/// </summary>
public static class QrTransferProtocol
{
    private const int MinPbkdf2Iterations = 10_000;
    private const int MaxPbkdf2Iterations = 600_000;
    private const int MaxPassphraseChars = 1024;
    private const int TransferIdBytes = 16;
    private const int SaltSizeBytes = 16;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int KeySizeBytes = 32;

    private static readonly string[] ExpectedKeys =
    [
        "t", "v", "id", "i", "n", "sha", "len", "cmp", "cry", "iter", "p"
    ];

    private static readonly HashSet<string> ExpectedKeySet = new(ExpectedKeys, StringComparer.Ordinal);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Validates, optionally compresses and encrypts, and splits a JSON payload into ordered QR envelope strings.
    /// </summary>
    public static QrTransferBuildResult Build(string payloadJson, QrTransferOptions? options = null)
    {
        if (string.IsNullOrEmpty(payloadJson))
        {
            throw new QrTransferException("ERR_EMPTY_PAYLOAD", "Payload JSON cannot be null or empty.");
        }

        options ??= QrTransferOptions.Default;
        ValidateOptions(options);

        byte[] plaintextBytes = Encoding.UTF8.GetBytes(payloadJson);
        if (plaintextBytes.Length > QrTransferConstants.MaxPayloadBytes)
        {
            throw new QrTransferException(
                "ERR_PAYLOAD_TOO_LARGE",
                $"Payload UTF-8 length ({plaintextBytes.Length}) exceeds maximum {QrTransferConstants.MaxPayloadBytes} bytes.");
        }

        try
        {
            using JsonDocument _ = JsonDocument.Parse(payloadJson);
        }
        catch (JsonException ex)
        {
            throw new QrTransferException("ERR_INVALID_JSON", $"Payload is not valid JSON: {ex.Message}");
        }

        int plaintextLength = plaintextBytes.Length;
        string payloadSha256 = Convert.ToHexString(SHA256.HashData(plaintextBytes)).ToLowerInvariant();

        byte[] workingBytes = plaintextBytes;
        string compression = QrTransferConstants.CompressionNone;
        bool compressed = false;

        if (options.UseGzip)
        {
            byte[] gzipped = CompressGzip(plaintextBytes);
            if (gzipped.Length < plaintextBytes.Length - (plaintextBytes.Length / 10))
            {
                workingBytes = gzipped;
                compression = QrTransferConstants.CompressionGzip;
                compressed = true;
            }
        }

        string cipher = QrTransferConstants.CipherNone;
        bool encrypted = false;

        if (!string.IsNullOrEmpty(options.Passphrase))
        {
            workingBytes = EncryptAesGcm(workingBytes, options.Passphrase, options.Pbkdf2Iterations);
            cipher = QrTransferConstants.CipherAesGcm;
            encrypted = true;
        }

        int chunkSize = options.TargetPayloadBytesPerPart;
        int partCount = (workingBytes.Length + chunkSize - 1) / chunkSize;
        if (partCount > QrTransferConstants.MaxPartCount)
        {
            throw new QrTransferException(
                "ERR_TOO_MANY_PARTS",
                $"Part count ({partCount}) exceeds maximum {QrTransferConstants.MaxPartCount}.");
        }

        string transferId = Convert.ToHexString(RandomNumberGenerator.GetBytes(TransferIdBytes)).ToLowerInvariant();
        var envelopes = new List<string>(partCount);

        for (int partIndex = 0; partIndex < partCount; partIndex++)
        {
            int offset = partIndex * chunkSize;
            int length = Math.Min(chunkSize, workingBytes.Length - offset);
            byte[] chunk = workingBytes.AsSpan(offset, length).ToArray();

            var envelope = new QrTransferEnvelope
            {
                Type = QrTransferConstants.TypeTag,
                Version = QrTransferConstants.Version,
                TransferId = transferId,
                PartIndex = partIndex,
                PartCount = partCount,
                PayloadSha256 = payloadSha256,
                PlaintextLength = plaintextLength,
                Compression = compression,
                Cipher = cipher,
                Pbkdf2Iterations = options.Pbkdf2Iterations,
                PayloadPart = Base64UrlEncode(chunk)
            };

            string envelopeJson = Serialize(envelope);
            if (envelopeJson.Length > QrTransferConstants.MaxEnvelopeChars)
            {
                throw new QrTransferException(
                    "ERR_ENVELOPE_TOO_LARGE",
                    $"Serialized envelope length ({envelopeJson.Length}) exceeds maximum {QrTransferConstants.MaxEnvelopeChars} characters.");
            }

            envelopes.Add(envelopeJson);
        }

        return new QrTransferBuildResult
        {
            TransferId = transferId,
            PayloadSha256 = payloadSha256,
            PartCount = partCount,
            PlaintextLength = plaintextLength,
            Compressed = compressed,
            Encrypted = encrypted,
            Envelopes = envelopes
        };
    }

    /// <summary>
    /// Strictly parses and validates a single QR envelope JSON string without throwing on bad input.
    /// </summary>
    public static QrTransferParseResult Parse(string envelopeJson)
    {
        if (string.IsNullOrEmpty(envelopeJson))
        {
            return QrTransferParseResult.Fail("ERR_EMPTY_ENVELOPE", "Envelope JSON cannot be null or empty.");
        }

        if (envelopeJson.Length > QrTransferConstants.MaxEnvelopeChars)
        {
            return QrTransferParseResult.Fail(
                "ERR_ENVELOPE_TOO_LARGE",
                $"Envelope length exceeds maximum {QrTransferConstants.MaxEnvelopeChars} characters.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(envelopeJson, new JsonDocumentOptions
            {
                MaxDepth = 8,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException)
        {
            return QrTransferParseResult.Fail("ERR_INVALID_JSON", "Envelope is not valid JSON.");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return QrTransferParseResult.Fail("ERR_INVALID_SCHEMA", "Envelope root must be a JSON object.");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var props = new Dictionary<string, JsonElement>(ExpectedKeys.Length, StringComparer.Ordinal);

            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (!seen.Add(prop.Name))
                {
                    return QrTransferParseResult.Fail("ERR_INVALID_SCHEMA", $"Duplicate key '{prop.Name}'.");
                }

                if (!ExpectedKeySet.Contains(prop.Name))
                {
                    return QrTransferParseResult.Fail("ERR_INVALID_SCHEMA", $"Unknown key '{prop.Name}'.");
                }

                props[prop.Name] = prop.Value;
            }

            if (seen.Count != ExpectedKeys.Length)
            {
                return QrTransferParseResult.Fail("ERR_INVALID_SCHEMA", "Envelope is missing required keys.");
            }

            if (props["t"].ValueKind != JsonValueKind.String ||
                !string.Equals(props["t"].GetString(), QrTransferConstants.TypeTag, StringComparison.Ordinal))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_TYPE", "Invalid envelope type tag.");
            }

            if (props["v"].ValueKind != JsonValueKind.Number ||
                !props["v"].TryGetInt32(out int version) ||
                version != QrTransferConstants.Version)
            {
                return QrTransferParseResult.Fail("ERR_UNSUPPORTED_VERSION", "Unsupported envelope version.");
            }

            string? transferId = props["id"].ValueKind == JsonValueKind.String ? props["id"].GetString() : null;
            if (!IsLowercaseHex(transferId, 32))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_TRANSFER_ID", "Transfer ID must be 32 lowercase hex characters.");
            }

            if (props["n"].ValueKind != JsonValueKind.Number ||
                !props["n"].TryGetInt32(out int partCount) ||
                partCount < 1 ||
                partCount > QrTransferConstants.MaxPartCount)
            {
                return QrTransferParseResult.Fail(
                    "ERR_INVALID_PART_COUNT",
                    $"Part count must be between 1 and {QrTransferConstants.MaxPartCount}.");
            }

            if (props["i"].ValueKind != JsonValueKind.Number ||
                !props["i"].TryGetInt32(out int partIndex) ||
                partIndex < 0 ||
                partIndex >= partCount)
            {
                return QrTransferParseResult.Fail(
                    "ERR_INVALID_PART_INDEX",
                    "Part index must be an integer between 0 and partCount - 1.");
            }

            string? payloadSha256 = props["sha"].ValueKind == JsonValueKind.String ? props["sha"].GetString() : null;
            if (!IsLowercaseHex(payloadSha256, 64))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_CHECKSUM", "Payload SHA-256 must be 64 lowercase hex characters.");
            }

            if (props["len"].ValueKind != JsonValueKind.Number ||
                !props["len"].TryGetInt32(out int plaintextLength) ||
                plaintextLength < 0 ||
                plaintextLength > QrTransferConstants.MaxPayloadBytes)
            {
                return QrTransferParseResult.Fail(
                    "ERR_INVALID_LENGTH",
                    $"Plaintext length must be between 0 and {QrTransferConstants.MaxPayloadBytes}.");
            }

            string? compression = props["cmp"].ValueKind == JsonValueKind.String ? props["cmp"].GetString() : null;
            if (!IsValidCompression(compression))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_COMPRESSION", "Unsupported compression algorithm.");
            }

            string? cipher = props["cry"].ValueKind == JsonValueKind.String ? props["cry"].GetString() : null;
            if (!IsValidCipher(cipher))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_CIPHER", "Unsupported cipher algorithm.");
            }

            if (props["iter"].ValueKind != JsonValueKind.Number ||
                !props["iter"].TryGetInt32(out int pbkdf2Iterations) ||
                pbkdf2Iterations is < MinPbkdf2Iterations or > MaxPbkdf2Iterations)
            {
                return QrTransferParseResult.Fail(
                    "ERR_INVALID_OPTIONS",
                    $"PBKDF2 iterations must be between {MinPbkdf2Iterations} and {MaxPbkdf2Iterations}.");
            }

            string? payloadPart = props["p"].ValueKind == JsonValueKind.String ? props["p"].GetString() : null;
            if (string.IsNullOrEmpty(payloadPart) ||
                payloadPart.Length > QrTransferConstants.MaxEnvelopeChars ||
                !TryBase64UrlDecode(payloadPart, out _))
            {
                return QrTransferParseResult.Fail("ERR_INVALID_PAYLOAD", "Payload part must be non-empty strict base64url.");
            }

            return QrTransferParseResult.Ok(new QrTransferEnvelope
            {
                Type = QrTransferConstants.TypeTag,
                Version = version,
                TransferId = transferId!,
                PartIndex = partIndex,
                PartCount = partCount,
                PayloadSha256 = payloadSha256!,
                PlaintextLength = plaintextLength,
                Compression = compression!,
                Cipher = cipher!,
                Pbkdf2Iterations = pbkdf2Iterations,
                PayloadPart = payloadPart
            });
        }
    }

    /// <summary>
    /// Serializes an envelope into compact JSON with canonical key ordering.
    /// </summary>
    public static string Serialize(QrTransferEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("t", envelope.Type);
            writer.WriteNumber("v", envelope.Version);
            writer.WriteString("id", envelope.TransferId);
            writer.WriteNumber("i", envelope.PartIndex);
            writer.WriteNumber("n", envelope.PartCount);
            writer.WriteString("sha", envelope.PayloadSha256);
            writer.WriteNumber("len", envelope.PlaintextLength);
            writer.WriteString("cmp", envelope.Compression);
            writer.WriteString("cry", envelope.Cipher);
            writer.WriteNumber("iter", envelope.Pbkdf2Iterations);
            writer.WriteString("p", envelope.PayloadPart);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Reconstructs, optionally decrypts and decompresses, and verifies the JSON payload from ordered envelope parts.
    /// </summary>
    public static QrTransferReconstructionResult Reconstruct(IReadOnlyList<QrTransferEnvelope> orderedParts, string? passphrase = null)
    {
        if (orderedParts is null || orderedParts.Count == 0)
        {
            return QrTransferReconstructionResult.Fail("ERR_NO_PARTS", "No envelope parts were provided.");
        }

        QrTransferEnvelope? first = orderedParts[0];
        if (first is null)
        {
            return QrTransferReconstructionResult.Fail("ERR_METADATA_MISMATCH", "Envelope part cannot be null.");
        }

        for (int i = 1; i < orderedParts.Count; i++)
        {
            QrTransferEnvelope? part = orderedParts[i];
            if (part is null || !HasMatchingMetadata(first, part))
            {
                return QrTransferReconstructionResult.Fail("ERR_METADATA_MISMATCH", "Envelope metadata does not match across parts.");
            }
        }

        if (!string.Equals(first.Type, QrTransferConstants.TypeTag, StringComparison.Ordinal))
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_TYPE", "Invalid envelope type tag.");
        }

        if (first.Version != QrTransferConstants.Version)
        {
            return QrTransferReconstructionResult.Fail("ERR_UNSUPPORTED_VERSION", "Unsupported envelope version.");
        }

        if (!IsLowercaseHex(first.TransferId, 32))
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_TRANSFER_ID", "Invalid transfer ID.");
        }

        if (first.PartCount is < 1 or > QrTransferConstants.MaxPartCount)
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_PART_COUNT", "Invalid part count.");
        }

        if (!IsLowercaseHex(first.PayloadSha256, 64))
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_CHECKSUM", "Invalid SHA-256 checksum format.");
        }

        if (first.PlaintextLength is < 0 or > QrTransferConstants.MaxPayloadBytes)
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_LENGTH", "Invalid plaintext length.");
        }

        if (!IsValidCompression(first.Compression))
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_COMPRESSION", "Unsupported compression algorithm.");
        }

        if (!IsValidCipher(first.Cipher))
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_CIPHER", "Unsupported cipher algorithm.");
        }

        if (first.Pbkdf2Iterations is < MinPbkdf2Iterations or > MaxPbkdf2Iterations)
        {
            return QrTransferReconstructionResult.Fail(
                "ERR_INVALID_OPTIONS",
                $"PBKDF2 iterations must be between {MinPbkdf2Iterations} and {MaxPbkdf2Iterations}.");
        }

        if (orderedParts.Count != first.PartCount)
        {
            return QrTransferReconstructionResult.Fail(
                "ERR_MISSING_PARTS",
                $"Expected {first.PartCount} parts but received {orderedParts.Count}.");
        }

        for (int i = 0; i < orderedParts.Count; i++)
        {
            if (orderedParts[i].PartIndex != i)
            {
                return QrTransferReconstructionResult.Fail(
                    "ERR_MISSING_PARTS",
                    $"Expected part index {i} but received {orderedParts[i].PartIndex}.");
            }
        }

        byte[] assembled;
        using (var ms = new MemoryStream())
        {
            foreach (QrTransferEnvelope part in orderedParts)
            {
                if (string.IsNullOrEmpty(part.PayloadPart) || !TryBase64UrlDecode(part.PayloadPart, out byte[] chunk))
                {
                    return QrTransferReconstructionResult.Fail("ERR_INVALID_PAYLOAD", "Failed to decode base64url payload part.");
                }

                ms.Write(chunk, 0, chunk.Length);
            }

            assembled = ms.ToArray();
        }

        byte[] workingBytes = assembled;

        if (string.Equals(first.Cipher, QrTransferConstants.CipherAesGcm, StringComparison.Ordinal))
        {
            if (string.IsNullOrEmpty(passphrase))
            {
                return QrTransferReconstructionResult.Fail("ERR_PASSPHRASE_REQUIRED", "Passphrase is required to decrypt payload.");
            }

            if (!TryDecryptAesGcm(workingBytes, passphrase, first.Pbkdf2Iterations, out byte[] decrypted))
            {
                return QrTransferReconstructionResult.Fail("ERR_DECRYPTION_FAILED", "Failed to decrypt payload.");
            }

            workingBytes = decrypted;
        }

        if (string.Equals(first.Compression, QrTransferConstants.CompressionGzip, StringComparison.Ordinal))
        {
            QrTransferReconstructionResult? decompressionError = TryDecompressGzipBounded(workingBytes, out byte[] decompressed);
            if (decompressionError is not null)
            {
                return decompressionError;
            }

            workingBytes = decompressed;
        }

        if (workingBytes.Length != first.PlaintextLength)
        {
            return QrTransferReconstructionResult.Fail(
                "ERR_LENGTH_MISMATCH",
                $"Reconstructed length ({workingBytes.Length}) does not match expected length ({first.PlaintextLength}).");
        }

        byte[] expectedHash = Convert.FromHexString(first.PayloadSha256);
        byte[] actualHash = SHA256.HashData(workingBytes);
        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            return QrTransferReconstructionResult.Fail("ERR_CHECKSUM_MISMATCH", "Payload SHA-256 verification failed.");
        }

        string payloadJson;
        try
        {
            payloadJson = StrictUtf8.GetString(workingBytes);
        }
        catch (DecoderFallbackException)
        {
            return QrTransferReconstructionResult.Fail("ERR_INVALID_UTF8", "Reconstructed payload is not valid UTF-8.");
        }

        return QrTransferReconstructionResult.Ok(payloadJson);
    }

    /// <summary>
    /// Encodes bytes using unpadded RFC 4648 base64url encoding.
    /// </summary>
    public static string Base64UrlEncode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (bytes.Length == 0)
        {
            return "";
        }

        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>
    /// Strictly decodes unpadded RFC 4648 base64url text.
    /// </summary>
    public static bool TryBase64UrlDecode(string? text, out byte[] bytes)
    {
        if (text is null)
        {
            bytes = Array.Empty<byte>();
            return false;
        }

        if (text.Length == 0)
        {
            bytes = Array.Empty<byte>();
            return true;
        }

        if (text.Length % 4 == 1)
        {
            bytes = Array.Empty<byte>();
            return false;
        }

        int padCount = (4 - (text.Length % 4)) % 4;
        char[] base64Chars = ArrayPool<char>.Shared.Rent(text.Length + padCount);
        try
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9'))
                {
                    base64Chars[i] = c;
                }
                else if (c == '-')
                {
                    base64Chars[i] = '+';
                }
                else if (c == '_')
                {
                    base64Chars[i] = '/';
                }
                else
                {
                    bytes = Array.Empty<byte>();
                    return false;
                }
            }

            for (int i = 0; i < padCount; i++)
            {
                base64Chars[text.Length + i] = '=';
            }

            int maxDecodedLength = ((text.Length + padCount) / 4) * 3;
            byte[] buffer = new byte[maxDecodedLength];
            if (!Convert.TryFromBase64Chars(base64Chars.AsSpan(0, text.Length + padCount), buffer, out int bytesWritten))
            {
                bytes = Array.Empty<byte>();
                return false;
            }

            bytes = bytesWritten == buffer.Length ? buffer : buffer.AsSpan(0, bytesWritten).ToArray();
            return true;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(base64Chars, clearArray: true);
        }
    }

    private static void ValidateOptions(QrTransferOptions options)
    {
        if (options.Pbkdf2Iterations is < MinPbkdf2Iterations or > MaxPbkdf2Iterations)
        {
            throw new QrTransferException(
                "ERR_INVALID_OPTIONS",
                $"PBKDF2 iterations must be between {MinPbkdf2Iterations} and {MaxPbkdf2Iterations}.");
        }

        if (options.TargetPayloadBytesPerPart is < 1 or > QrTransferConstants.MaxEnvelopeChars)
        {
            throw new QrTransferException(
                "ERR_INVALID_OPTIONS",
                $"Target payload bytes per part must be between 1 and {QrTransferConstants.MaxEnvelopeChars}.");
        }

        if (options.Passphrase is { Length: > MaxPassphraseChars })
        {
            throw new QrTransferException(
                "ERR_INVALID_OPTIONS",
                $"Passphrase length must not exceed {MaxPassphraseChars} characters.");
        }
    }

    private static byte[] CompressGzip(byte[] plaintext)
    {
        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(plaintext, 0, plaintext.Length);
        }

        return ms.ToArray();
    }

    private static byte[] EncryptAesGcm(byte[] plaintext, string passphrase, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] passphraseBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(
            passphraseBytes,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeySizeBytes);

        try
        {
            byte[] result = new byte[SaltSizeBytes + NonceSizeBytes + plaintext.Length + TagSizeBytes];
            salt.CopyTo(result, 0);
            nonce.CopyTo(result, SaltSizeBytes);

            Span<byte> ciphertext = result.AsSpan(SaltSizeBytes + NonceSizeBytes, plaintext.Length);
            Span<byte> tag = result.AsSpan(SaltSizeBytes + NonceSizeBytes + plaintext.Length, TagSizeBytes);

            using var aesGcm = new AesGcm(key, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintext, ciphertext, tag);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(passphraseBytes);
        }
    }

    private static bool TryDecryptAesGcm(byte[] blob, string passphrase, int iterations, out byte[] decrypted)
    {
        if (blob.Length < SaltSizeBytes + NonceSizeBytes + TagSizeBytes)
        {
            decrypted = Array.Empty<byte>();
            return false;
        }

        ReadOnlySpan<byte> span = blob;
        ReadOnlySpan<byte> salt = span.Slice(0, SaltSizeBytes);
        ReadOnlySpan<byte> nonce = span.Slice(SaltSizeBytes, NonceSizeBytes);
        int ciphertextLength = span.Length - SaltSizeBytes - NonceSizeBytes - TagSizeBytes;
        ReadOnlySpan<byte> ciphertext = span.Slice(SaltSizeBytes + NonceSizeBytes, ciphertextLength);
        ReadOnlySpan<byte> tag = span.Slice(SaltSizeBytes + NonceSizeBytes + ciphertextLength, TagSizeBytes);

        byte[] passphraseBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(
            passphraseBytes,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeySizeBytes);
        byte[] plaintext = new byte[ciphertextLength];

        try
        {
            using var aesGcm = new AesGcm(key, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);
            decrypted = plaintext;
            return true;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            decrypted = Array.Empty<byte>();
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(passphraseBytes);
        }
    }

    private static QrTransferReconstructionResult? TryDecompressGzipBounded(byte[] compressed, out byte[] decompressed)
    {
        try
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();

            byte[] buffer = new byte[4096];
            int totalRead = 0;
            int read;

            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalRead += read;
                if (totalRead > QrTransferConstants.MaxPayloadBytes)
                {
                    decompressed = Array.Empty<byte>();
                    return QrTransferReconstructionResult.Fail(
                        "ERR_DECOMPRESSION_LIMIT",
                        $"Decompressed payload exceeds maximum {QrTransferConstants.MaxPayloadBytes} bytes.");
                }

                output.Write(buffer, 0, read);
            }

            decompressed = output.ToArray();
            return null;
        }
        catch (InvalidDataException)
        {
            decompressed = Array.Empty<byte>();
            return QrTransferReconstructionResult.Fail("ERR_DECOMPRESSION_FAILED", "Failed to decompress gzip payload.");
        }
        catch (IOException)
        {
            decompressed = Array.Empty<byte>();
            return QrTransferReconstructionResult.Fail("ERR_DECOMPRESSION_FAILED", "Failed to decompress gzip payload.");
        }
    }

    private static bool HasMatchingMetadata(QrTransferEnvelope expected, QrTransferEnvelope actual) =>
        string.Equals(expected.Type, actual.Type, StringComparison.Ordinal) &&
        expected.Version == actual.Version &&
        string.Equals(expected.TransferId, actual.TransferId, StringComparison.Ordinal) &&
        expected.PartCount == actual.PartCount &&
        string.Equals(expected.PayloadSha256, actual.PayloadSha256, StringComparison.Ordinal) &&
        expected.PlaintextLength == actual.PlaintextLength &&
        string.Equals(expected.Compression, actual.Compression, StringComparison.Ordinal) &&
        string.Equals(expected.Cipher, actual.Cipher, StringComparison.Ordinal) &&
        expected.Pbkdf2Iterations == actual.Pbkdf2Iterations;

    private static bool IsLowercaseHex(string? value, int expectedLength)
    {
        if (value is null || value.Length != expectedLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidCompression(string? compression) =>
        string.Equals(compression, QrTransferConstants.CompressionNone, StringComparison.Ordinal) ||
        string.Equals(compression, QrTransferConstants.CompressionGzip, StringComparison.Ordinal);

    private static bool IsValidCipher(string? cipher) =>
        string.Equals(cipher, QrTransferConstants.CipherNone, StringComparison.Ordinal) ||
        string.Equals(cipher, QrTransferConstants.CipherAesGcm, StringComparison.Ordinal);
}
