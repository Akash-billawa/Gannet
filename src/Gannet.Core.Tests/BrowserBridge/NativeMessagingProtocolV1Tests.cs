using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Gannet.Core.BrowserBridge;
using Xunit;

namespace Gannet.Core.Tests.BrowserBridge;

public class NativeMessagingProtocolV1Tests
{
    private static MemoryStream Frame(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)bytes.Length);
        var stream = new MemoryStream();
        stream.Write(header);
        stream.Write(bytes);
        stream.Position = 0;
        return stream;
    }

    private static MemoryStream RawLength(uint length)
    {
        var stream = new MemoryStream();
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, length);
        stream.Write(header);
        stream.Position = 0;
        return stream;
    }

    private static string FrameJson(NativeMessageType type, string url, DateTimeOffset timestamp)
        => JsonSerializer.Serialize(new
        {
            protocolVersion = 1,
            type = type.ToString(),
            requestId = "req-1",
            timestampUtc = timestamp.ToString("O"),
            payload = new { url }
        });

    [Fact]
    public async Task RoundTripsAllCanonicalMessageTypes()
    {
        foreach (var type in Enum.GetValues<NativeMessageType>())
        {
            var envelope = new NativeMessageEnvelopeV1(1, type, "req-" + type,
                DateTimeOffset.UtcNow,
                JsonDocument.Parse("""{"ok":true}""").RootElement.Clone());
            var stream = new MemoryStream();
            await new NativeMessagingProtocolV1().WriteFrameAsync(stream, envelope);
            stream.Position = 0;
            var parsed = await new NativeMessagingProtocolV1().ReadFrameAsync(stream);
            Assert.Equal(type, parsed.Type);
            Assert.Equal("req-" + type, parsed.RequestId);
            Assert.Equal(JsonValueKind.Object, parsed.Payload.ValueKind);
        }
    }

    [Theory]
    [InlineData(0u, "ERR_EMPTY_FRAME")]
    [InlineData(262_145u, "ERR_FRAME_TOO_LARGE")]
    [InlineData(0x7FFFFFFFu, "ERR_FRAME_TOO_LARGE")]
    public async Task RejectsIllegalLengthsBeforeAllocating(uint length, string code)
    {
        var error = await Assert.ThrowsAsync<NativeProtocolException>(
            () => new NativeMessagingProtocolV1().ReadFrameAsync(RawLength(length)));
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task RejectsUnknownVersionTypeSchemeSsrfAndStaleTimestamps()
    {
        var clock = new ManualTimeProvider();
        var protocol = new NativeMessagingProtocolV1(clock);
        var now = clock.GetUtcNow();

        async Task<string> Code(string json)
        {
            try { await protocol.ReadFrameAsync(Frame(json)); return "OK"; }
            catch (NativeProtocolException ex) { return ex.Code; }
        }

        Assert.Equal("ERR_UNSUPPORTED_VERSION",
            await Code(FrameJson(NativeMessageType.Ping, "https://example.com", now).Replace("\"protocolVersion\":1", "\"protocolVersion\":2")));
        Assert.Equal("ERR_UNKNOWN_TYPE",
            await Code("""{"protocolVersion":1,"type":"ExecuteShell","requestId":"r","timestampUtc":"2026-11-26T12:00:00.0000000+00:00","payload":{}}"""));
        Assert.Equal("ERR_MISSING_REQUEST_ID",
            await Code("""{"protocolVersion":1,"type":"Ping","requestId":"","timestampUtc":"2026-11-26T12:00:00.0000000+00:00","payload":{}}"""));
        Assert.Equal("ERR_FORBIDDEN_SCHEME", await Code(FrameJson(NativeMessageType.CaptureDownload, "file:///C:/secret.txt", now)));
        Assert.Equal("ERR_SSRF_BLOCKED", await Code(FrameJson(NativeMessageType.CaptureDownload, "http://169.254.169.254/latest/meta-data", now)));
        Assert.Equal("ERR_STALE_TIMESTAMP", await Code(FrameJson(NativeMessageType.Ping, "https://example.com", now.AddSeconds(-61))));
        Assert.Equal("ERR_STALE_TIMESTAMP", await Code(FrameJson(NativeMessageType.Ping, "https://example.com", now.AddSeconds(61))));
    }

    [Fact]
    public async Task HandshakeDeadlineIs1500MsAndQueueCapsAt50()
    {
        var clock = new ManualTimeProvider();
        var protocol = new NativeMessagingProtocolV1(clock);
        var never = new TaskCompletionSource().Task;

        var waiting = protocol.WaitForHandshakeAsync(never);
        var advance = Task.Run(() =>
        {
            for (var i = 0; i < 20; i++) { Thread.Sleep(10); clock.Advance(TimeSpan.FromMilliseconds(200)); }
        });
        var error = await Assert.ThrowsAsync<NativeProtocolException>(() => waiting);
        await advance;
        Assert.Equal("ERR_HANDSHAKE_TIMEOUT", error.Code);

        for (var i = 0; i < 50; i++)
            Assert.True(protocol.TryEnqueue(new NativeMessageEnvelopeV1(1, NativeMessageType.Ping,
                "r" + i, clock.GetUtcNow())));
        Assert.False(protocol.TryEnqueue(new NativeMessageEnvelopeV1(1, NativeMessageType.Ping,
            "overflow", clock.GetUtcNow())));
        Assert.Equal(50, protocol.PendingCount);
        Assert.NotNull(protocol.TryDequeue());
        Assert.Equal(49, protocol.PendingCount);
    }
}
