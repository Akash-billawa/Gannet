using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class DownloadResponseValidatorTests : IDisposable
{
    private readonly string _tempDir;

    public DownloadResponseValidatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "gannet_val_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public void IsProxyError_DetectsBurpSuiteInvalidClientRequest()
    {
        var burpHtml = @"<html>
<head><title>Burp Suite</title></head>
<body>
<p>Invalid client request received: First line of request did not contain an absolute URL - try enabling invisible proxy support.</p>
</body>
</html>";

        var isProxy = DownloadResponseValidator.IsProxyError(burpHtml, out var reason);
        Assert.True(isProxy);
        Assert.NotNull(reason);
        Assert.Contains("Burp Suite", reason);
    }

    [Fact]
    public void IsProxyError_DetectsFiddlerError()
    {
        var fiddlerHtml = "<html><body>[Fiddler] The connection to 'target.example' failed.</body></html>";
        var isProxy = DownloadResponseValidator.IsProxyError(fiddlerHtml, out var reason);
        Assert.True(isProxy);
        Assert.NotNull(reason);
        Assert.Contains("Fiddler", reason);
    }

    [Fact]
    public void IsProxyError_DetectsSquidError()
    {
        var squidHtml = "<html><body>Squid: The following error was encountered while trying to retrieve the URL</body></html>";
        var isProxy = DownloadResponseValidator.IsProxyError(squidHtml, out var reason);
        Assert.True(isProxy);
        Assert.NotNull(reason);
        Assert.Contains("Squid", reason);
    }

    [Fact]
    public void IsProxyError_DetectsHtml502BadGateway()
    {
        var gateway502 = "<!DOCTYPE html><html><head><title>502 Bad Gateway</title></head><body><h1>502 Bad Gateway</h1><hr><center>nginx</center></body></html>";
        var isProxy = DownloadResponseValidator.IsProxyError(gateway502, out var reason);
        Assert.True(isProxy);
        Assert.NotNull(reason);
        Assert.Contains("Gateway error", reason);
    }

    [Fact]
    public void IsProxyError_DetectsHtml504GatewayTimeout()
    {
        var gateway504 = "<!DOCTYPE html><html><head><title>504 Gateway Time-out</title></head><body><h1>504 Gateway Time-out</h1></body></html>";
        var isProxy = DownloadResponseValidator.IsProxyError(gateway504, out var reason);
        Assert.True(isProxy);
        Assert.NotNull(reason);
        Assert.Contains("Gateway error", reason);
    }

    [Fact]
    public void IsProxyError_AllowsCleanContent()
    {
        var cleanHtml = "<!DOCTYPE html><html><head><title>Welcome</title></head><body><h1>Welcome to Gannet</h1></body></html>";
        var isProxy = DownloadResponseValidator.IsProxyError(cleanHtml, out var reason);
        Assert.False(isProxy);
        Assert.Null(reason);
    }

    [Fact]
    public void IsHtmlErrorForBinary_RejectsHtmlForJpeg()
    {
        var htmlContent = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Error loading image</body></html>");
        var isError = DownloadResponseValidator.IsHtmlErrorForBinary("welcome-to-IPFS.jpg", "text/html", htmlContent, out var reason);
        Assert.True(isError);
        Assert.NotNull(reason);
        Assert.Contains("HTML error page instead of the requested binary file", reason);
    }

    [Fact]
    public void IsHtmlErrorForBinary_RejectsHtmlForPdf()
    {
        var htmlContent = Encoding.UTF8.GetBytes("<html><head><title>404 Not Found</title></head><body>Resource was deleted</body></html>");
        var isError = DownloadResponseValidator.IsHtmlErrorForBinary("report.pdf", "text/html", htmlContent, out var reason);
        Assert.True(isError);
        Assert.NotNull(reason);
    }

    [Fact]
    public void IsHtmlErrorForBinary_PreservesLegitimateHtmlFile()
    {
        var htmlContent = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head><title>Documentation</title></head><body><p>Legitimate documentation page</p></body></html>");
        var isError = DownloadResponseValidator.IsHtmlErrorForBinary("index.html", "text/html", htmlContent, out var reason);
        // Legitimate HTML download must NOT be rejected
        Assert.False(isError);
        Assert.Null(reason);
    }

    [Fact]
    public void ValidateDownloadedFile_RejectsBurpErrorFile()
    {
        var filePath = Path.Combine(_tempDir, "QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq");
        var burpHtml = @"<html>
<head><title>Burp Suite</title></head>
<body>
<p>Invalid client request received: First line of request did not contain an absolute URL - try enabling invisible proxy support.</p>
</body>
</html>";
        File.WriteAllText(filePath, burpHtml);

        var valid = DownloadResponseValidator.ValidateDownloadedFile(filePath, Path.GetFileName(filePath), "Other", out var error);
        Assert.False(valid);
        Assert.NotNull(error);
        Assert.Contains("Burp Suite", error);
    }

    [Fact]
    public void ValidateDownloadedFile_RejectsEmptyFile()
    {
        var filePath = Path.Combine(_tempDir, "empty.bin");
        File.WriteAllBytes(filePath, Array.Empty<byte>());

        var valid = DownloadResponseValidator.ValidateDownloadedFile(filePath, "empty.bin", "Other", out var error);
        Assert.False(valid);
        Assert.Equal("Downloaded file is empty (0 bytes).", error);
    }

    [Fact]
    public void ValidateDownloadedFile_AcceptsValidBinaryContent()
    {
        var filePath = Path.Combine(_tempDir, "photo.jpg");
        // JPEG magic header: FF D8 FF E0
        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };
        File.WriteAllBytes(filePath, jpegBytes);

        var valid = DownloadResponseValidator.ValidateDownloadedFile(filePath, "photo.jpg", "Images", out var error);
        Assert.True(valid);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateDownloadedFile_AcceptsValidHtmlFile()
    {
        var filePath = Path.Combine(_tempDir, "manual.html");
        File.WriteAllText(filePath, "<!DOCTYPE html><html><body><h1>Gannet Manual</h1></body></html>");

        var valid = DownloadResponseValidator.ValidateDownloadedFile(filePath, "manual.html", "Documents", out var error);
        Assert.True(valid);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateHttpResponse_Rejects502BadGateway()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.BadGateway);
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "file.zip", out var error);
        Assert.False(valid);
        Assert.Contains("502 Bad Gateway", error);
    }

    [Fact]
    public void ValidateHttpResponse_Rejects504GatewayTimeout()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "file.zip", out var error);
        Assert.False(valid);
        Assert.Contains("504 Gateway Timeout", error);
    }

    [Fact]
    public void ValidateHttpResponse_Rejects404NotFound()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.NotFound);
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "file.zip", out var error);
        Assert.False(valid);
        Assert.Contains("404 Not Found", error);
    }

    [Fact]
    public void ValidateHttpResponse_Rejects400BadRequest()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.BadRequest);
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "file.zip", out var error);
        Assert.False(valid);
        Assert.Contains("400 Bad Request", error);
    }

    [Fact]
    public void ValidateHttpResponse_Accepts200OkForBinary()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.OK);
        res.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "photo.jpg", out var error);
        Assert.True(valid);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateHttpResponse_RejectsHtmlResponseWhenBinaryExpected()
    {
        using var res = new HttpResponseMessage(HttpStatusCode.OK);
        res.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/html");
        var valid = DownloadResponseValidator.ValidateHttpResponse(res, "archive.zip", out var error);
        Assert.False(valid);
        Assert.Contains("returned text/html instead of requested .zip file", error);
    }
}
