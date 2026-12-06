using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Gannet.Shell.Tests;

public class InlinePreviewTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public int CallCount { get; private set; }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(_responder(request));
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            throw new HttpRequestException("simulated network failure");
        }
    }

    [Theory]
    [InlineData("a.pdf", true)]
    [InlineData("a.TXT", true)]
    [InlineData("a.md", true)]
    [InlineData("a.log", true)]
    [InlineData("a.rtf", true)]
    [InlineData("a.png", true)]
    [InlineData("a.jpg", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.bmp", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.GIF", true)]
    [InlineData("a.mp3", true)]
    [InlineData("a.wav", true)]
    [InlineData("a.flac", true)]
    [InlineData("a.ogg", true)]
    [InlineData("a.m4a", true)]
    [InlineData("a.aac", true)]
    [InlineData("a.opus", true)]
    [InlineData("a.mp4", true)]
    [InlineData("a.mkv", true)]
    [InlineData("a.avi", true)]
    [InlineData("a.mov", true)]
    [InlineData("a.webm", true)]
    [InlineData("a.m4v", true)]
    [InlineData("a.svg", false)]
    [InlineData("a.html", false)]
    [InlineData("a.htm", false)]
    [InlineData("a.js", false)]
    [InlineData("a.exe", false)]
    [InlineData("a.apk", false)]
    [InlineData("a.dmg", false)]
    [InlineData("a.deb", false)]
    [InlineData("a.torrent", false)]
    [InlineData("a.unknown", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupported_ClassifiesExtensionsSafely(string? fileName, bool expected)
    {
        Assert.Equal(expected, InlinePreview.IsSupported(fileName));
    }

    [Fact]
    public async Task FetchAsync_NonHttpUrl_ReturnsErrorWithoutTouchingNetwork()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("must not be called"));
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "file:///C:/x.pdf", "x.pdf", 1024);

        Assert.False(result.Available);
        Assert.NotNull(result.Error);
        Assert.Contains("http(s)", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task FetchAsync_TotalSizeExceedsMaxBytes_ReturnsUnavailableWithoutNetwork()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("must not be called"));
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(
            http,
            "https://example.com/big.txt",
            "big.txt",
            InlinePreview.MaxBytes + 1);

        Assert.False(result.Available);
        Assert.NotNull(result.Error);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("hello\r\n\tworld", "hello\r\n\tworld")]
    [InlineData("a\0b\u0007c\u001Bd", "a b c d")]
    public void SanitizeText_HandlesControlCharsAndNull(string? input, string expected)
    {
        Assert.Equal(expected, InlinePreview.SanitizeText(input));
    }

    [Fact]
    public void SanitizeText_TruncatesToMaxTextChars_AndCollapsesExcessBlankLines()
    {
        var manyBlankLines = "top\n\n\n\n\n\n\nbottom";
        var collapsed = InlinePreview.SanitizeText(manyBlankLines);
        Assert.Equal("top\n\n\n\nbottom", collapsed);

        var oversized = new string('x', InlinePreview.MaxTextChars + 500);
        var truncated = InlinePreview.SanitizeText(oversized);
        Assert.Equal(InlinePreview.MaxTextChars, truncated.Length);
    }

    [Fact]
    public async Task FetchAsync_PdfWithPagesCount_ReturnsPdfMetadata()
    {
        var pdfBytes = Encoding.ASCII.GetBytes(
            "%PDF-1.7\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n" +
            "2 0 obj << /Type /Pages /Kids [3 0 R] /Count 12 >> endobj\n");
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(pdfBytes)
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/doc.pdf", "doc.pdf", pdfBytes.Length);

        Assert.True(result.Available);
        Assert.Equal(InlinePreviewKind.PdfMetadata, result.Kind);
        Assert.Equal("PDF 1.7, 12 page(s) (metadata only; pages are not rendered)", result.Text);
    }

    [Fact]
    public async Task FetchAsync_PdfWithoutCount_ReturnsUnavailableCountMessage()
    {
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.5\n1 0 obj << /Type /Catalog >> endobj\n");
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(pdfBytes)
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/doc.pdf", "doc.pdf", pdfBytes.Length);

        Assert.True(result.Available);
        Assert.Equal(InlinePreviewKind.PdfMetadata, result.Kind);
        Assert.Equal("PDF document (page count unavailable)", result.Text);
    }

    [Fact]
    public async Task FetchAsync_PdfWithInvalidHeader_ReturnsUnavailable()
    {
        var badBytes = Encoding.ASCII.GetBytes("NOT-A-PDF");
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(badBytes)
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/bad.pdf", "bad.pdf", badBytes.Length);

        Assert.False(result.Available);
    }

    [Fact]
    public async Task FetchAsync_MediaFile_ReturnsMediaMetadataWithoutNetworkCall()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("must not fetch media"));
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/clip.mp4", "clip.mp4", 2048);

        Assert.True(result.Available);
        Assert.Equal(InlinePreviewKind.MediaMetadata, result.Kind);
        Assert.Equal("Audio/Video file, 2048 bytes. Media playback is not previewed.", result.Text);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task FetchAsync_LargeImage_DecodesFreezesAndDownscalesTo1024()
    {
        var pngBytes = CreateSolidPng(1500, 500);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(pngBytes)
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/wide.png", "wide.png", pngBytes.Length);

        Assert.True(result.Available);
        Assert.Equal(InlinePreviewKind.Image, result.Kind);
        var bmp = Assert.IsAssignableFrom<BitmapSource>(result.Image);
        Assert.True(bmp.IsFrozen);
        Assert.True(bmp.PixelWidth <= 1024);
        Assert.True(bmp.PixelHeight <= 1024);
    }

    [Fact]
    public async Task FetchAsync_ResponseExceedingMaxBytesHeader_Refuses()
    {
        var handler = new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[16])
            };
            resp.Content.Headers.ContentLength = InlinePreview.MaxBytes + 1;
            return resp;
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/a.png", "a.png", 1024);

        Assert.False(result.Available);
    }

    [Fact]
    public async Task FetchAsync_HandlerException_IsCaughtIntoAvailableFalse()
    {
        var handler = new ThrowingHandler();
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/note.txt", "note.txt", 100);

        Assert.False(result.Available);
        Assert.NotNull(result.Error);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task FetchAsync_TextUsesReplacementFallbackAndCapsRead()
    {
        var raw = new byte[] { (byte)'o', (byte)'k', 0xFF, (byte)'\0', (byte)'!' };
        var handler = new StubHandler(_ =>
        {
            var content = new ByteArrayContent(raw);
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var http = new HttpClient(handler);

        var result = await InlinePreview.FetchAsync(http, "https://example.com/log.txt", "log.txt", raw.Length);

        Assert.True(result.Available);
        Assert.Equal(InlinePreviewKind.Text, result.Kind);
        Assert.Equal("ok\uFFFD !", result.Text);
    }

    private static byte[] CreateSolidPng(int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
