using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Gannet.Core.Security;

namespace Gannet.Core.BrowserBridge;

public sealed class NativeProtocolException : Exception
{
    public string Code { get; }
    public NativeProtocolException(string code, string message) : base(message) => Code = code;
    public NativeProtocolException(string code, string message, Exception inner) : base(message, inner) => Code = code;
}

/// <summary>
/// Strict 4-byte little-endian length-prefixed JSON framer for Chrome/Firefox
/// native messaging (REQ-SEC-015). The frame cap is checked before allocation.
/// </summary>
public sealed class NativeMessagingProtocolV1
{
    public const int HeaderBytes = 4;
    public const int MaxFrameBytes = 262_144; // 256 KiB
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan MaxTimestampDrift = TimeSpan.FromSeconds(60);

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> AllowedTypes =
        new(Enum.GetNames<NativeMessageType>(), StringComparer.Ordinal);

    private readonly UrlGuard _urlGuard = new();
    private readonly TimeProvider _timeProvider;
    private readonly int _maxPending;
    private readonly Queue<NativeMessageEnvelopeV1> _pending = new();

    public NativeMessagingProtocolV1(TimeProvider? timeProvider = null, int? maxPending = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _maxPending = maxPending ?? ResourceLimitsPolicy.Default.MaxQueuedIpcMessages;
    }

    public int PendingCount => _pending.Count;

    public bool TryEnqueue(NativeMessageEnvelopeV1 message)
    {
        if (_pending.Count >= _maxPending) return false;
        _pending.Enqueue(message);
        return true;
    }

    public NativeMessageEnvelopeV1? TryDequeue()
        => _pending.Count == 0 ? null : _pending.Dequeue();

    public async Task<NativeMessageEnvelopeV1> ReadFrameAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[HeaderBytes];
        await ReadExactlyAsync(stream, header, ct).ConfigureAwait(false);
        var declared = BinaryPrimitives.ReadUInt32LittleEndian(header);

        if (declared == 0)
            throw new NativeProtocolException("ERR_EMPTY_FRAME", "A native message frame cannot be empty.");
        if (declared > MaxFrameBytes)
            throw new NativeProtocolException("ERR_FRAME_TOO_LARGE",
                $"Declared frame length {declared} exceeds the 256 KiB cap.");

        var payload = new byte[(int)declared];
        await ReadExactlyAsync(stream, payload, ct).ConfigureAwait(false);

        string json;
        try { json = StrictUtf8.GetString(payload); }
        catch (DecoderFallbackException ex)
        {
            throw new NativeProtocolException("ERR_INVALID_UTF8", "The frame is not valid UTF-8.", ex);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException ex)
        {
            throw new NativeProtocolException("ERR_INVALID_JSON", "The frame is not valid JSON.", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new NativeProtocolException("ERR_INVALID_ENVELOPE", "The frame must be a JSON object.");

            if (!root.TryGetProperty("protocolVersion", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var protocolVersion) || protocolVersion != 1)
                throw new NativeProtocolException("ERR_UNSUPPORTED_VERSION", "Only protocolVersion 1 is supported.");

            if (!root.TryGetProperty("type", out var typeNode) || typeNode.ValueKind != JsonValueKind.String
                || !AllowedTypes.Contains(typeNode.GetString() ?? string.Empty))
                throw new NativeProtocolException("ERR_UNKNOWN_TYPE", "The message type is not in the v1 allowlist.");
            var type = Enum.Parse<NativeMessageType>(typeNode.GetString()!);

            if (!root.TryGetProperty("requestId", out var requestNode) || requestNode.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(requestNode.GetString()))
                throw new NativeProtocolException("ERR_MISSING_REQUEST_ID", "A requestId is required.");

            if (!root.TryGetProperty("timestampUtc", out var timeNode)
                || timeNode.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(timeNode.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var timestamp))
                throw new NativeProtocolException("ERR_INVALID_TIMESTAMP", "timestampUtc must be an ISO-8601 instant.");

            var drift = _timeProvider.GetUtcNow() - timestamp;
            if (Math.Abs(drift.TotalSeconds) > MaxTimestampDrift.TotalSeconds)
                throw new NativeProtocolException("ERR_STALE_TIMESTAMP", "The message timestamp is outside the allowed drift.");

            var payloadElement = root.TryGetProperty("payload", out var p) ? p.Clone() : default;
            var url = FindUrl(root, payloadElement);
            if (url is not null)
            {
                var check = _urlGuard.Validate(url, new UrlValidationContext(UrlSourceKind.BrowserCaptured));
                if (!check.IsAllowed)
                    throw new NativeProtocolException(check.ErrorCode ?? "ERR_URL_BLOCKED",
                        check.Reason ?? "The captured URL is not allowed.");
            }

            return new NativeMessageEnvelopeV1(protocolVersion, type, requestNode.GetString()!, timestamp, payloadElement);
        }
    }

    public async Task WriteFrameAsync(Stream stream, NativeMessageEnvelopeV1 message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("protocolVersion", message.ProtocolVersion);
            writer.WriteString("type", message.Type.ToString());
            writer.WriteString("requestId", message.RequestId);
            writer.WriteString("timestampUtc", message.TimestampUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WritePropertyName("payload");
            if (message.Payload.ValueKind == JsonValueKind.Undefined)
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }
            else message.Payload.WriteTo(writer);
            writer.WriteEndObject();
        }

        var bytes = buffer.ToArray();
        if (bytes.Length == 0 || bytes.Length > MaxFrameBytes)
            throw new NativeProtocolException("ERR_FRAME_TOO_LARGE", "Encoded frame exceeds the 256 KiB cap.");

        var header = new byte[HeaderBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)bytes.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public async Task WaitForHandshakeAsync(Task handshake, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(handshake);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeout = Task.Delay(HandshakeTimeout, _timeProvider, timeoutCts.Token);
        var first = await Task.WhenAny(handshake, timeout).ConfigureAwait(false);
        if (first == timeout)
            throw new NativeProtocolException("ERR_HANDSHAKE_TIMEOUT", "The native host did not acknowledge in 1500 ms.");
        timeoutCts.Cancel();
        await handshake.ConfigureAwait(false);
    }

    private static string? FindUrl(JsonElement root, JsonElement payload)
    {
        if (root.TryGetProperty("url", out var direct) && direct.ValueKind == JsonValueKind.String)
            return direct.GetString();
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("url", out var nested)
            && nested.ValueKind == JsonValueKind.String)
            return nested.GetString();
        return null;
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (count == 0)
                throw new NativeProtocolException("ERR_FRAME_TRUNCATED", "The native message stream ended mid-frame.");
            read += count;
        }
    }
}
