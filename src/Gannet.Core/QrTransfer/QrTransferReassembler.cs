using System.Security.Cryptography;

namespace Gannet.Core.QrTransfer;

/// <summary>
/// Immutable point-in-time snapshot of an in-memory multi-QR transfer reassembly session.
/// </summary>
public sealed record QrTransferSessionSnapshot
{
    public string TransferId { get; init; } = "";
    public int PartCount { get; init; }
    public int ReceivedCount { get; init; }
    public IReadOnlyList<int> MissingIndexes { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> ReceivedIndexes { get; init; } = Array.Empty<int>();
    public bool IsComplete { get; init; }
    public string PayloadSha256 { get; init; } = "";
    public int PlaintextLength { get; init; }
    public string Compression { get; init; } = "";
    public string Cipher { get; init; } = "";
    public int Pbkdf2Iterations { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
}

/// <summary>
/// Result of submitting a single scanned QR envelope JSON string to <see cref="QrTransferReassembler"/>.
/// </summary>
public sealed record QrAcceptResult
{
    public bool Accepted { get; init; }
    public bool Duplicate { get; init; }
    public bool Completed { get; init; }
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }
    public QrTransferSessionSnapshot? Session { get; init; }

    public static QrAcceptResult AcceptedResult(QrTransferSessionSnapshot snapshot, bool completed) =>
        new()
        {
            Accepted = true,
            Duplicate = false,
            Completed = completed,
            Session = snapshot
        };

    public static QrAcceptResult DuplicateResult(QrTransferSessionSnapshot snapshot) =>
        new()
        {
            Accepted = true,
            Duplicate = true,
            Completed = snapshot.IsComplete,
            Session = snapshot
        };

    public static QrAcceptResult Rejected(string? code, string? reason) =>
        new()
        {
            Accepted = false,
            Duplicate = false,
            Completed = false,
            ErrorCode = code,
            Reason = reason,
            Session = null
        };
}

/// <summary>
/// Thread-safe, in-memory reassembler for concurrent multi-QR download transfer sessions.
/// Sessions are held strictly in memory with no persistence and intentionally do not survive an application restart.
/// </summary>
public sealed class QrTransferReassembler
{
    private const int DefaultMaxConcurrentSessions = 8;
    private const int MinConcurrentSessions = 1;
    private const int MaxConcurrentSessions = 64;
    private const long MinBufferedBytes = 4096L;
    private const long DefaultMaxBufferedBytes = QrTransferConstants.MaxPayloadBytes * 2L;
    private const long MaxAllowedBufferedBytes = QrTransferConstants.MaxPayloadBytes * 4L;

    private readonly object _sync = new();
    private readonly Dictionary<string, TransferSession> _sessions = new(StringComparer.Ordinal);
    private readonly int _maxConcurrentSessions;
    private readonly long _maxBufferedBytes;

    /// <summary>
    /// Initializes a new in-memory reassembler with bounded session and per-session buffer limits.
    /// Sessions are never persisted and intentionally do not survive an application restart.
    /// </summary>
    public QrTransferReassembler(
        int maxConcurrentSessions = DefaultMaxConcurrentSessions,
        long maxBufferedBytes = DefaultMaxBufferedBytes)
    {
        _maxConcurrentSessions = maxConcurrentSessions < MinConcurrentSessions
            ? DefaultMaxConcurrentSessions
            : Math.Min(maxConcurrentSessions, MaxConcurrentSessions);

        _maxBufferedBytes = maxBufferedBytes <= 0
            ? DefaultMaxBufferedBytes
            : Math.Clamp(maxBufferedBytes, MinBufferedBytes, MaxAllowedBufferedBytes);
    }

    /// <summary>
    /// Returns immutable snapshots of all active in-memory transfer sessions.
    /// Sessions intentionally do not survive an application restart.
    /// </summary>
    public IReadOnlyList<QrTransferSessionSnapshot> Sessions
    {
        get
        {
            lock (_sync)
            {
                if (_sessions.Count == 0)
                {
                    return Array.Empty<QrTransferSessionSnapshot>();
                }

                var snapshots = new QrTransferSessionSnapshot[_sessions.Count];
                int index = 0;
                foreach (TransferSession session in _sessions.Values)
                {
                    snapshots[index++] = session.ToSnapshot();
                }

                return Array.AsReadOnly(snapshots);
            }
        }
    }

