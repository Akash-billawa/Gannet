using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class BrowserStreamServerTests
{
    [Fact]
    public async Task StreamOpenPushFinishAndDownload_DeliversFullPayloadWithoutPrematureEnd()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-bs-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            CaptureItem? captured = null;
            using var server = new BrowserStreamServer(item => captured = item, tempRoot);
            var metaJson = File.ReadAllText(Path.Combine(tempRoot, "stream-bridge.json"));
            using var metaDoc = JsonDocument.Parse(metaJson);
            var port = metaDoc.RootElement.GetProperty("port").GetInt32();
            var bridgeToken = metaDoc.RootElement.GetProperty("token").GetString()!;

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var openReq = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/open");
            openReq.Headers.TryAddWithoutValidation("X-Gannet-Bridge-Token", bridgeToken);
            openReq.Content = new StringContent(JsonSerializer.Serialize(new
            {
                url = "blob:https://chatgpt.com/test-report",
                name = "Report_Updated.docx",
                fileSize = 186438,
                mime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                referrer = "https://chatgpt.com/",
                source = "browser"
            }), Encoding.UTF8, "application/json");

            using var openResp = await http.SendAsync(openReq);
            Assert.Equal(HttpStatusCode.OK, openResp.StatusCode);
            using var openDoc = JsonDocument.Parse(await openResp.Content.ReadAsStringAsync());
            var pushUrl = openDoc.RootElement.GetProperty("pushUrl").GetString()!;
            var finishUrl = openDoc.RootElement.GetProperty("finishUrl").GetString()!;
            var pushToken = openDoc.RootElement.GetProperty("token").GetString()!;
            Assert.NotNull(captured);
            Assert.StartsWith($"http://127.0.0.1:{port}/download/", captured!.StreamBridgeUrl, StringComparison.Ordinal);

            var payload = new byte[186438];
            for (var i = 0; i < payload.Length; i++) payload[i] = (byte)(i & 0xff);

            // Start reader concurrently before chunks arrive (same as DownloadManager).
            var downloadTask = http.GetByteArrayAsync(captured.StreamBridgeUrl);

            // Push in two chunks via X-Gannet-Stream-Token.
            for (var offset = 0; offset < payload.Length; offset += 128 * 1024)
            {
                var len = Math.Min(128 * 1024, payload.Length - offset);
                using var pushReq = new HttpRequestMessage(HttpMethod.Post, pushUrl);
                pushReq.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", pushToken);
                pushReq.Content = new ByteArrayContent(payload, offset, len);
                pushReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                using var pushResp = await http.SendAsync(pushReq);
                Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);
            }

            using var finReq = new HttpRequestMessage(HttpMethod.Post, finishUrl);
            finReq.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", pushToken);
            finReq.Content = new StringContent("{\"error\":null}", Encoding.UTF8, "application/json");
            using var finResp = await http.SendAsync(finReq);
            Assert.Equal(HttpStatusCode.OK, finResp.StatusCode);

            var downloaded = await downloadTask;
            Assert.Equal(payload, downloaded);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task FinishedZeroByteStream_ReturnsBadGatewayInsteadOfEmpty200WithContentLength()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-bs-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            CaptureItem? captured = null;
            using var server = new BrowserStreamServer(item => captured = item, tempRoot);
            using var metaDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(tempRoot, "stream-bridge.json")));
            var port = metaDoc.RootElement.GetProperty("port").GetInt32();
            var bridgeToken = metaDoc.RootElement.GetProperty("token").GetString()!;

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            using var openReq = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/open");
            openReq.Headers.TryAddWithoutValidation("X-Gannet-Bridge-Token", bridgeToken);
            openReq.Content = new StringContent(JsonSerializer.Serialize(new
            {
                url = "blob:https://chatgpt.com/empty",
                name = "Report_Updated.docx",
                fileSize = 186438,
                mime = "application/octet-stream",
                referrer = "https://chatgpt.com/",
                source = "browser"
            }), Encoding.UTF8, "application/json");

            using var openResp = await http.SendAsync(openReq);
            using var openDoc = JsonDocument.Parse(await openResp.Content.ReadAsStringAsync());
            var finishUrl = openDoc.RootElement.GetProperty("finishUrl").GetString()!;
            var pushToken = openDoc.RootElement.GetProperty("token").GetString()!;

            using var finReq = new HttpRequestMessage(HttpMethod.Post, finishUrl);
            finReq.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", pushToken);
            finReq.Content = new StringContent("{\"error\":null}", Encoding.UTF8, "application/json");
            using var finResp = await http.SendAsync(finReq);
            Assert.Equal(HttpStatusCode.OK, finResp.StatusCode);

            using var dlResp = await http.GetAsync(captured!.StreamBridgeUrl);
            Assert.Equal(HttpStatusCode.BadGateway, dlResp.StatusCode);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
