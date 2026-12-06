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

public sealed class CloudStorageResolverTests
{
    [Theory]
    [InlineData("https://drive.google.com/file/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms/view", CloudStorageProvider.GoogleDrive)]
    [InlineData("https://drive.google.com/open?id=1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms", CloudStorageProvider.GoogleDrive)]
    [InlineData("https://drive.google.com/uc?id=1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms&export=download", CloudStorageProvider.GoogleDrive)]
    [InlineData("https://docs.google.com/document/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms/edit", CloudStorageProvider.GoogleDrive)]
    [InlineData("https://www.dropbox.com/s/abc123xyz456/Document.pdf?dl=0", CloudStorageProvider.Dropbox)]
    [InlineData("https://dropbox.com/scl/fi/abc123xyz456/Data.zip?rlkey=secret123&dl=0", CloudStorageProvider.Dropbox)]
    [InlineData("https://www.mediafire.com/file/abc123xyz/test_archive.zip/file", CloudStorageProvider.MediaFire)]
    [InlineData("https://mediafire.com/download/abc123xyz/test_archive.zip", CloudStorageProvider.MediaFire)]
    [InlineData("https://1drv.ms/u/s!AlPq9X-xyz123", CloudStorageProvider.OneDrive)]
    [InlineData("https://onedrive.live.com/?cid=123456&id=123456%21789&parId=root", CloudStorageProvider.OneDrive)]
    [InlineData("https://u.pcloud.link/publink/show?code=XZ9kQkXZ", CloudStorageProvider.PCloud)]
    [InlineData("https://pcloud.link/publink/show?code=kZX12345678", CloudStorageProvider.PCloud)]
    [InlineData("https://my.pcloud.com/publink/show?code=XZ9kQkXZ", CloudStorageProvider.PCloud)]
    public void IsSupported_RecognizesCloudProviders(string url, CloudStorageProvider expected)
    {
        var supported = CloudStorageResolver.IsSupported(new Uri(url), out var provider);
        Assert.True(supported);
        Assert.Equal(expected, provider);
    }

    [Theory]
    [InlineData("https://github.com/torvalds/linux/archive/refs/tags/v6.1.tar.gz")]
    [InlineData("https://download1234.mediafire.com/file.zip")]
    [InlineData("https://example.com/file.iso")]
    [InlineData("https://cdn.kernel.org/pub/linux/kernel/v6.x/linux-6.10.tar.xz")]
    public void IsSupported_RejectsNonCloudOrDirectUrls(string url)
    {
        var supported = CloudStorageResolver.IsSupported(new Uri(url), out var provider);
        Assert.False(supported);
        Assert.Equal(CloudStorageProvider.None, provider);
    }

    [Fact]
    public void ExtractGoogleDriveFileId_ExtractsValidIds()
    {
        var id1 = CloudStorageResolver.ExtractGoogleDriveFileId(
            new Uri("https://drive.google.com/file/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms/view?usp=sharing"));
        Assert.Equal("1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms", id1);

        var id2 = CloudStorageResolver.ExtractGoogleDriveFileId(
            new Uri("https://drive.google.com/open?id=1A2B3C4D5E6F7G8H9I0J1K2L3M4N"));
        Assert.Equal("1A2B3C4D5E6F7G8H9I0J1K2L3M4N", id2);

        var id3 = CloudStorageResolver.ExtractGoogleDriveFileId(
            new Uri("https://docs.google.com/spreadsheets/d/1A2B3C4D5E6F7G8H9I0J1K2L3M4N/edit#gid=0"));
        Assert.Equal("1A2B3C4D5E6F7G8H9I0J1K2L3M4N", id3);
    }

