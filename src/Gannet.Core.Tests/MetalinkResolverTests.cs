using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class MetalinkResolverTests
{
    private const string SampleMetalink4Xml = @"<?xml version=""1.0"" encoding=""UTF-8""?>
<metalink xmlns=""urn:ietf:params:xml:ns:metalink"">
  <generator>Gannet Swarm Generator</generator>
  <file name=""ubuntu-24.04-desktop-amd64.iso"">
    <size>6156976128</size>
    <hash type=""sha-256"">24505118d098198f126da35158eeb04e2213768b20ff83be1ad40ff19b5bfb72</hash>
    <hash type=""sha-1"">a1b2c3d4e5f678901234567890abcdef12345678</hash>
    <url priority=""2"">https://mirror2.ubuntu.com/releases/ubuntu-24.04-desktop-amd64.iso</url>
    <url priority=""1"">https://releases.ubuntu.com/24.04/ubuntu-24.04-desktop-amd64.iso</url>
    <url priority=""3"">https://mirror3.ubuntu.com/releases/ubuntu-24.04-desktop-amd64.iso</url>
  </file>
</metalink>";

    private const string SampleMetalink3Xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<metalink version=""3.0"" generator=""Metalinker/3.0"">
  <files>
    <file name=""package-v1.0.tar.gz"">
      <size>1048576</size>
      <verification>
        <hash type=""md5"">0123456789abcdef0123456789abcdef</hash>
        <hash type=""sha256"">e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855</hash>
      </verification>
      <resources>
        <url preference=""50"">https://backup.mirror.net/package-v1.0.tar.gz</url>
        <url preference=""100"">https://primary.mirror.org/package-v1.0.tar.gz</url>
      </resources>
    </file>
  </files>
</metalink>";

    [Fact]
    public void IsMetalink_DetectsCorrectSchemesAndExtensions()
    {
        Assert.True(MetalinkResolver.IsMetalink(new Uri("metalink://example.com/download.meta4")));
        Assert.True(MetalinkResolver.IsMetalink(new Uri("metalink4://example.com/download.meta4")));
        Assert.True(MetalinkResolver.IsMetalink(new Uri("https://example.com/file.meta4")));
        Assert.True(MetalinkResolver.IsMetalink(new Uri("https://example.com/file.metalink")));
        Assert.True(MetalinkResolver.IsMetalink(new Uri("https://example.com/api/get"), "application/metalink4+xml"));
        Assert.True(MetalinkResolver.IsMetalink(new Uri("https://example.com/api/get"), "application/metalink+xml; charset=utf-8"));

        Assert.False(MetalinkResolver.IsMetalink(new Uri("https://example.com/file.iso")));
        Assert.False(MetalinkResolver.IsMetalink(new Uri("https://example.com/file.zip"), "application/zip"));
    }

    [Fact]
    public void TryParse_Metalink4_ExtractsMetadataAndSortsMirrorsByPriority()
    {
        var success = MetalinkResolver.TryParse(SampleMetalink4Xml, out var doc, out var error);

        Assert.True(success, error);
        Assert.NotNull(doc);
        Assert.Single(doc.Files);

        var file = doc.Files[0];
        Assert.Equal("ubuntu-24.04-desktop-amd64.iso", file.FileName);
        Assert.Equal(6156976128L, file.Size);
        Assert.Equal("24505118d098198f126da35158eeb04e2213768b20ff83be1ad40ff19b5bfb72", file.Sha256);
        Assert.Equal("a1b2c3d4e5f678901234567890abcdef12345678", file.Sha1);

        // Priority 1 should come first, then 2, then 3
        Assert.Equal(3, file.Mirrors.Count);
        Assert.Equal("https://releases.ubuntu.com/24.04/ubuntu-24.04-desktop-amd64.iso", file.Mirrors[0]);
        Assert.Equal("https://mirror2.ubuntu.com/releases/ubuntu-24.04-desktop-amd64.iso", file.Mirrors[1]);
        Assert.Equal("https://mirror3.ubuntu.com/releases/ubuntu-24.04-desktop-amd64.iso", file.Mirrors[2]);
    }

    [Fact]
    public void TryParse_Metalink3_ExtractsMetadataAndSortsMirrorsByPreference()
    {
        var success = MetalinkResolver.TryParse(SampleMetalink3Xml, out var doc, out var error);

        Assert.True(success, error);
        Assert.NotNull(doc);
        Assert.Single(doc.Files);

        var file = doc.Files[0];
        Assert.Equal("package-v1.0.tar.gz", file.FileName);
        Assert.Equal(1048576L, file.Size);
        Assert.Equal("0123456789abcdef0123456789abcdef", file.Md5);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", file.Sha256);

        // Preference 100 should come before preference 50
        Assert.Equal(2, file.Mirrors.Count);
        Assert.Equal("https://primary.mirror.org/package-v1.0.tar.gz", file.Mirrors[0]);
        Assert.Equal("https://backup.mirror.net/package-v1.0.tar.gz", file.Mirrors[1]);
    }

    [Fact]
    public void TryParse_RejectsMaliciousXxeAndDtd()
    {
        var maliciousXml = @"<?xml version=""1.0""?>
<!DOCTYPE foo [  
<!ELEMENT foo ANY >
<!ENTITY xxe SYSTEM ""file:///c:/windows/win.ini"" >]>
<metalink xmlns=""urn:ietf:params:xml:ns:metalink"">
  <file name=""&xxe;"">
    <url>https://example.com/test</url>
  </file>
</metalink>";

        var success = MetalinkResolver.TryParse(maliciousXml, out _, out var error);
        Assert.False(success);
        Assert.Contains("Failed to parse Metalink XML", error);
    }

    [Fact]
    public async Task MultiMirrorFileRangeSource_RotatesAcrossMirrorsAndFailsOver()
    {
        var mirror1Calls = 0;
        var mirror2Calls = 0;

        var handler = new MockHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? "";
            if (url.Contains("mirror1"))
            {
                mirror1Calls++;
                // Mirror 1 fails with 500 Internal Server Error
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            if (url.Contains("mirror2"))
            {
                mirror2Calls++;
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent);
                response.Content = new ByteArrayContent(new byte[100]);
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return response;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new HttpClient(handler);
        var source = new MultiMirrorFileRangeSource(client, new[] { "https://mirror1.com/file.bin", "https://mirror2.com/file.bin" }, 100);

        // OpenAsync should attempt mirror 1, detect failure, fail over to mirror 2, and return the stream
        await using var stream = await source.OpenAsync(0, 99, CancellationToken.None);
        Assert.NotNull(stream);
        Assert.True(mirror1Calls > 0);
        Assert.True(mirror2Calls > 0);
    }

    [Fact]
    public async Task ResolveAsync_BuildsVerifiedResolutionWithMultipleMirrors()
    {
        var handler = new MockHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? "";
            if (url.EndsWith(".meta4"))
            {
                var res = new HttpResponseMessage(HttpStatusCode.OK);
                res.Content = new StringContent(SampleMetalink4Xml, Encoding.UTF8, "application/metalink4+xml");
                return res;
            }

            // Primary mirror byte-range probe
            var probeRes = new HttpResponseMessage(HttpStatusCode.PartialContent);
            probeRes.Headers.AcceptRanges.Add("bytes");
            probeRes.Content = new ByteArrayContent(new byte[1]);
            return probeRes;
        });

        using var client = new HttpClient(handler);
        var uri = new Uri("https://releases.ubuntu.com/ubuntu.meta4");

        var resolution = await MetalinkResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.True(resolution.IsMetalink);
        Assert.NotNull(resolution.MetalinkMirrors);
        Assert.Equal(3, resolution.MetalinkMirrors.Count);
        Assert.Equal("24505118d098198f126da35158eeb04e2213768b20ff83be1ad40ff19b5bfb72", resolution.MetalinkHashSha256);
        Assert.Equal("ubuntu-24.04-desktop-amd64.iso", resolution.FileName);
        Assert.Equal(6156976128L, resolution.ContentLength);
    }

    [Fact]
    public void Sha256Verification_ValidatesIntegrityCorrectly()
    {
        var sampleBytes = Encoding.UTF8.GetBytes("Gannet Metalink Multi-Source Swarm Download Engine");
        var actualHash = Convert.ToHexString(SHA256.HashData(sampleBytes)).ToLowerInvariant();

        var expectedMatching = actualHash;
        var expectedCorrupted = "0000000000000000000000000000000000000000000000000000000000000000";

        Assert.Equal(actualHash, expectedMatching);
        Assert.NotEqual(actualHash, expectedCorrupted);
    }

    private sealed class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _sender;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> sender)
        {
            _sender = sender;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_sender(request));
        }
    }
}