    /// <summary>
    /// Validates and buffers a single QR envelope JSON string into its transfer session.
    /// </summary>
    public QrAcceptResult Accept(string envelopeJson)
    {
        QrTransferParseResult parse = QrTransferProtocol.Parse(envelopeJson);
        if (!parse.Success || parse.Envelope is null)
        {
            return QrAcceptResult.Rejected(
                parse.ErrorCode ?? "ERR_INVALID_ENVELOPE",
                parse.Reason ?? "Invalid QR envelope.");
        }

        QrTransferEnvelope envelope = parse.Envelope;
        if (!QrTransferProtocol.TryBase64UrlDecode(envelope.PayloadPart, out byte[] incomingBytes))
        {
            return QrAcceptResult.Rejected("ERR_INVALID_PAYLOAD", "Payload part must be non-empty strict base64url.");
        }

        lock (_sync)
        {
            if (!_sessions.TryGetValue(envelope.TransferId, out TransferSession? session))
            {
                if (_sessions.Count >= _maxConcurrentSessions)
                {
                    return QrAcceptResult.Rejected(
                        "ERR_TOO_MANY_SESSIONS",
                        $"Maximum concurrent transfer sessions ({_maxConcurrentSessions}) reached.");
                }

                if (incomingBytes.Length > _maxBufferedBytes)
                {
                    return QrAcceptResult.Rejected(
                        "ERR_BUFFER_LIMIT",
                        $"Buffered payload bytes would exceed limit of {_maxBufferedBytes} bytes.");
                }

                session = new TransferSession(envelope, DateTimeOffset.UtcNow);
                session.AddPart(envelope, incomingBytes.Length);
                _sessions.Add(envelope.TransferId, session);

                QrTransferSessionSnapshot createdSnapshot = session.ToSnapshot();
                return QrAcceptResult.AcceptedResult(createdSnapshot, createdSnapshot.IsComplete);
            }

            if (!HasMatchingMetadata(session, envelope))
            {
                return QrAcceptResult.Rejected(
                    "ERR_METADATA_MISMATCH",
                    "Envelope metadata does not match the existing transfer session.");
            }

            if (session.TryGetPart(envelope.PartIndex, out QrTransferEnvelope? existingPart))
            {
                if (!QrTransferProtocol.TryBase64UrlDecode(existingPart!.PayloadPart, out byte[] existingBytes) ||
                    existingBytes.Length != incomingBytes.Length ||
                    !CryptographicOperations.FixedTimeEquals(existingBytes, incomingBytes))
                {
                    return QrAcceptResult.Rejected(
                        "ERR_CONFLICTING_PART",
                        $"Part index {envelope.PartIndex} conflicts with previously received part data.");
                }

                return QrAcceptResult.DuplicateResult(session.ToSnapshot());
            }

            if (session.BufferedBytes + incomingBytes.Length > _maxBufferedBytes)
            {
                return QrAcceptResult.Rejected(
                    "ERR_BUFFER_LIMIT",
                    $"Buffered payload bytes would exceed limit of {_maxBufferedBytes} bytes.");
            }

            session.AddPart(envelope, incomingBytes.Length);
            QrTransferSessionSnapshot snapshot = session.ToSnapshot();
            return QrAcceptResult.AcceptedResult(snapshot, snapshot.IsComplete);
        }
    }

