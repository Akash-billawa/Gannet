using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class IpfsGatewayResolverTests
{
    [Theory]
    [InlineData("ipfs://bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq", "bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq", "")]
    [InlineData("ipfs://QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco/wiki/index.html", "QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco", "/wiki/index.html")]
    [InlineData("ipns://k51qzi5uqu5dl11b5hqd3", "k51qzi5uqu5dl11b5hqd3", "")]
    [InlineData("https://ipfs.io/ipfs/QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco/image.png", "QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco", "/image.png")]
    [InlineData("https://cloudflare-ipfs.com/ipfs/bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq", "bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq", "")]
    public void IsIpfs_IdentifiesValidIpfsUris(string url, string expectedCid, string expectedSubpath)
    {
        var isIpfs = IpfsGatewayResolver.IsIpfs(new Uri(url), out var cid, out var subpath);
        Assert.True(isIpfs);
        Assert.Equal(expectedCid, cid);
        Assert.Equal(expectedSubpath, subpath);
    }

    [Theory]
    [InlineData("https://google.com/search?q=ipfs")]
    [InlineData("https://github.com/ipfs/kubo/releases")]
    [InlineData("ftp://ftp.gnu.org/gnu/emacs/")]
    [InlineData("file:///C:/Users/test/file.iso")]
    public void IsIpfs_RejectsNonIpfsUrls(string url)
    {
        var isIpfs = IpfsGatewayResolver.IsIpfs(new Uri(url), out var cid, out var subpath);
        Assert.False(isIpfs);
        Assert.Null(cid);
        Assert.Null(subpath);
    }

    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    [Fact]
    public async Task ResolveAsync_IpfsWithSubpath_ResolvesGatewayAndMetadata()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new ByteArrayContent(new byte[100]);
            res.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            res.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = "bitcoin_whitepaper.pdf"
            };
            res.Content.Headers.ContentLength = 184_292L;
            res.Headers.AcceptRanges.Add("bytes");
            return res;
        }));

        var ipfsUri = new Uri("ipfs://bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq/bitcoin_whitepaper.pdf");
        var resolution = await DownloadResolver.ResolveAsync(client, ipfsUri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.True(resolution.IsIpfs);
        Assert.Equal("bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq", resolution.IpfsCid);
        Assert.Equal("bitcoin_whitepaper.pdf", resolution.FileName);
        Assert.Equal(184_292L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("IPFS content resolved", resolution.Diagnostic);
        Assert.Contains("/ipfs/bafybeic56t3qa3n6ng37qw2af2gfzn6xn6j2c4x6a3m57sqb752v2y36tq/bitcoin_whitepaper.pdf", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolveAsync_IpfsBareCid_DerivesDefaultFilenameAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new ByteArrayContent(new byte[50]);
            res.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            res.Content.Headers.ContentLength = 2_048_000L;
            res.Headers.AcceptRanges.Add("bytes");
            return res;
        }));

        var ipfsUri = new Uri("ipfs://QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco");
        var resolution = await DownloadResolver.ResolveAsync(client, ipfsUri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.True(resolution.IsIpfs);
        Assert.Equal("QmXoypizjW3WknFiJnKLwHCnL72vedxjQkDDP1mXWo6uco", resolution.IpfsCid);
        Assert.StartsWith("ipfs_QmXoypizjW3WknFi", resolution.FileName);
        Assert.Equal(2_048_000L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
    }

    [Fact]
    public void IsIpfs_PreservesCaseForCidV0_QmSg()
    {
        var url = "ipfs://QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq";
        var isIpfs = IpfsGatewayResolver.IsIpfs(new Uri(url), out var cid, out var subpath);

        Assert.True(isIpfs);
        // Strict Base58btc case preservation - must NOT be lowercased to qmsg...
        Assert.Equal("QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq", cid);
        Assert.Equal("", subpath);
    }

    [Fact]
    public void IsIpfs_PreservesCaseAndSubpath_WelcomeJpg()
    {
        var url = "ipfs://bafybeicn7i3soqdgr7dwnrwytgq4zxy7a5jpkizrvhm5mv6bgjd32wm3q4/welcome-to-IPFS.jpg";
        var isIpfs = IpfsGatewayResolver.IsIpfs(new Uri(url), out var cid, out var subpath);

        Assert.True(isIpfs);
        Assert.Equal("bafybeicn7i3soqdgr7dwnrwytgq4zxy7a5jpkizrvhm5mv6bgjd32wm3q4", cid);
        Assert.Equal("/welcome-to-IPFS.jpg", subpath);

        var defaultName = IpfsGatewayResolver.DeriveDefaultFileName(cid!, subpath);
        Assert.Equal("welcome-to-IPFS.jpg", defaultName);
    }

    [Theory]
    [InlineData("ipfs://QmShort")] // Too short for CIDv0 (needs 46 chars)
    [InlineData("ipfs://QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ800")] // Contains 0 (invalid Base58)
    [InlineData("ipfs://QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8II")] // Contains I (invalid Base58)
    [InlineData("ipfs://")]
    public void IsIpfs_RejectsMalformedCids(string malformed)
    {
        var isIpfs = IpfsGatewayResolver.IsIpfs(new Uri(malformed), out var cid, out var subpath);
        Assert.False(isIpfs);
        Assert.Null(cid);
    }

    [Fact]
    public void PublicGateways_DoesNotContainLocalhostOrPort8080()
    {
        foreach (var gw in IpfsGatewayResolver.PublicGateways)
        {
            Assert.DoesNotContain("127.0.0.1", gw);
            Assert.DoesNotContain("localhost", gw);
            Assert.DoesNotContain(":8080", gw);
        }
    }

    [Fact]
    public async Task ResolveAsync_RejectsGatewayReturningBurpProxyError()
    {
        // Simulate a scenario where a gateway returns Burp error HTML
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            var burpHtml = @"<html><head><title>Burp Suite</title></head><body>Invalid client request received: First line of request did not contain an absolute URL - try enabling invisible proxy support.</body></html>";
            res.Content = new StringContent(burpHtml, Encoding.UTF8, new MediaTypeHeaderValue("text/html"));
            return res;
        }));

        var ipfsUri = new Uri("ipfs://QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq");
        var resolution = await DownloadResolver.ResolveAsync(client, ipfsUri);

        // When all probed gateways return proxy error HTML, ResolveAsync falls back to primary gateway
        // rather than adopting the proxy error URL
        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.True(resolution.IsIpfs);
        Assert.Equal("QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq", resolution.IpfsCid);
        Assert.StartsWith("https://ipfs.io/ipfs/QmSgvgwxZGaBLqkGyWemEDqikCqU52XxsYLKtdy3vGZ8uq", resolution.FinalUrl);
        Assert.DoesNotContain("127.0.0.1", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolveAsync_RejectsGatewayReturningHtmlForBinarySubpath()
    {
        // Simulate a gateway returning HTML for an image subpath
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new StringContent("<html><body>404 Not Found</body></html>", Encoding.UTF8, new MediaTypeHeaderValue("text/html"));
            return res;
        }));

        var ipfsUri = new Uri("ipfs://bafybeicn7i3soqdgr7dwnrwytgq4zxy7a5jpkizrvhm5mv6bgjd32wm3q4/welcome-to-IPFS.jpg");
        var resolution = await DownloadResolver.ResolveAsync(client, ipfsUri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.True(resolution.IsIpfs);
        Assert.Equal("welcome-to-IPFS.jpg", resolution.FileName);
        // Verified fallback to primary gateway
        Assert.StartsWith("https://ipfs.io/ipfs/bafybeicn7i3soqdgr7dwnrwytgq4zxy7a5jpkizrvhm5mv6bgjd32wm3q4/welcome-to-IPFS.jpg", resolution.FinalUrl);
    }
}