    [Fact]
    public void ExtractGoogleDriveConfirmedUrl_ExtractsFromForm()
    {
        var html = @"
            <html><body>
            <div>Google Drive can't scan this file for viruses.</div>
            <form id=""download-form"" action=""https://drive.usercontent.google.com/download"" method=""get"">
                <input type=""hidden"" name=""id"" value=""1A2B3C4D5E6F7G8H9I0J1K2L3M4N"">
                <input type=""hidden"" name=""export"" value=""download"">
                <input type=""hidden"" name=""confirm"" value=""t"">
                <input type=""hidden"" name=""uuid"" value=""c6e91f1a-b328-4e11-85b9-8e54e44e2ef3"">
                <button type=""submit"">Download anyway</button>
            </form>
            </body></html>";

        var url = CloudStorageResolver.ExtractGoogleDriveConfirmedUrl(html, "1A2B3C4D5E6F7G8H9I0J1K2L3M4N");
        Assert.NotNull(url);
        Assert.Contains("confirm=t", url);
        Assert.Contains("uuid=c6e91f1a-b328-4e11-85b9-8e54e44e2ef3", url);
        Assert.Contains("id=1A2B3C4D5E6F7G8H9I0J1K2L3M4N", url);
    }

    [Fact]
    public void ExtractGoogleDriveConfirmedUrl_ExtractsFromUcLink()
    {
        var html = @"
            <html><body>
            <a id=""uc-download-link"" href=""/uc?export=download&amp;confirm=xyz789&amp;id=1A2B3C4D5E6F7G8H9I0J1K2L3M4N"">Download anyway</a>
            </body></html>";

        var url = CloudStorageResolver.ExtractGoogleDriveConfirmedUrl(html, "1A2B3C4D5E6F7G8H9I0J1K2L3M4N");
        Assert.NotNull(url);
        Assert.Contains("confirm=xyz789", url);
        Assert.Contains("export=download", url);
    }

    [Fact]
    public void ExtractMediaFireDirectUrl_ExtractsFromButton()
    {
        var html = @"
            <div class=""download_link"">
                <a class=""input popsok"" aria-label=""Download file"" id=""downloadButton"" href=""https://download1592.mediafire.com/xyz987/abc123xyz/BigDataset.zip"">
                    Download (500 MB)
                </a>
            </div>";

        var directUrl = CloudStorageResolver.ExtractMediaFireDirectUrl(html);
        Assert.Equal("https://download1592.mediafire.com/xyz987/abc123xyz/BigDataset.zip", directUrl);
    }

    [Fact]
    public void ExtractDropboxFileName_ExtractsNameFromPath()
    {
        var name = CloudStorageResolver.ExtractDropboxFileName(
            new Uri("https://www.dropbox.com/s/12345abcdef/Financial_Forecast_2027.xlsx?dl=0"));
        Assert.Equal("Financial_Forecast_2027.xlsx", name);
    }

