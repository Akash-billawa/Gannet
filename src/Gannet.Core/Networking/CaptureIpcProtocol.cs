using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace Gannet.Core.Networking;

public static class CaptureIpcProtocol
{
    public const int ProtocolVersion = 1;
    public const int MaxFrameBytes = 256 * 1024;
    public const int MaxResponsePayloadBytes = 64 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static readonly HashSet<string> AllowedMessageTypes = new(StringComparer.Ordinal)
    {
        "Ping",
        "GetStatus",
        "SetSiteRule",
        "CaptureDownloadRequest",
        "CaptureMediaStreamRequest",
        "CaptureSiteGrabRequest",
        "BatchCaptureRequest"
    };

    [SupportedOSPlatform("windows")]
    public static string CurrentPipeName => ForUser(CurrentUserSid.Value);

    public static string ForUser(string userSid)
    {
        if (string.IsNullOrWhiteSpace(userSid) || userSid.Length > 128
            || !userSid.StartsWith("S-", StringComparison.Ordinal)
            || userSid.Any(ch => ch != 'S' && ch != '-' && !char.IsAsciiDigit(ch)))
            throw new ArgumentException("A valid Windows user SID is required.", nameof(userSid));
        return "Gannet.Capture." + userSid;
    }

    [SupportedOSPlatform("windows")]
    public static PipeSecurity CreateCurrentUserSecurity(SecurityIdentifier? userSid = null)
    {
        var sid = userSid ?? CurrentUserSid;
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(sid);
        security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    [SupportedOSPlatform("windows")]
    public static NamedPipeServerStream CreateServer(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName) || pipeName.Length > 256 || pipeName.Contains('\\'))
            throw new ArgumentException("A valid named-pipe name is required.", nameof(pipeName));

        var security = CreateCurrentUserSecurity();
        var descriptor = security.GetSecurityDescriptorBinaryForm();
        var descriptorPointer = Marshal.AllocHGlobal(descriptor.Length);
        var attributesPointer = IntPtr.Zero;
        try
        {
            Marshal.Copy(descriptor, 0, descriptorPointer, descriptor.Length);
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = descriptorPointer,
                InheritHandle = false
            };
            attributesPointer = Marshal.AllocHGlobal(attributes.Length);
            Marshal.StructureToPtr(attributes, attributesPointer, false);

