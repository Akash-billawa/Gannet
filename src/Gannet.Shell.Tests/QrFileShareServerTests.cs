using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class QrFileShareServerTests
{
    [Fact]
    public async Task RegisterFileAndGet_ServesExactBytesAndExpectedHeaders()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-test-{Guid.NewGuid():N}.bin");
        var payload = new byte[150 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 251);
        }

        await File.WriteAllBytesAsync(tempFile, payload);
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var url = server.RegisterFile(tempFile, "clip-test.mp4");

            Assert.StartsWith($"http://127.0.0.1:{server.Port}/", url, StringComparison.Ordinal);
            Assert.Equal(url, server.RegisterFile(tempFile, "clip-test.mp4"));

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var response = await http.GetAsync(url);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(payload.Length, response.Content.Headers.ContentLength);
            Assert.Equal("video/mp4", response.Content.Headers.ContentType?.MediaType);

            var contentDisposition = response.Content.Headers.GetValues("Content-Disposition").Single();
            Assert.Contains("clip-test.mp4", contentDisposition, StringComparison.Ordinal);

            var downloaded = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal(payload, downloaded);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task UnknownToken_ReturnsNotFound()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-404-{Guid.NewGuid():N}.mp4");
        await File.WriteAllBytesAsync(tempFile, new byte[] { 1, 2, 3, 4 });
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            _ = server.RegisterFile(tempFile, "video.mp4");

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var response = await http.GetAsync($"http://127.0.0.1:{server.Port}/00000000000000000000000000000000/1/video.mp4");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task HeadRequest_ReturnsOkWithContentLengthAndEmptyBody()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-head-{Guid.NewGuid():N}.mp4");
        var payload = new byte[] { 10, 20, 30, 40, 50, 60 };
        await File.WriteAllBytesAsync(tempFile, payload);
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var url = server.RegisterFile(tempFile, "preview.mp4");

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await http.SendAsync(req);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(payload.Length, response.Content.Headers.ContentLength);
            var body = await response.Content.ReadAsByteArrayAsync();
            Assert.Empty(body);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task PostMethod_ReturnsMethodNotAllowedWithAllowHeader()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-405-{Guid.NewGuid():N}.mp4");
        await File.WriteAllBytesAsync(tempFile, new byte[] { 1, 2, 3 });
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var url = server.RegisterFile(tempFile, "video.mp4");

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            using var response = await http.SendAsync(req);

            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Contains("GET", response.Content.Headers.Allow);
            Assert.Contains("HEAD", response.Content.Headers.Allow);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void CanShareRow_EnforcesStateFileAndUrlShareabilityRules()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-row-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 1, 2, 3 });
        try
        {
            var youtubeCompleted = new DownloadRow
            {
                State = DownloadState.Completed,
                StreamType = "youtube",
                Url = "https://www.youtube.com/watch?v=abc",
                TargetPath = tempFile
            };
            Assert.True(QrFileShareServer.CanShareRow(youtubeCompleted));

            var plainHttpCompleted = new DownloadRow
            {
                State = DownloadState.Completed,
                StreamType = "",
                Url = "https://example.com/x",
                TargetPath = tempFile
            };
            Assert.False(QrFileShareServer.CanShareRow(plainHttpCompleted));

            var missingFile = new DownloadRow
            {
                State = DownloadState.Completed,
                StreamType = "youtube",
                Url = "https://www.youtube.com/watch?v=abc",
                TargetPath = tempFile + ".missing"
            };
            Assert.False(QrFileShareServer.CanShareRow(missingFile));

            var runningRow = new DownloadRow
            {
                State = DownloadState.Running,
                StreamType = "youtube",
                Url = "https://www.youtube.com/watch?v=abc",
                TargetPath = tempFile
            };
            Assert.False(QrFileShareServer.CanShareRow(runningRow));
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task Dispose_StopsAcceptingConnections()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-dispose-{Guid.NewGuid():N}.mp4");
        await File.WriteAllBytesAsync(tempFile, new byte[] { 7, 8, 9 });
        try
        {
            var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var url = server.RegisterFile(tempFile, "clip.mp4");

            server.Dispose();
            server.Dispose();

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(url));
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task HealthEndpoint_ReturnsOkMarkerAndExactBodyForGetAndHead()
    {
        using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });

        var healthUrl = $"http://127.0.0.1:{server.Port}{server.HealthPath}?check=1";
        using var getResponse = await http.GetAsync(healthUrl);

        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        Assert.Equal("ok", getResponse.Headers.GetValues("X-Gannet-Share").Single());
        Assert.Equal(16, getResponse.Content.Headers.ContentLength);
        Assert.Equal("text/plain", getResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal("gannet-health-ok", await getResponse.Content.ReadAsStringAsync());

        using var headRequest = new HttpRequestMessage(HttpMethod.Head, healthUrl);
        using var headResponse = await http.SendAsync(headRequest);

        Assert.Equal(HttpStatusCode.OK, headResponse.StatusCode);
        Assert.Equal("ok", headResponse.Headers.GetValues("X-Gannet-Share").Single());
        Assert.Equal(16, headResponse.Content.Headers.ContentLength);
        Assert.Empty(await headResponse.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task HealthEndpoint_WrongTokenReturnsNotFound()
    {
        using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });

        using var response = await http.GetAsync($"http://127.0.0.1:{server.Port}/00000000000000000000000000000000/__gannet_health");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void SetPublicBaseUrl_BeforeRegistration_UpdatesBaseUrlAndRegisterFileUrl()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-public-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 1, 2, 3, 4 });
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            Assert.False(server.IsPublic);
            Assert.Null(server.PublicBaseUrl);

            server.SetPublicBaseUrl("https://abc-1-2-3-4.free.pinggy.net/");

            Assert.True(server.IsPublic);
            Assert.Equal("https://abc-1-2-3-4.free.pinggy.net", server.PublicBaseUrl);

            var expectedToken = server.HealthPath.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
            Assert.Equal($"https://abc-1-2-3-4.free.pinggy.net/{expectedToken}", server.BaseUrl);

            var fileUrl = server.RegisterFile(tempFile, "clip.mp4");
            Assert.Equal($"https://abc-1-2-3-4.free.pinggy.net/{expectedToken}/1/clip.mp4", fileUrl);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void SetPublicBaseUrl_AfterRegistration_ThrowsInvalidOperationException()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-after-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 1, 2, 3 });
        try
        {
            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            _ = server.RegisterFile(tempFile, "clip.mp4");

            Assert.Throws<InvalidOperationException>(() => server.SetPublicBaseUrl("https://abc-1-2-3-4.free.pinggy.net"));
            Assert.False(server.IsPublic);
            Assert.Null(server.PublicBaseUrl);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }
}