    // --- Mock DelegatingHandler integration tests ---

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
    public async Task ResolveGoogleDrive_DirectSmallFile_ResolvesMetadata()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new ByteArrayContent(new byte[100]);
            res.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            res.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = "TensorFlow_Model.zip"
            };
            res.Content.Headers.ContentLength = 52_428_800L;
            res.Headers.AcceptRanges.Add("bytes");
            return res;
        }));

        var uri = new Uri("https://drive.google.com/file/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms/view");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("TensorFlow_Model.zip", resolution.FileName);
        Assert.Equal(52_428_800L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("Google Drive", resolution.Diagnostic);
    }

    [Fact]
    public async Task ResolveGoogleDrive_LargeFileWithVirusWarning_BypassesAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("confirm=t"))
            {
                // Second request: confirmed file download
                var fileRes = new HttpResponseMessage(HttpStatusCode.OK);
                fileRes.RequestMessage = req;
                fileRes.Content = new ByteArrayContent(new byte[100]);
                fileRes.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-tar");
                fileRes.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "LargeDataset_Archive.tar.gz"
                };
                fileRes.Content.Headers.ContentLength = 2_147_483_648L; // 2 GB
                fileRes.Headers.AcceptRanges.Add("bytes");
                return fileRes;
            }

            // First request: Google Drive virus warning HTML page
            var html = @"
                <html><body>
                <form id=""download-form"" action=""https://drive.usercontent.google.com/download"" method=""get"">
                    <input type=""hidden"" name=""id"" value=""1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms"">
                    <input type=""hidden"" name=""export"" value=""download"">
                    <input type=""hidden"" name=""confirm"" value=""t"">
                    <input type=""hidden"" name=""uuid"" value=""session-abc-123"">
                    <button type=""submit"">Download anyway</button>
                </form>
                </body></html>";

            var htmlRes = new HttpResponseMessage(HttpStatusCode.OK);
            htmlRes.RequestMessage = req;
            htmlRes.Content = new StringContent(html, Encoding.UTF8, "text/html");
            return htmlRes;
        }));

        var uri = new Uri("https://drive.google.com/file/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OGvE2upms/view");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("LargeDataset_Archive.tar.gz", resolution.FileName);
        Assert.Equal(2_147_483_648L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("Google Drive", resolution.Diagnostic);
        Assert.Contains("confirm=t", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolveDropbox_DlZero_RewritesToDlOneAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new ByteArrayContent(new byte[50]);
            res.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            res.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = "Quarterly_Financial_Report.pdf"
            };
            res.Content.Headers.ContentLength = 12_500_000L;
            res.Headers.AcceptRanges.Add("bytes");
            return res;
        }));

        var uri = new Uri("https://www.dropbox.com/s/sample12345/Quarterly_Financial_Report.pdf?dl=0");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("Quarterly_Financial_Report.pdf", resolution.FileName);
        Assert.Equal(12_500_000L, resolution.ContentLength);
        Assert.Contains("Dropbox", resolution.Diagnostic);
        Assert.Contains("dl=1", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolveMediaFire_ExtractsDirectCdnLinkAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("download1000.mediafire.com"))
            {
                // Direct CDN probe
                var cdnRes = new HttpResponseMessage(HttpStatusCode.OK);
                cdnRes.RequestMessage = req;
                cdnRes.Content = new ByteArrayContent(new byte[50]);
                cdnRes.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
                cdnRes.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "ModPackage_v2.zip"
                };
                cdnRes.Content.Headers.ContentLength = 450_000_000L;
                cdnRes.Headers.AcceptRanges.Add("bytes");
                return cdnRes;
            }

            // MediaFire landing page HTML
            var html = @"
                <html><body>
                <a id=""downloadButton"" href=""https://download1000.mediafire.com/token123/abc456/ModPackage_v2.zip"">
                    Download File
                </a>
                </body></html>";

            var pageRes = new HttpResponseMessage(HttpStatusCode.OK);
            pageRes.RequestMessage = req;
            pageRes.Content = new StringContent(html, Encoding.UTF8, "text/html");
            return pageRes;
        }));

        var uri = new Uri("https://www.mediafire.com/file/abc456/ModPackage_v2.zip/file");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("ModPackage_v2.zip", resolution.FileName);
        Assert.Equal(450_000_000L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("MediaFire", resolution.Diagnostic);
        Assert.Contains("download1000.mediafire.com", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolveOneDrive_AppendsDownloadOneAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.OK);
            res.RequestMessage = req;
            res.Content = new ByteArrayContent(new byte[50]);
            res.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            res.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = "Presentation_Slides.pptx"
            };
            res.Content.Headers.ContentLength = 85_000_000L;
            res.Headers.AcceptRanges.Add("bytes");
            return res;
        }));

        var uri = new Uri("https://onedrive.live.com/?cid=123456&id=123456%21999");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("Presentation_Slides.pptx", resolution.FileName);
        Assert.Equal(85_000_000L, resolution.ContentLength);
        Assert.Contains("OneDrive", resolution.Diagnostic);
        Assert.Contains("download=1", resolution.FinalUrl);
    }

    [Fact]
    public void ExtractPCloudCode_ExtractsFromQueryAndPath()
    {
        var code1 = CloudStorageResolver.ExtractPCloudCode(new Uri("https://u.pcloud.link/publink/show?code=XZ9kQkXZabc123"));
        Assert.Equal("XZ9kQkXZabc123", code1);

        var code2 = CloudStorageResolver.ExtractPCloudCode(new Uri("https://pcloud.link/publink/show?code=kZX998877"));
        Assert.Equal("kZX998877", code2);

        var code3 = CloudStorageResolver.ExtractPCloudCode(new Uri("https://u.pcloud.link/XZ9kQkXZabc123"));
        Assert.Equal("XZ9kQkXZabc123", code3);
    }

    [Fact]
    public async Task ResolvePCloud_GlobalApi_ResolvesDirectDownload()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("api.pcloud.com/getpublinkdownload"))
            {
                var json = @"
                {
                    ""result"": 0,
                    ""path"": ""/d/kZX123/Linux_Handbook_2026.pdf"",
                    ""expires"": ""Thu, 23 Nov 2026 15:00:00 +0000"",
                    ""hosts"": [
                        ""c201.pcloud.com"",
                        ""c15.pcloud.com""
                    ]
                }";
                var apiRes = new HttpResponseMessage(HttpStatusCode.OK);
                apiRes.RequestMessage = req;
                apiRes.Content = new StringContent(json, Encoding.UTF8, "application/json");
                return apiRes;
            }

            if (url.Contains("c201.pcloud.com/d/kZX123/Linux_Handbook_2026.pdf"))
            {
                var fileRes = new HttpResponseMessage(HttpStatusCode.OK);
                fileRes.RequestMessage = req;
                fileRes.Content = new ByteArrayContent(new byte[100]);
                fileRes.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                fileRes.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "Linux_Handbook_2026.pdf"
                };
                fileRes.Content.Headers.ContentLength = 45_000_000L;
                fileRes.Headers.AcceptRanges.Add("bytes");
                return fileRes;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
        }));

        var uri = new Uri("https://u.pcloud.link/publink/show?code=XZ9kQkXZabc123");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.NotNull(resolution);
        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("Linux_Handbook_2026.pdf", resolution.FileName);
        Assert.Equal(45_000_000L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("pCloud", resolution.Diagnostic);
        Assert.Contains("c201.pcloud.com", resolution.FinalUrl);
    }

    [Fact]
    public async Task ResolvePCloud_EuropeanDataRegion_FallsBackAndResolves()
    {
        using var client = new HttpClient(new MockHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("//api.pcloud.com/"))
            {
                // US endpoint returns region redirect error 5001
                var jsonErr = @"{""result"": 5001, ""error"": ""Log in to European data region""}";
                var errRes = new HttpResponseMessage(HttpStatusCode.OK);
                errRes.RequestMessage = req;
                errRes.Content = new StringContent(jsonErr, Encoding.UTF8, "application/json");
                return errRes;
            }

            if (url.Contains("//eapi.pcloud.com/"))
            {
                // EU endpoint succeeds
                var json = @"
                {
                    ""result"": 0,
                    ""path"": ""/d/eu789/European_Dataset.tar.gz"",
                    ""expires"": ""Thu, 23 Nov 2026 15:00:00 +0000"",
                    ""hosts"": [
                        ""e-c1.pcloud.com""
                    ]
                }";
                var apiRes = new HttpResponseMessage(HttpStatusCode.OK);
                apiRes.RequestMessage = req;
                apiRes.Content = new StringContent(json, Encoding.UTF8, "application/json");
                return apiRes;
            }

            if (url.Contains("e-c1.pcloud.com/d/eu789/European_Dataset.tar.gz"))
            {
                var fileRes = new HttpResponseMessage(HttpStatusCode.OK);
                fileRes.RequestMessage = req;
                fileRes.Content = new ByteArrayContent(new byte[100]);
                fileRes.Content.Headers.ContentType = new MediaTypeHeaderValue("application/gzip");
                fileRes.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = "European_Dataset.tar.gz"
                };
                fileRes.Content.Headers.ContentLength = 1_250_000_000L;
                fileRes.Headers.AcceptRanges.Add("bytes");
                return fileRes;
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req };
        }));

        var uri = new Uri("https://pcloud.link/publink/show?code=euCode12345");
        var resolution = await DownloadResolver.ResolveAsync(client, uri);

        Assert.NotNull(resolution);
        Assert.Equal(DownloadResolutionKind.LandingResolved, resolution.Kind);
        Assert.Equal("European_Dataset.tar.gz", resolution.FileName);
        Assert.Equal(1_250_000_000L, resolution.ContentLength);
        Assert.True(resolution.AcceptRanges);
        Assert.Contains("pCloud", resolution.Diagnostic);
        Assert.Contains("e-c1.pcloud.com", resolution.FinalUrl);
    }
}
