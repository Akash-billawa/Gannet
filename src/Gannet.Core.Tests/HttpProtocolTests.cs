using System.Net;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public class HttpProtocolTests
{
    [Fact]
    public void Configure_Client_PrefersHttp2WithFallback()
    {
        using var client = HttpProtocol.Configure(new HttpClient(new CaptureHandler()));

        Assert.Equal(HttpVersion.Version20, client.DefaultRequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, client.DefaultVersionPolicy);
    }

    [Fact]
    public void Configure_Handler_AllowsExtraHttp2Connections()
    {
        using var handler = HttpProtocol.Configure(new SocketsHttpHandler());

        Assert.True(handler.EnableMultipleHttp2Connections);
    }

    [Fact]
    public async Task Configure_Client_AppliesVersionToRequests()
    {
        var handler = new CaptureHandler();
        using var client = HttpProtocol.Configure(new HttpClient(handler));

        using var response = await client.GetAsync("https://example.invalid/file.bin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpVersion.Version20, handler.RequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, handler.RequestVersionPolicy);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Version? RequestVersion { get; private set; }
        public HttpVersionPolicy? RequestVersionPolicy { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestVersion = request.Version;
            RequestVersionPolicy = request.VersionPolicy;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([])
            });
        }
    }
}
