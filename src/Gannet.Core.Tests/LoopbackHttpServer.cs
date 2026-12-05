using System.Net;
using System.Text.RegularExpressions;

namespace Gannet.Core.Tests;

public sealed class LoopbackHttpServer : IDisposable
{
    private static readonly Regex RangeRegex = new(@"^bytes\s*=\s*(\d+)\s*-?\s*(\d*)$", RegexOptions.Compiled);

    private readonly int _seed;
    private readonly long _contentLength;
    private readonly bool _supportRange;
    private readonly double _chunkDelayMs;
    private readonly string? _contentDisposition;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    public HttpListener Listener { get; }
    public Uri Url { get; }
    public string ETag { get; }
    public System.Collections.Concurrent.ConcurrentQueue<System.Collections.Specialized.NameValueCollection> ReceivedHeaders { get; } = new();

    public LoopbackHttpServer(long contentLength, int seed, bool supportRange = true, double chunkDelayMs = 0,
        string? contentDisposition = null)
    {
        _contentLength = contentLength;
        _seed = seed;
        _supportRange = supportRange;
        _chunkDelayMs = chunkDelayMs;
        _contentDisposition = contentDisposition;
        ETag = $"\"seed{seed}-{contentLength}\"";

        Listener = LoopbackListenerBinder.Bind("download/", out var prefix);
        Url = new Uri($"{prefix}file.bin");
        _loop = ListenerLoopAsync();
    }

    private static int FindFreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }

    private async Task ListenerLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await Listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                return;
            }
            _ = Task.Run(() => WriteResponseAsync(ctx), _cts.Token);
        }
    }

    private async Task WriteResponseAsync(HttpListenerContext ctx)
    {
        try
        {
            ReceivedHeaders.Enqueue(ctx.Request.Headers);
            if (ctx.Request.HttpMethod != "HEAD" && ctx.Request.HttpMethod != "GET")
            {
                ctx.Response.StatusCode = 405;
                ctx.Response.Close();
                return;
            }

            var isHead = ctx.Request.HttpMethod == "HEAD";
            long start = 0;
            long end = _contentLength - 1;
            var isPartial = false;

            var rangeHeader = ctx.Request.Headers["Range"];
            if (_supportRange && !string.IsNullOrEmpty(rangeHeader))
            {
                var m = RangeRegex.Match(rangeHeader);
                if (m.Success)
                {
                    start = long.Parse(m.Groups[1].Value);
                    if (!string.IsNullOrEmpty(m.Groups[2].Value))
                    {
                        end = Math.Min(long.Parse(m.Groups[2].Value), _contentLength - 1);
                    }
                    isPartial = true;
                }
            }

            if (start >= _contentLength || start > end)
            {
                ctx.Response.StatusCode = 416;
                ctx.Response.Headers[HttpResponseHeader.ContentType] = "application/octet-stream";
                ctx.Response.Close();
                return;
            }

            var length = end - start + 1;
            ctx.Response.StatusCode = isPartial ? 206 : 200;
            ctx.Response.ContentLength64 = isHead ? _contentLength : length;
            ctx.Response.Headers[HttpResponseHeader.ContentType] = "application/octet-stream";
            ctx.Response.Headers[HttpResponseHeader.AcceptRanges] = _supportRange ? "bytes" : "none";
            ctx.Response.Headers[HttpResponseHeader.ETag] = ETag;
            if (!string.IsNullOrEmpty(_contentDisposition))
            {
                ctx.Response.Headers["Content-Disposition"] = _contentDisposition;
            }
            if (isPartial)
            {
                ctx.Response.Headers[HttpResponseHeader.ContentRange] = $"bytes {start}-{end}/{_contentLength}";
            }

            if (isHead)
            {
                ctx.Response.Close();
                return;
            }

            // one instance per request: concurrent handlers must never share the scratch buffer
            var scratch = new byte[64 << 10];
            var written = 0L;
            var position = start;
            while (written < length)
            {
                var chunk = (int)Math.Min(scratch.Length, length - written);
                TestContent.Fill(scratch, 0, chunk, _seed, position);
                await ctx.Response.OutputStream.WriteAsync(scratch, 0, chunk);
                position += chunk;
                written += chunk;
                if (_chunkDelayMs > 0)
                {
                    await Task.Delay((int)_chunkDelayMs);
                }
            }
            ctx.Response.OutputStream.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            Listener.Stop();
        }
        catch { }
        try
        {
            _loop.Wait(1000);
        }
        catch { }
    }
}
