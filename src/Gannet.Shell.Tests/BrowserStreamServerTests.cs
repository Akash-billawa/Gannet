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

    private static async Task<(string PushUrl, string FinishUrl, string PushToken)> OpenSessionAsync(
        HttpClient http, string tempRoot, long fileSize, string url, string name = "sample.bin")
    {
        using var metaDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(tempRoot, "stream-bridge.json")));
        var port = metaDoc.RootElement.GetProperty("port").GetInt32();
        var bridgeToken = metaDoc.RootElement.GetProperty("token").GetString()!;

        using var openReq = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/open");
        openReq.Headers.TryAddWithoutValidation("X-Gannet-Bridge-Token", bridgeToken);
        openReq.Content = new StringContent(JsonSerializer.Serialize(new
        {
            url,
            name,
            fileSize,
            mime = "application/octet-stream",
            referrer = "https://chatgpt.com/",
            source = "browser"
        }), Encoding.UTF8, "application/json");

        using var openResp = await http.SendAsync(openReq);
        Assert.Equal(HttpStatusCode.OK, openResp.StatusCode);
        using var openDoc = JsonDocument.Parse(await openResp.Content.ReadAsStringAsync());
        return (
            openDoc.RootElement.GetProperty("pushUrl").GetString()!,
            openDoc.RootElement.GetProperty("finishUrl").GetString()!,
            openDoc.RootElement.GetProperty("token").GetString()!
        );
    }

    private static async Task PushAndFinishAsync(HttpClient http, string pushUrl, string finishUrl, string pushToken, byte[] payload)
    {
        using var pushReq = new HttpRequestMessage(HttpMethod.Post, pushUrl);
        pushReq.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", pushToken);
        pushReq.Content = new ByteArrayContent(payload);
        pushReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var pushResp = await http.SendAsync(pushReq);
        Assert.Equal(HttpStatusCode.OK, pushResp.StatusCode);

        using var finReq = new HttpRequestMessage(HttpMethod.Post, finishUrl);
        finReq.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", pushToken);
        finReq.Content = new StringContent("{\"error\":null}", Encoding.UTF8, "application/json");
        using var finResp = await http.SendAsync(finReq);
        Assert.Equal(HttpStatusCode.OK, finResp.StatusCode);
    }

    [Fact]
    public async Task CompletedSession_SupportsHeadRangeAndSatisfiableAndUnsatisfiableRanges()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-bs-range-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            CaptureItem? captured = null;
            using var server = new BrowserStreamServer(item => captured = item, tempRoot);
            var payload = new byte[128];
            for (var i = 0; i < payload.Length; i++) payload[i] = (byte)(i + 10);

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var (pushUrl, finishUrl, pushToken) = await OpenSessionAsync(
                http, tempRoot, payload.Length, "blob:https://chatgpt.com/range");

            await PushAndFinishAsync(http, pushUrl, finishUrl, pushToken, payload);
            var downloadUrl = captured!.StreamBridgeUrl;

            // (a) Range GET bytes=5-14 -> 206 + Content-Range + exact slice bytes
            using (var rangeReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
            {
                rangeReq.Headers.TryAddWithoutValidation("Range", "bytes=5-14");
                using var rangeResp = await http.SendAsync(rangeReq);
                Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
                Assert.Contains("bytes", rangeResp.Headers.AcceptRanges);
                Assert.Equal($"bytes 5-14/{payload.Length}", rangeResp.Content.Headers.ContentRange?.ToString());
                Assert.Equal(10, rangeResp.Content.Headers.ContentLength);
                var slice = await rangeResp.Content.ReadAsByteArrayAsync();
                Assert.Equal(payload[5..15], slice);
            }

            // (b) HEAD -> 200 + Accept-Ranges: bytes + Content-Length = total, no body
            using (var headReq = new HttpRequestMessage(HttpMethod.Head, downloadUrl))
            {
                using var headResp = await http.SendAsync(headReq);
                Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
                Assert.Contains("bytes", headResp.Headers.AcceptRanges);
                Assert.Equal(payload.Length, headResp.Content.Headers.ContentLength);
                Assert.Empty(await headResp.Content.ReadAsByteArrayAsync());
            }

            // Range HEAD -> 206 headers, no body
            using (var rangeHeadReq = new HttpRequestMessage(HttpMethod.Head, downloadUrl))
            {
                rangeHeadReq.Headers.TryAddWithoutValidation("Range", "bytes=5-14");
                using var rangeHeadResp = await http.SendAsync(rangeHeadReq);
                Assert.Equal(HttpStatusCode.PartialContent, rangeHeadResp.StatusCode);
                Assert.Contains("bytes", rangeHeadResp.Headers.AcceptRanges);
                Assert.Equal($"bytes 5-14/{payload.Length}", rangeHeadResp.Content.Headers.ContentRange?.ToString());
                Assert.Equal(10, rangeHeadResp.Content.Headers.ContentLength);
                Assert.Empty(await rangeHeadResp.Content.ReadAsByteArrayAsync());
            }

            // Suffix and open-ended ranges
            using (var suffixReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
            {
                suffixReq.Headers.TryAddWithoutValidation("Range", "bytes=-10");
                using var suffixResp = await http.SendAsync(suffixReq);
                Assert.Equal(HttpStatusCode.PartialContent, suffixResp.StatusCode);
                Assert.Equal($"bytes {payload.Length - 10}-{payload.Length - 1}/{payload.Length}",
                    suffixResp.Content.Headers.ContentRange?.ToString());
                Assert.Equal(payload[^10..], await suffixResp.Content.ReadAsByteArrayAsync());
            }

            using (var openEndReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
            {
                openEndReq.Headers.TryAddWithoutValidation("Range", "bytes=100-");
                using var openEndResp = await http.SendAsync(openEndReq);
                Assert.Equal(HttpStatusCode.PartialContent, openEndResp.StatusCode);
                Assert.Equal($"bytes 100-{payload.Length - 1}/{payload.Length}",
                    openEndResp.Content.Headers.ContentRange?.ToString());
                Assert.Equal(payload[100..], await openEndResp.Content.ReadAsByteArrayAsync());
            }

            // Multi-range / malformed -> ignored -> 200 full stream
            using (var multiReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
            {
                multiReq.Headers.TryAddWithoutValidation("Range", "bytes=0-5, 10-15");
                using var multiResp = await http.SendAsync(multiReq);
                Assert.Equal(HttpStatusCode.OK, multiResp.StatusCode);
                Assert.Contains("bytes", multiResp.Headers.AcceptRanges);
                Assert.Equal(payload, await multiResp.Content.ReadAsByteArrayAsync());
            }

            // (c) Range start >= total -> 416 with Content-Range: bytes */total, Content-Length: 0
            using (var badRangeReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl))
            {
                badRangeReq.Headers.TryAddWithoutValidation("Range", $"bytes={payload.Length}-{payload.Length + 10}");
                using var badRangeResp = await http.SendAsync(badRangeReq);
                Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, badRangeResp.StatusCode);
                Assert.Equal($"bytes */{payload.Length}", badRangeResp.Content.Headers.ContentRange?.ToString());
                Assert.Equal(0, badRangeResp.Content.Headers.ContentLength);
                Assert.Empty(await badRangeResp.Content.ReadAsByteArrayAsync());
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task IncompleteUnknownSizeSession_Preserves200AcceptRangesNoneFallback()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-bs-unknown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            CaptureItem? captured = null;
            using var server = new BrowserStreamServer(item => captured = item, tempRoot);
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var (pushUrl, finishUrl, pushToken) = await OpenSessionAsync(
                http, tempRoot, 0, "blob:https://chatgpt.com/unknown-size", "unknown.bin");

            // (d) Incomplete session with ExpectedSize=0: GET (even with Range) returns 200 + Accept-Ranges: none
            using var dlReq = new HttpRequestMessage(HttpMethod.Get, captured!.StreamBridgeUrl);
            dlReq.Headers.TryAddWithoutValidation("Range", "bytes=0-15");
            using var dlResp = await http.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
            Assert.Contains("none", dlResp.Headers.AcceptRanges);
            Assert.Null(dlResp.Content.Headers.ContentLength);

            var payload = new byte[] { 10, 20, 30, 40, 50 };
            await PushAndFinishAsync(http, pushUrl, finishUrl, pushToken, payload);
            Assert.Equal(payload, await dlResp.Content.ReadAsByteArrayAsync());
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
