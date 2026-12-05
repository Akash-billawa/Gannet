using System.Net;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class UpdateCheckerTests
{
    [Fact]
    public async Task EmptyOrMissingFeedUrl_ReturnsNotConfiguredWithoutAnyHttpCall()
    {
        using var http = new HttpClient(new CaptureHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK)));

        foreach (var input in new[] { (string?)null, "", "   " })
        {
            var result = await UpdateChecker.CheckAsync(input, "1.0.0", http);
            Assert.Equal(UpdateCheckKind.NotConfigured, result.Kind);
        }
    }

    [Fact]
    public async Task InvalidSchemeOrHost_ReturnsErrorWithoutNetworkCall()
    {
        using var http = new HttpClient(new CaptureHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK)));

        foreach (var url in new[] { "ftp://x/y.json", "file:///etc/passwd", "not a url" })
        {
            var result = await UpdateChecker.CheckAsync(url, "1.0.0", http);
            Assert.Equal(UpdateCheckKind.Error, result.Kind);
            Assert.Contains("http", result.Error);
        }
    }

    [Fact]
    public async Task GitHubReleaseJson_NewerTagMeansUpdateAvailable()
    {
        const string body =
            """{"tag_name":"v1.4.0","body":"shiny new things\n","html_url":"https://example.com/release"}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/releases/latest", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Available, result.Kind);
        Assert.Equal("1.4.0", result.Version);
        Assert.Equal("shiny new things", result.Notes);
        Assert.Equal("https://example.com/release", result.Url);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task PlainVersionKeys_AreAcceptedToo()
    {
        const string body = """{"version":"1.4.0","notes":"plain shape"}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/x.json", "1.2.0", http);

        Assert.Equal(UpdateCheckKind.Available, result.Kind);
        Assert.Equal("1.4.0", result.Version);
    }

    [Theory]
    [InlineData("v1.0.0")]
    [InlineData("1.0.0")]
    [InlineData("1.0")]
    [InlineData("v1.0.0+build.7")]
    public async Task EqualOrOlderTag_YieldsUpToDate(string tag)
    {
        var body = $$"""{"tag_name":"{{tag}}","body":"meh","html_url":"https://example.com"}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.UpToDate, result.Kind);
        Assert.Equal("1.0.0", result.Version);
    }

    [Fact]
    public async Task MalformedTag_YieldsError()
    {
        const string body = """{"tag_name":"not-a-version"}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("not a recognizable version", result.Error);
    }

    [Fact]
    public async Task MissingTag_YieldsError()
    {
        const string body = """{"count":3}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("version tag", result.Error);
    }

    [Fact]
    public async Task InvalidJson_YieldsError()
    {
        const string body = "this is not json at all";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("invalid JSON", result.Error);
    }

    [Fact]
    public async Task NonSuccessStatus_YieldsErrorWithoutParsing()
    {
        using var http = new HttpClient(new CaptureHandler(
            _ => Respond(HttpStatusCode.InternalServerError, "broken")));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("HTTP 500", result.Error);
    }

    [Fact]
    public async Task OversizeAdvertisedBody_IsRejectedBeforeReading()
    {
        var content = new ByteArrayContent(new byte[UpdateChecker.MaxFeedBytes + 1])
        {
            Headers = { ContentLength = UpdateChecker.MaxFeedBytes + 1 }
        };
        using var http = new HttpClient(new CaptureHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        var result = await UpdateChecker.CheckAsync("https://example.com/huge.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("larger", result.Error);
    }

    [Fact]
    public async Task OversizeStreamedBody_IsCapped()
    {
        var content = new ByteArrayContent(new byte[UpdateChecker.MaxFeedBytes + 1024]);
        content.Headers.ContentLength = null;
        using var http = new HttpClient(new CaptureHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        var result = await UpdateChecker.CheckAsync("https://example.com/huge.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("larger", result.Error);
    }

    [Fact]
    public async Task NetworkFailure_YieldsError()
    {
        using var http = new HttpClient(new CaptureHandler(
            _ => throw new HttpRequestException("connection refused")));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Error, result.Kind);
        Assert.Contains("couldn't check", result.Error);
    }

    [Fact]
    public async Task NoExtraHeaders_AreSent()
    {
        const string body = """{"tag_name":"v2.0.0","html_url":"https://example.com"}""";
        using var handler = new CaptureHandler(_ => Respond(HttpStatusCode.OK, body));
        using var http = new HttpClient(handler);

        await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        var request = handler.LastRequest!;
        Assert.Null(request.Headers.Authorization);
        Assert.Null(request.Headers.IfModifiedSince);
        Assert.DoesNotContain("Referer", request.Headers.Select(h => h.Key),
            StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            Assert.DoesNotContain("x-requested-with", header.Key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cookie", header.Key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("authorization", header.Key, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task PreReleaseTagIsTreatedAsReleased_ForComparison()
    {
        const string body = """{"tag_name":"v1.1.0-beta.2","html_url":"https://example.com"}""";
        using var http = new HttpClient(new CaptureHandler(_ => Respond(HttpStatusCode.OK, body)));

        var result = await UpdateChecker.CheckAsync("https://example.com/feed.json", "1.0.0", http);

        Assert.Equal(UpdateCheckKind.Available, result.Kind);
        Assert.Equal("1.1.0", result.Version);
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
        new(status)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
        };

    private sealed class CaptureHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(respond(request));
        }
    }
}
