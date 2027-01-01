using System.Buffers.Binary;
using System.ComponentModel;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Gannet.Core.Networking;

namespace Gannet.Core.Tests;

[Collection("LoopbackSerial")]
public sealed class CaptureIpcProtocolTests
{
    [Fact]
    public void PipeName_IsScopedToCurrentUserSid()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User!.Value;

        Assert.Equal("Gannet.Capture." + sid, CaptureIpcProtocol.CurrentPipeName);
        Assert.Equal("Gannet.Capture." + sid, CaptureIpcProtocol.ForUser(sid));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Gannet.Capture")]
    [InlineData("S-1-5-21-x")]
    public void ForUser_RejectsInvalidSid(string sid)
        => Assert.Throws<ArgumentException>(() => CaptureIpcProtocol.ForUser(sid));

    [Fact]
    public void CurrentUserSecurity_HasOnlyCurrentUserFullControlAndOwner()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User!;

        var security = CaptureIpcProtocol.CreateCurrentUserSecurity();
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>().ToArray();

        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(sid.Value, security.GetOwner(typeof(SecurityIdentifier))!.Value);
        var rule = Assert.Single(rules);
        Assert.Equal(sid.Value, rule.IdentityReference.Value);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(PipeAccessRights.FullControl, rule.PipeAccessRights);
    }

    [Fact]
    public void Envelope_RoundTripsThroughFrameCodec()
    {
        var envelope = CaptureIpcProtocol.CreateEnvelope("CaptureDownloadRequest", "chromium", new
        {
            url = "https://example.org/file.zip",
            suggestedFilename = "file.zip"
        });

        var parsed = CaptureIpcProtocol.ParseEnvelope(CaptureIpcProtocol.Serialize(envelope));

        Assert.Equal(CaptureIpcProtocol.ProtocolVersion, parsed.ProtocolVersion);
        Assert.Equal(envelope.MessageId, parsed.MessageId);
        Assert.Equal(envelope.Type, parsed.Type);
        Assert.Equal(envelope.SourceBrowser, parsed.SourceBrowser);
        Assert.Equal("https://example.org/file.zip", parsed.Payload.GetProperty("url").GetString());
    }

    [Fact]
    public void BatchEnvelope_RoundTripsArrayPayload()
    {
        var envelope = CaptureIpcProtocol.CreateEnvelope("BatchCaptureRequest", "chromium", new[]
        {
            new { url = "https://example.org/one.mp4" },
            new { url = "https://example.org/two.mp4" }
        });

        var parsed = CaptureIpcProtocol.ParseEnvelope(CaptureIpcProtocol.Serialize(envelope));

        Assert.Equal(JsonValueKind.Array, parsed.Payload.ValueKind);
        Assert.Equal(2, parsed.Payload.GetArrayLength());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void ParseEnvelope_RejectsUnsupportedProtocolVersion(int version)
    {
        var frame = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            protocolVersion = version,
            messageId = Guid.NewGuid(),
            timestampUtc = DateTimeOffset.UtcNow,
            type = "Ping",
            sourceBrowser = "internal",
            payload = new { }
        }));

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(frame));
        Assert.Equal("ERR_UNSUPPORTED_PROTOCOL_VERSION", error.ReasonCode);
    }

    [Fact]
    public void ParseEnvelope_RejectsUnknownMessageType()
    {
        var frame = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            protocolVersion = 1,
            messageId = Guid.NewGuid(),
            timestampUtc = DateTimeOffset.UtcNow,
            type = "RunArbitraryCommand",
            sourceBrowser = "chromium",
            payload = new { }
        }));

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(frame));
        Assert.Equal("ERR_UNKNOWN_MESSAGE_TYPE", error.ReasonCode);
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(1)]
    public void ParseEnvelope_RejectsStaleOrFutureTimestamp(int minutes)
    {
        var frame = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            protocolVersion = 1,
            messageId = Guid.NewGuid(),
            timestampUtc = DateTimeOffset.UtcNow.AddMinutes(minutes),
            type = "Ping",
            sourceBrowser = "internal",
            payload = new { }
        }));

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(frame));
        Assert.Equal("ERR_STALE_MESSAGE", error.ReasonCode);
    }

    [Fact]
    public void ParseEnvelope_RejectsDuplicateProperties()
    {
        var json = JsonSerializer.Serialize(new
        {
            protocolVersion = 1,
            messageId = Guid.NewGuid(),
            timestampUtc = DateTimeOffset.UtcNow,
            type = "Ping",
            sourceBrowser = "internal",
            payload = new { }
        }).Replace("\"type\":\"Ping\"", "\"type\":\"Ping\",\"type\":\"Ping\"", StringComparison.Ordinal);

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(Encoding.UTF8.GetBytes(json)));
        Assert.Equal("ERR_INVALID_ENVELOPE", error.ReasonCode);
    }

    [Fact]
    public void ParseEnvelope_RejectsInvalidUtf8()
    {
        var bytes = CaptureIpcProtocol.Serialize(CaptureIpcProtocol.CreateEnvelope("Ping", "internal", new { })).ToList();
        bytes.Insert(1, 0xFF);

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(bytes.ToArray()));
        Assert.Equal("ERR_INVALID_ENVELOPE", error.ReasonCode);
    }

    [Fact]
    public void ParseEnvelope_RejectsWrongPayloadKind()
    {
        var envelope = CaptureIpcProtocol.CreateEnvelope("BatchCaptureRequest", "internal", new { });

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseEnvelope(CaptureIpcProtocol.Serialize(envelope)));
        Assert.Equal("ERR_INVALID_ENVELOPE", error.ReasonCode);
    }

    [Fact]
    public void ParseEnvelope_RejectsOversizedFrameBeforeJsonParsing()
    {
        var error = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.ParseEnvelope(new byte[CaptureIpcProtocol.MaxFrameBytes + 1]));
        Assert.Equal("ERR_FRAME_TOO_LARGE", error.ReasonCode);
    }

    [Fact]
    public async Task ReadFrameAsync_RejectsOversizedLengthBeforeReadingPayload()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, CaptureIpcProtocol.MaxFrameBytes + 1);
        using var stream = new TrackingStream(header);

        var error = await Assert.ThrowsAsync<CaptureProtocolException>(async () =>
            await CaptureIpcProtocol.ReadFrameAsync(stream));

        Assert.Equal("ERR_FRAME_TOO_LARGE", error.ReasonCode);
        Assert.Equal(4, stream.TotalBytesRead);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReadFrameAsync_RejectsNonPositiveLength(int length)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, length);
        using var stream = new MemoryStream(header);

        var error = await Assert.ThrowsAsync<CaptureProtocolException>(async () =>
            await CaptureIpcProtocol.ReadFrameAsync(stream));

        Assert.Equal("ERR_INVALID_FRAME", error.ReasonCode);
    }

    [Fact]
    public async Task ReadFrameAsync_RejectsTruncatedHeader()
    {
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        var error = await Assert.ThrowsAsync<CaptureProtocolException>(async () =>
            await CaptureIpcProtocol.ReadFrameAsync(stream));

        Assert.Equal("ERR_INVALID_FRAME", error.ReasonCode);
    }

    [Fact]
    public async Task ReadFrameAsync_RejectsTruncatedPayload()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, 10);
        using var stream = new MemoryStream(header.Concat(new byte[] { 1, 2, 3 }).ToArray());

        var error = await Assert.ThrowsAsync<CaptureProtocolException>(async () =>
            await CaptureIpcProtocol.ReadFrameAsync(stream));

        Assert.Equal("ERR_INVALID_FRAME", error.ReasonCode);
    }

    [Fact]
    public async Task FrameCodec_AcceptsExactMaximumPayload()
    {
        var payload = new byte[CaptureIpcProtocol.MaxFrameBytes];
        using var stream = new MemoryStream();

        await CaptureIpcProtocol.WriteFrameAsync(stream, payload);
        stream.Position = 0;
        var actual = await CaptureIpcProtocol.ReadFrameAsync(stream);

        Assert.Equal(payload, actual);
    }

    [Fact]
    public async Task WriteFrameAsync_RejectsOversizedPayload()
    {
        using var stream = new MemoryStream();

        var error = await Assert.ThrowsAsync<CaptureProtocolException>(async () =>
            await CaptureIpcProtocol.WriteFrameAsync(stream, new byte[CaptureIpcProtocol.MaxFrameBytes + 1]));

        Assert.Equal("ERR_INVALID_FRAME", error.ReasonCode);
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void Response_RoundTripsAndRequiresMatchingProtocolVersion()
    {
        var id = Guid.NewGuid();
        var response = CaptureIpcProtocol.ParseResponse(CaptureIpcProtocol.CreateResponse(id, "Accepted"));

        Assert.Equal(id, response.InReplyTo);
        Assert.Equal("Accepted", response.Status);
        Assert.Equal(CaptureIpcProtocol.ProtocolVersion, response.ProtocolVersion);
    }

    [Fact]
    public void ParseResponse_RejectsUnsupportedProtocolVersion()
    {
        var json = JsonSerializer.Serialize(new
        {
            protocolVersion = 2,
            inReplyTo = Guid.NewGuid(),
            status = "Accepted"
        });

        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));
        Assert.Equal("ERR_INVALID_RESPONSE", error.ReasonCode);
    }

    [Fact]
    public async Task NamedPipe_WithNativeCurrentUserDacl_RoundTripsFrame()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pipeName = "Gannet.Capture.Test." + Guid.NewGuid().ToString("N");
        await using var server = CaptureIpcProtocol.CreateServer(pipeName);
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        // Under full-suite parallel load the thread pool can starve the server's
        // accept loop. Bound the readiness wait generously and poll ConnectAsync
        // instead of relying on one tight 5 s connect to win the race.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));

        var waitingForClient = server.WaitForConnectionAsync(cts.Token);
        for (var attempt = 0; attempt < 50 && !client.IsConnected; attempt++)
        {
            await client.ConnectAsync(TimeSpan.FromMilliseconds(100), cts.Token);
            if (!client.IsConnected) await Task.Delay(25, cts.Token);
        }
        Assert.True(client.IsConnected, "named pipe server never became ready");
        await waitingForClient;
        CaptureIpcProtocol.ValidateConnectedOwner(client);

        var envelope = CaptureIpcProtocol.CreateEnvelope("Ping", "internal", new { });
        await CaptureIpcProtocol.WriteFrameAsync(client, CaptureIpcProtocol.Serialize(envelope), cts.Token);
        var frame = await CaptureIpcProtocol.ReadFrameAsync(server, cts.Token);
        Assert.NotNull(frame);
        Assert.Equal(envelope.MessageId, CaptureIpcProtocol.ParseEnvelope(frame!).MessageId);

        await CaptureIpcProtocol.WriteFrameAsync(server,
            CaptureIpcProtocol.CreateResponse(envelope.MessageId, "Accepted"), cts.Token);
        var responseFrame = await CaptureIpcProtocol.ReadFrameAsync(client, cts.Token);
        Assert.NotNull(responseFrame);
        Assert.Equal("Accepted", CaptureIpcProtocol.ParseResponse(responseFrame!).Status);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void CreateServer_FailsClosedWhenPipeNameIsAlreadyTaken()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pipeName = "Gannet.Capture.Test." + Guid.NewGuid().ToString("N");
        using var first = CaptureIpcProtocol.CreateServer(pipeName);

        Assert.Throws<Win32Exception>(() => CaptureIpcProtocol.CreateServer(pipeName));
    }

    [Fact]
    public void SetSiteRuleEnvelope_RoundTripsObjectPayload()
    {
        var envelope = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new
        {
            site = "example.com",
            rule = "block"
        });

        var parsed = CaptureIpcProtocol.ParseEnvelope(CaptureIpcProtocol.Serialize(envelope));

        Assert.Equal("SetSiteRule", parsed.Type);
        Assert.Equal(JsonValueKind.Object, parsed.Payload.ValueKind);
        Assert.Equal("example.com", parsed.Payload.GetProperty("site").GetString());
        Assert.Equal("block", parsed.Payload.GetProperty("rule").GetString());
    }

    [Fact]
    public void SetSiteRuleEnvelope_RejectsNonObjectPayload()
    {
        var envelope = CaptureIpcProtocol.CreateEnvelope("SetSiteRule", "chromium", new[] { "example.com" });

        var error = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.ParseEnvelope(CaptureIpcProtocol.Serialize(envelope)));
        Assert.Equal("ERR_INVALID_ENVELOPE", error.ReasonCode);
    }

    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("sub.domain.example.com", "sub.domain.example.com")]
    [InlineData("xn--bcher-kva.example", "xn--bcher-kva.example")]
    [InlineData("localhost", "localhost")]
    [InlineData("Example.COM.", "example.com")]
    [InlineData("  SUB.Example.Org.  ", "sub.example.org")]
    public void NormalizeSiteHost_AcceptsValidHostnames(string input, string expected)
    {
        Assert.Equal(expected, CaptureIpcProtocol.NormalizeSiteHost(input));
    }

    [Fact]
    public void NormalizeSiteHost_AcceptsBoundaryLengths()
    {
        var label63 = new string('a', 63);
        Assert.Equal(label63, CaptureIpcProtocol.NormalizeSiteHost(label63));

        // 63 + 1 + 63 + 1 + 63 + 1 + 61 = 253
        var host253 = $"{label63}.{label63}.{label63}.{new string('b', 61)}";
        Assert.Equal(253, host253.Length);
        Assert.Equal(host253, CaptureIpcProtocol.NormalizeSiteHost(host253));
        Assert.Equal(host253, CaptureIpcProtocol.NormalizeSiteHost(host253 + "."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/path")]
    [InlineData("example.com/path")]
    [InlineData("example.com:8080")]
    [InlineData("example.com?query=1")]
    [InlineData("example.com#frag")]
    [InlineData("user@example.com")]
    [InlineData("exa mple.com")]
    [InlineData("example%2ecom")]
    [InlineData("example..com")]
    [InlineData("example.com..")]
    [InlineData(".example.com")]
    [InlineData("-bad.example.com")]
    [InlineData("bad-.example.com")]
    [InlineData("example.-bad.com")]
    [InlineData("bücher.example")]
    [InlineData("kelvin\u212A.example")]
    public void NormalizeSiteHost_RejectsInvalidHostnames(string? input)
    {
        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.NormalizeSiteHost(input));
        Assert.Equal("ERR_INVALID_PAYLOAD", error.ReasonCode);
    }

    [Fact]
    public void NormalizeSiteHost_RejectsOversizedLabelAndTotalLength()
    {
        var label64 = new string('a', 64);
        var labelError = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.NormalizeSiteHost($"{label64}.com"));
        Assert.Equal("ERR_INVALID_PAYLOAD", labelError.ReasonCode);

        var label63 = new string('a', 63);
        var host254 = $"{label63}.{label63}.{label63}.{new string('b', 62)}";
        Assert.Equal(254, host254.Length);
        var totalError = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.NormalizeSiteHost(host254));
        Assert.Equal("ERR_INVALID_PAYLOAD", totalError.ReasonCode);
    }

    [Theory]
    [InlineData("allow", "allow")]
    [InlineData("block", "block")]
    [InlineData("Block ", "block")]
    [InlineData("  ALLOW\t", "allow")]
    public void NormalizeSiteRule_AcceptsCanonicalValues(string input, string expected)
    {
        Assert.Equal(expected, CaptureIpcProtocol.NormalizeSiteRule(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("deny")]
    [InlineData("true")]
    [InlineData("allow-all")]
    public void NormalizeSiteRule_RejectsInvalidValues(string? input)
    {
        var error = Assert.Throws<CaptureProtocolException>(() => CaptureIpcProtocol.NormalizeSiteRule(input));
        Assert.Equal("ERR_INVALID_PAYLOAD", error.ReasonCode);
    }

    [Fact]
    public void CreateResponse_WithNullPayload_OmitsPayloadFieldByteIdentically()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var withoutArg = CaptureIpcProtocol.CreateResponse(id, "Accepted", null);
        var withNullArg = CaptureIpcProtocol.CreateResponse(id, "Accepted", null, null);
        var legacyExpected = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            protocolVersion = CaptureIpcProtocol.ProtocolVersion,
            inReplyTo = id,
            status = "Accepted",
            reasonCode = (string?)null
        }));

        Assert.Equal(legacyExpected, withoutArg);
        Assert.Equal(withoutArg, withNullArg);
        Assert.DoesNotContain("\"payload\"", Encoding.UTF8.GetString(withoutArg), StringComparison.Ordinal);

        var parsed = CaptureIpcProtocol.ParseResponse(withoutArg);
        Assert.Null(parsed.Payload);
    }

    [Fact]
    public void CreateResponse_WithObjectPayload_RoundTrips()
    {
        var id = Guid.NewGuid();
        var payload = JsonSerializer.SerializeToElement(new
        {
            totalSpeedBytesPerSec = 1024L,
            activeCount = 2,
            capabilities = new { liveSpeed = true }
        });

        var frame = CaptureIpcProtocol.CreateResponse(id, "Accepted", null, payload);
        var parsed = CaptureIpcProtocol.ParseResponse(frame);

        Assert.Equal(id, parsed.InReplyTo);
        Assert.Equal("Accepted", parsed.Status);
        Assert.True(parsed.Payload.HasValue);
        Assert.Equal(JsonValueKind.Object, parsed.Payload.Value.ValueKind);
        Assert.Equal(1024L, parsed.Payload.Value.GetProperty("totalSpeedBytesPerSec").GetInt64());
        Assert.Equal(2, parsed.Payload.Value.GetProperty("activeCount").GetInt32());
        Assert.True(parsed.Payload.Value.GetProperty("capabilities").GetProperty("liveSpeed").GetBoolean());
    }

    [Fact]
    public void CreateResponse_RejectsNonObjectOrOversizedPayload()
    {
        var id = Guid.NewGuid();
        var arrayPayload = JsonSerializer.SerializeToElement(new[] { 1, 2, 3 });
        var kindError = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.CreateResponse(id, "Accepted", null, arrayPayload));
        Assert.Equal("ERR_INVALID_PAYLOAD", kindError.ReasonCode);

        var oversizedPayload = JsonSerializer.SerializeToElement(new
        {
            data = new string('x', CaptureIpcProtocol.MaxResponsePayloadBytes)
        });
        var sizeError = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.CreateResponse(id, "Accepted", null, oversizedPayload));
        Assert.Equal("ERR_INVALID_PAYLOAD", sizeError.ReasonCode);
    }

    [Fact]
    public void ParseResponse_AcceptsExplicitNullPayload()
    {
        var frame = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            protocolVersion = CaptureIpcProtocol.ProtocolVersion,
            inReplyTo = Guid.NewGuid(),
            status = "Accepted",
            reasonCode = (string?)null,
            payload = (object?)null
        }));

        var parsed = CaptureIpcProtocol.ParseResponse(frame);
        Assert.Null(parsed.Payload);
    }

    [Theory]
    [InlineData("[1,2,3]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    [InlineData("true")]
    public void ParseResponse_RejectsNonObjectPayload(string payloadLiteral)
    {
        var id = Guid.NewGuid();
        var json = $"{{\"protocolVersion\":1,\"inReplyTo\":\"{id}\",\"status\":\"Accepted\",\"payload\":{payloadLiteral}}}";

        var error = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));
        Assert.Equal("ERR_INVALID_RESPONSE", error.ReasonCode);
    }

    [Fact]
    public void ParseResponse_RejectsOversizedPayloadText()
    {
        var id = Guid.NewGuid();
        var bigValue = new string('a', CaptureIpcProtocol.MaxResponsePayloadBytes);
        var json = $"{{\"protocolVersion\":1,\"inReplyTo\":\"{id}\",\"status\":\"Accepted\",\"payload\":{{\"v\":\"{bigValue}\"}}}}";

        var error = Assert.Throws<CaptureProtocolException>(() =>
            CaptureIpcProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));
        Assert.Equal("ERR_INVALID_RESPONSE", error.ReasonCode);
    }

    private sealed class TrackingStream(byte[] data) : MemoryStream(data)
    {
        public int TotalBytesRead { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            TotalBytesRead += read;
            return read;
        }
    }
}