            var handle = CreateNamedPipeW(
                @"\\.\pipe\" + pipeName,
                PipeAccessDuplex | FileFlagOverlapped | FileFlagFirstPipeInstance,
                PipeRejectRemoteClients,
                maxInstances: 1,
                outBufferSize: 4096,
                inBufferSize: 4096,
                defaultTimeout: 0,
                attributesPointer,
                overlapped: IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, $"Could not create the secured Gannet named pipe (Win32 error {error}).");
            }
            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally
        {
            if (attributesPointer != IntPtr.Zero) Marshal.FreeHGlobal(attributesPointer);
            Marshal.FreeHGlobal(descriptorPointer);
        }
    }

    [SupportedOSPlatform("windows")]
    public static NamedPipeClientStream CreateClient(PipeDirection direction)
        => new(".", CurrentPipeName, direction, PipeOptions.Asynchronous);

    [SupportedOSPlatform("windows")]
    public static void ValidateConnectedOwner(NamedPipeClientStream client)
    {
        var result = GetSecurityInfo(
            client.SafePipeHandle,
            SeFileObject,
            OwnerSecurityInformation,
            out var owner,
            out var group,
            out var dacl,
            out var sacl,
            out var descriptor);
        if (result != 0) throw new Win32Exception(unchecked((int)result), "Could not verify the Gannet named-pipe owner.");
        try
        {
            var ownerSid = new SecurityIdentifier(owner);
            if (ownerSid != CurrentUserSid)
                throw new CaptureProtocolException("ERR_PIPE_OWNER_MISMATCH", "The Gannet named pipe is owned by another user.");
        }
        finally
        {
            if (descriptor != IntPtr.Zero) LocalFree(descriptor);
        }
    }

    public static CaptureEnvelope CreateEnvelope<T>(string type, string sourceBrowser, T payload)
    {
        ValidateMessageType(type);
        if (string.IsNullOrWhiteSpace(sourceBrowser) || sourceBrowser.Length > 32)
            throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "sourceBrowser must be a short non-empty string.");
        return new CaptureEnvelope
        {
            ProtocolVersion = ProtocolVersion,
            MessageId = Guid.NewGuid(),
            TimestampUtc = DateTimeOffset.UtcNow,
            Type = type,
            SourceBrowser = sourceBrowser,
            Payload = JsonSerializer.SerializeToElement(payload, JsonOptions)
        };
    }

    public static byte[] Serialize(CaptureEnvelope envelope)
        => StrictUtf8.GetBytes(JsonSerializer.Serialize(envelope, JsonOptions));

    public static CaptureEnvelope ParseEnvelope(byte[] frame)
    {
        if (frame.Length > MaxFrameBytes)
            throw new CaptureProtocolException("ERR_FRAME_TOO_LARGE", $"Frame exceeds the {MaxFrameBytes}-byte limit.");
        try
        {
            using var document = JsonDocument.Parse(frame, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            EnsureUniquePropertyNames(root, "ERR_INVALID_ENVELOPE");
            if (root.ValueKind != JsonValueKind.Object)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "Message envelope must be a JSON object.");

            if (!root.TryGetProperty("protocolVersion", out var versionElement) ||
                !versionElement.TryGetInt32(out var version) || version != ProtocolVersion)
                throw new CaptureProtocolException("ERR_UNSUPPORTED_PROTOCOL_VERSION", "Unsupported capture protocol version.");

            if (!root.TryGetProperty("messageId", out var idElement) || idElement.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(idElement.GetString(), out var messageId))
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "messageId must be a GUID.");

            if (!root.TryGetProperty("timestampUtc", out var timestampElement) || timestampElement.ValueKind != JsonValueKind.String)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "timestampUtc must be an ISO-8601 timestamp.");
            var timestampText = timestampElement.GetString()!;
            if (timestampText.Length is < 20 or > 33 || !timestampText.Contains('T')
                || !DateTimeOffset.TryParse(timestampText, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var timestamp))
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "timestampUtc must be an ISO-8601 timestamp.");
            var now = DateTimeOffset.UtcNow;
            if (timestamp > now.AddSeconds(30) || timestamp < now.AddMinutes(-5))
                throw new CaptureProtocolException("ERR_STALE_MESSAGE", "timestampUtc is outside the accepted clock-skew window.");

            if (!root.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "type must be a string.");
            var type = typeElement.GetString()!;
            ValidateMessageType(type);

            if (!root.TryGetProperty("sourceBrowser", out var browserElement) || browserElement.ValueKind != JsonValueKind.String)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "sourceBrowser must be a string.");
            var sourceBrowser = browserElement.GetString();
            if (string.IsNullOrWhiteSpace(sourceBrowser) || sourceBrowser.Length > 32)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "sourceBrowser must be a short non-empty string.");

            if (!root.TryGetProperty("payload", out var payload))
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "payload is required.");
            var expectedPayloadKind = type == "BatchCaptureRequest" ? JsonValueKind.Array : JsonValueKind.Object;
            if (payload.ValueKind != expectedPayloadKind)
                throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "payload has the wrong JSON kind for this message type.");

            return new CaptureEnvelope
            {
                ProtocolVersion = version,
                MessageId = messageId,
                TimestampUtc = timestamp,
                Type = type,
                SourceBrowser = sourceBrowser,
                Payload = payload.Clone()
            };
        }
        catch (JsonException ex)
        {
            throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "Message envelope is not valid JSON.", ex);
        }
        catch (DecoderFallbackException ex)
        {
            throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "Message envelope is not valid UTF-8.", ex);
        }

    }

    public static string NormalizeSiteHost(string? raw)
    {
        if (raw is null)
            throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host is required.");
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
            throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host is required.");
        foreach (var ch in trimmed)
        {
            if (!char.IsAscii(ch) || char.IsWhiteSpace(ch)
                || ch is ':' or '/' or '\\' or '?' or '#' or '@' or '%')
                throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host contains disallowed characters.");
        }

        var normalized = trimmed.ToLowerInvariant();
        if (normalized.EndsWith('.')) normalized = normalized[..^1];
        if (normalized.Length is 0 or > 253)
            throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host length is out of range.");

        var labels = normalized.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
                throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host label length is out of range.");
            if (label[0] == '-' || label[^1] == '-')
                throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host label cannot start or end with a hyphen.");
            foreach (var ch in label)
            {
                if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-'))
                    throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site host label contains invalid characters.");
            }
        }
        return normalized;
    }

    public static string NormalizeSiteRule(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site rule must be 'allow' or 'block'.");
        var normalized = raw.Trim().ToLowerInvariant();
        if (normalized is "allow" or "block") return normalized;
        throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Site rule must be 'allow' or 'block'.");
    }

    public static byte[] CreateResponse(Guid inReplyTo, string status, string? reasonCode = null, JsonElement? payload = null)
    {
        if (status is not ("Accepted" or "Rejected" or "FallbackToBrowser"))
            throw new ArgumentOutOfRangeException(nameof(status));
        if (reasonCode is { Length: > 64 } || reasonCode?.Any(char.IsControl) == true)
            throw new ArgumentException("reasonCode must be a short control-free string.", nameof(reasonCode));
        if (payload.HasValue)
        {
            if (payload.Value.ValueKind != JsonValueKind.Object)
                throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Response payload must be a JSON object.");
            var payloadByteCount = StrictUtf8.GetByteCount(JsonSerializer.Serialize(payload.Value, JsonOptions));
            if (payloadByteCount > MaxResponsePayloadBytes)
                throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", $"Response payload exceeds the {MaxResponsePayloadBytes}-byte limit.");
        }
        return StrictUtf8.GetBytes(JsonSerializer.Serialize(new CaptureResponse
        {
            ProtocolVersion = ProtocolVersion,
            InReplyTo = inReplyTo,
            Status = status,
            ReasonCode = reasonCode,
            Payload = payload
        }, JsonOptions));
    }

    public static CaptureResponse ParseResponse(byte[] frame)
    {
        if (frame.Length > MaxFrameBytes)
            throw new CaptureProtocolException("ERR_FRAME_TOO_LARGE", $"Frame exceeds the {MaxFrameBytes}-byte limit.");
        try
        {
            using var document = JsonDocument.Parse(frame, new JsonDocumentOptions { MaxDepth = 32 });
            var root = document.RootElement;
            EnsureUniquePropertyNames(root, "ERR_INVALID_RESPONSE");
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("protocolVersion", out var versionElement) ||
                !versionElement.TryGetInt32(out var version) || version != ProtocolVersion ||
                !root.TryGetProperty("inReplyTo", out var idElement) || idElement.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(idElement.GetString(), out var inReplyTo) ||
                !root.TryGetProperty("status", out var statusElement) || statusElement.ValueKind != JsonValueKind.String)
                throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Invalid capture response.");

            var status = statusElement.GetString();
            if (status is not ("Accepted" or "Rejected" or "FallbackToBrowser"))
                throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Invalid capture response status.");

            string? reasonCode = null;
            if (root.TryGetProperty("reasonCode", out var reasonElement))
            {
                if (reasonElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Invalid capture response reason.");
                reasonCode = reasonElement.ValueKind == JsonValueKind.String ? reasonElement.GetString() : null;
                if (reasonCode is { Length: > 64 } || reasonCode?.Any(char.IsControl) == true)
                    throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Invalid capture response reason.");
            }

            JsonElement? payload = null;
            if (root.TryGetProperty("payload", out var payloadElement))
            {
                if (payloadElement.ValueKind == JsonValueKind.Null)
                {
                    payload = null;
                }
                else if (payloadElement.ValueKind == JsonValueKind.Object)
                {
                    if (StrictUtf8.GetByteCount(payloadElement.GetRawText()) > MaxResponsePayloadBytes)
                        throw new CaptureProtocolException("ERR_INVALID_RESPONSE", $"Response payload exceeds the {MaxResponsePayloadBytes}-byte limit.");
                    payload = payloadElement.Clone();
                }
                else
                {
                    throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Response payload must be a JSON object or null.");
                }
            }

            return new CaptureResponse
            {
                ProtocolVersion = version,
                InReplyTo = inReplyTo,
                Status = status,
                ReasonCode = reasonCode,
                Payload = payload
            };
        }
        catch (JsonException ex)
        {
            throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Capture response is not valid JSON.", ex);
        }
        catch (DecoderFallbackException ex)
        {
            throw new CaptureProtocolException("ERR_INVALID_RESPONSE", "Capture response is not valid UTF-8.", ex);
        }
    }

    public static async ValueTask<byte[]?> ReadFrameAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[4];
        var headerBytes = await ReadUpToAsync(stream, header, ct).ConfigureAwait(false);
        if (headerBytes == 0) return null;
        if (headerBytes != header.Length)
            throw new CaptureProtocolException("ERR_INVALID_FRAME", "Truncated frame header.");

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0)
            throw new CaptureProtocolException("ERR_INVALID_FRAME", "Frame length must be positive.");
        if (length > MaxFrameBytes)
            throw new CaptureProtocolException("ERR_FRAME_TOO_LARGE", $"Frame exceeds the {MaxFrameBytes}-byte limit.");

        var payload = new byte[length];
        var payloadBytes = await ReadUpToAsync(stream, payload, ct).ConfigureAwait(false);
        if (payloadBytes != payload.Length)
            throw new CaptureProtocolException("ERR_INVALID_FRAME", "Truncated frame payload.");
        return payload;
    }

    public static async ValueTask WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        if (payload.Length <= 0 || payload.Length > MaxFrameBytes)
            throw new CaptureProtocolException("ERR_INVALID_FRAME", "Frame payload is empty or too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await WriteAllAsync(stream, header, ct).ConfigureAwait(false);
        await WriteAllAsync(stream, payload, ct).ConfigureAwait(false);
    }

    private const uint PipeAccessDuplex = 0x00000003;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const int SeFileObject = 1;
    private const int OwnerSecurityInformation = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool InheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafePipeHandle CreateNamedPipeW(
        string pipeName,
        uint openMode,
        uint pipeMode,
        uint maxInstances,
        uint outBufferSize,
        uint inBufferSize,
        uint defaultTimeout,
        IntPtr securityAttributes,
        IntPtr overlapped);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern uint GetSecurityInfo(
        SafePipeHandle handle,
        int objectType,
        int securityInfo,
        out IntPtr owner,
        out IntPtr group,
        out IntPtr dacl,
        out IntPtr sacl,
        out IntPtr securityDescriptor);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr handle);

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUserSid
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User ?? throw new InvalidOperationException("The current Windows user SID is unavailable.");
        }
    }

    private static void ValidateMessageType(string type)
    {
        if (!AllowedMessageTypes.Contains(type))
            throw new CaptureProtocolException("ERR_UNKNOWN_MESSAGE_TYPE", "Unknown capture message type.");
    }

    private static async ValueTask<int> ReadUpToAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static void EnsureUniquePropertyNames(JsonElement element, string reasonCode)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new CaptureProtocolException(reasonCode, "Duplicate JSON property name.");
                EnsureUniquePropertyNames(property.Value, reasonCode);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) EnsureUniquePropertyNames(item, reasonCode);
        }
    }

    private static async ValueTask WriteAllAsync(Stream stream, ReadOnlyMemory<byte> buffer, CancellationToken ct)
    {
        await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
    }
}

public sealed record CaptureEnvelope
{
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; init; }
    [JsonPropertyName("messageId")] public Guid MessageId { get; init; }
    [JsonPropertyName("timestampUtc")] public DateTimeOffset TimestampUtc { get; init; }
    [JsonPropertyName("type")] public string Type { get; init; } = "";
    [JsonPropertyName("sourceBrowser")] public string SourceBrowser { get; init; } = "";
    [JsonPropertyName("payload")] public JsonElement Payload { get; init; }
}

public sealed record CaptureResponse
{
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; init; }
    [JsonPropertyName("inReplyTo")] public Guid InReplyTo { get; init; }
    [JsonPropertyName("status")] public string Status { get; init; } = "";
    [JsonPropertyName("reasonCode")] public string? ReasonCode { get; init; }
    [JsonPropertyName("payload")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Payload { get; init; }
}

public sealed class CaptureProtocolException : Exception
{
    public string ReasonCode { get; }

    public CaptureProtocolException(string reasonCode, string message, Exception? innerException = null)
        : base(message, innerException) => ReasonCode = reasonCode;
}