    /// <summary>
    /// Attempts to reconstruct and verify the payload for a completed transfer session.
    /// Keeps the session intact on failure so callers can retry with a corrected passphrase.
    /// </summary>
    public QrTransferReconstructionResult TryComplete(
        string transferId,
        string? passphrase = null,
        bool removeOnSuccess = true)
    {
        if (string.IsNullOrEmpty(transferId))
        {
            return QrTransferReconstructionResult.Fail("ERR_UNKNOWN_TRANSFER", "Transfer ID was not found.");
        }

        TransferSession? session;
        QrTransferEnvelope[] ordered;

        lock (_sync)
        {
            if (!_sessions.TryGetValue(transferId, out session))
            {
                return QrTransferReconstructionResult.Fail(
                    "ERR_UNKNOWN_TRANSFER",
                    $"Transfer session '{transferId}' was not found.");
            }

            if (!session.IsComplete)
            {
                return QrTransferReconstructionResult.Fail(
                    "ERR_INCOMPLETE_TRANSFER",
                    $"Transfer session '{transferId}' is incomplete ({session.ReceivedCount}/{session.PartCount} parts received).");
            }

            ordered = session.BuildOrderedEnvelopes();
        }

        QrTransferReconstructionResult result = QrTransferProtocol.Reconstruct(ordered, passphrase);
        if (result.Success && removeOnSuccess)
        {
            lock (_sync)
            {
                if (_sessions.TryGetValue(transferId, out TransferSession? current) && ReferenceEquals(current, session))
                {
                    _sessions.Remove(transferId);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Returns an immutable snapshot of the specified transfer session, or null if not found.
    /// </summary>
    public QrTransferSessionSnapshot? GetSession(string transferId)
    {
        if (string.IsNullOrEmpty(transferId))
        {
            return null;
        }

        lock (_sync)
        {
            return _sessions.TryGetValue(transferId, out TransferSession? session)
                ? session.ToSnapshot()
                : null;
        }
    }

    /// <summary>
    /// Removes an active transfer session from memory.
    /// </summary>
    public bool Remove(string transferId)
    {
        if (string.IsNullOrEmpty(transferId))
        {
            return false;
        }

        lock (_sync)
        {
            return _sessions.Remove(transferId);
        }
    }

    /// <summary>
    /// Discards all active transfer sessions from memory.
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            _sessions.Clear();
        }
    }

    private static bool HasMatchingMetadata(TransferSession session, QrTransferEnvelope envelope) =>
        session.Version == envelope.Version &&
        session.PartCount == envelope.PartCount &&
        string.Equals(session.PayloadSha256, envelope.PayloadSha256, StringComparison.Ordinal) &&
        session.PlaintextLength == envelope.PlaintextLength &&
        string.Equals(session.Compression, envelope.Compression, StringComparison.Ordinal) &&
        string.Equals(session.Cipher, envelope.Cipher, StringComparison.Ordinal) &&
        session.Pbkdf2Iterations == envelope.Pbkdf2Iterations;

    private sealed class TransferSession
    {
        private readonly Dictionary<int, QrTransferEnvelope> _parts = new();

        public TransferSession(QrTransferEnvelope seed, DateTimeOffset createdUtc)
        {
            TransferId = seed.TransferId;
            Version = seed.Version;
            PartCount = seed.PartCount;
            PayloadSha256 = seed.PayloadSha256;
            PlaintextLength = seed.PlaintextLength;
            Compression = seed.Compression;
            Cipher = seed.Cipher;
            Pbkdf2Iterations = seed.Pbkdf2Iterations;
            CreatedUtc = createdUtc;
        }

        public string TransferId { get; }
        public int Version { get; }
        public int PartCount { get; }
        public string PayloadSha256 { get; }
        public int PlaintextLength { get; }
        public string Compression { get; }
        public string Cipher { get; }
        public int Pbkdf2Iterations { get; }
        public DateTimeOffset CreatedUtc { get; }
        public long BufferedBytes { get; private set; }
        public int ReceivedCount => _parts.Count;
        public bool IsComplete => _parts.Count == PartCount;

        public bool TryGetPart(int partIndex, out QrTransferEnvelope? part) =>
            _parts.TryGetValue(partIndex, out part);

        public void AddPart(QrTransferEnvelope part, int decodedLength)
        {
            _parts.Add(part.PartIndex, part);
            BufferedBytes += decodedLength;
        }

        public QrTransferEnvelope[] BuildOrderedEnvelopes()
        {
            var ordered = new QrTransferEnvelope[PartCount];
            for (int i = 0; i < PartCount; i++)
            {
                ordered[i] = _parts[i];
            }

            return ordered;
        }

        public QrTransferSessionSnapshot ToSnapshot()
        {
            var received = new int[_parts.Count];
            var missing = new int[PartCount - _parts.Count];
            int receivedIdx = 0;
            int missingIdx = 0;

            for (int i = 0; i < PartCount; i++)
            {
                if (_parts.ContainsKey(i))
                {
                    received[receivedIdx++] = i;
                }
                else
                {
                    missing[missingIdx++] = i;
                }
            }

            return new QrTransferSessionSnapshot
            {
                TransferId = TransferId,
                PartCount = PartCount,
                ReceivedCount = _parts.Count,
                MissingIndexes = Array.AsReadOnly(missing),
                ReceivedIndexes = Array.AsReadOnly(received),
                IsComplete = _parts.Count == PartCount,
                PayloadSha256 = PayloadSha256,
                PlaintextLength = PlaintextLength,
                Compression = Compression,
                Cipher = Cipher,
                Pbkdf2Iterations = Pbkdf2Iterations,
                CreatedUtc = CreatedUtc
            };
        }
    }
}
