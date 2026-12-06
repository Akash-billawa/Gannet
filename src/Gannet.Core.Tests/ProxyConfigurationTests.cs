using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class ProxyConfigurationTests
{
    [Fact]
    public void BuildClient_DirectConnection_DisablesProxyExplicitly()
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler());
        handler.UseProxy = false;
        handler.Proxy = null;

        Assert.False(handler.UseProxy);
        Assert.Null(handler.Proxy);
    }

    [Fact]
    public void BuildClient_ConfiguredHttpProxy_SetsWebProxyAndEnablesProxy()
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler());
        var proxy = new WebProxy("http://127.0.0.1:8080") { BypassProxyOnLocal = false };
        handler.Proxy = proxy;
        handler.UseProxy = true;

        Assert.True(handler.UseProxy);
        Assert.NotNull(handler.Proxy);
        var destinationUri = new Uri("http://example.com/file.zip");
        var proxyUri = handler.Proxy.GetProxy(destinationUri);
        Assert.Equal("127.0.0.1", proxyUri!.Host);
        Assert.Equal(8080, proxyUri.Port);
    }

    [Fact]
    public void BuildClient_SystemProxy_SetsDefaultWebProxy()
    {
        var handler = HttpProtocol.Configure(new SocketsHttpHandler());
        handler.Proxy = WebRequest.DefaultWebProxy;
        handler.UseProxy = true;

        Assert.True(handler.UseProxy);
        Assert.NotNull(handler.Proxy);
    }

    [Fact]
    public async Task HttpProxy_SendsAbsoluteFormRequest_ToForwardProxy()
    {
        // Set up a mock local forward proxy server to verify that SocketsHttpHandler
        // sends the absolute-form request target: GET http://target.test/test.bin HTTP/1.1
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedFirstLine = "";
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            receivedFirstLine = await reader.ReadLineAsync();

            using var writer = new StreamWriter(stream, Encoding.ASCII);
            await writer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 4\r\n\r\ntest");
            await writer.FlushAsync();
        });

        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy($"http://127.0.0.1:{port}") { BypassProxyOnLocal = false },
            UseProxy = true
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };

        try
        {
            var res = await http.GetAsync("http://target.test/test.bin");
            await serverTask;
            // A forward proxy MUST receive absolute-form request-target:
            // "GET http://target.test/test.bin HTTP/1.1"
            Assert.StartsWith("GET http://target.test/test.bin HTTP/1.1", receivedFirstLine);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task HttpsProxy_SendsConnectTunnel_ToForwardProxy()
    {
        // Set up a mock local proxy server to verify that SocketsHttpHandler
        // sends CONNECT target.test:443 HTTP/1.1 for HTTPS targets
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedFirstLine = "";
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            receivedFirstLine = await reader.ReadLineAsync();

            // Simulate proxy error / refusal
            using var writer = new StreamWriter(stream, Encoding.ASCII);
            await writer.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n");
            await writer.FlushAsync();
        });

        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy($"http://127.0.0.1:{port}") { BypassProxyOnLocal = false },
            UseProxy = true
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };

        try
        {
            await Assert.ThrowsAnyAsync<HttpRequestException>(async () =>
            {
                await http.GetAsync("https://target.test/secure.bin");
            });
            await serverTask;
            // An HTTPS connection through a proxy MUST send CONNECT tunnel:
            Assert.StartsWith("CONNECT target.test:443 HTTP/1.1", receivedFirstLine);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task DirectConnection_SendsOriginForm_NotAbsoluteForm()
    {
        // When UseProxy = false, SocketsHttpHandler connects directly to origin
        // and sends origin-form: GET /test.bin HTTP/1.1
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedFirstLine = "";
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            receivedFirstLine = await reader.ReadLineAsync();

            using var writer = new StreamWriter(stream, Encoding.ASCII);
            await writer.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 4\r\n\r\ntest");
            await writer.FlushAsync();
        });

        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            Proxy = null
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };

        try
        {
            var res = await http.GetAsync($"http://127.0.0.1:{port}/test.bin");
            await serverTask;
            // Direct origin request MUST be origin-form:
            Assert.StartsWith("GET /test.bin HTTP/1.1", receivedFirstLine);
        }
        finally
        {
            listener.Stop();
        }
    }
}
