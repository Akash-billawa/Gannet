using Gannet.Core.Grabber;
using Xunit;

namespace Gannet.Core.Tests;

public class GrabberThumbnailsTests
{
    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.JPEG", true)]
    [InlineData("photo.png", true)]
    [InlineData("a.gif", true)]
    [InlineData("a.bmp", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.svg", true)]
    [InlineData("a.ico", true)]
    [InlineData("a.tiff", true)]
    [InlineData("a.avif", true)]
    [InlineData("index.html", false)]
    [InlineData("report.pdf", false)]
    [InlineData("archive.zip", false)]
    [InlineData("clip.mp4", false)]
    [InlineData("noextension", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsImageFile_AcceptsOnlyImageExtensions(string? name, bool expected)
    {
        Assert.Equal(expected, GrabberThumbnails.IsImageFile(name));
    }

    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.png", true)]
    [InlineData("a.gif", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.avif", true)]
    [InlineData("a.svg", false)]
    [InlineData("a.ico", false)]
    [InlineData("index.html", false)]
    public void IsRasterImage_ExcludesVectorAndIconFormats(string? name, bool expected)
    {
        Assert.Equal(expected, GrabberThumbnails.IsRasterImage(name));
    }

    [Fact]
    public void IsImageFile_IgnoresQueryAndFragmentAfterTheExtension()
    {
        Assert.True(GrabberThumbnails.IsImageFile("https://example.test/img/a.png?v=2"));
        Assert.False(GrabberThumbnails.IsImageFile("https://example.test/get?file=a.png"));
        Assert.True(GrabberThumbnails.IsImageFile("https://example.test/img/a.png#frag"));
    }

    [Fact]
    public void ThumbnailCachePath_IsDeterministicAndPerUrl()
    {
        var first = GrabberThumbnails.ThumbnailCachePath("https://example.test/a.png");
        var again = GrabberThumbnails.ThumbnailCachePath("https://example.test/a.png");
        var other = GrabberThumbnails.ThumbnailCachePath("https://example.test/b.png");

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
        Assert.Matches(@"^thumbs/[0-9a-f]{20}\.png$", first.Replace('\\', '/'));
    }

    [Fact]
    public void ThumbnailCachePath_DistinguishesQueryVariants()
    {
        var v1 = GrabberThumbnails.ThumbnailCachePath("https://example.test/a.png?v=1");
        var v2 = GrabberThumbnails.ThumbnailCachePath("https://example.test/a.png?v=2");

        Assert.NotEqual(v1, v2);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("")]
    [InlineData(null)]
    public void ThumbnailCachePath_RejectsNonAbsoluteUrls(string? url)
    {
        Assert.Equal(string.Empty, GrabberThumbnails.ThumbnailCachePath(url!));
    }

    [Fact]
    public void Plan_MarksNonImagesAsNone()
    {
        var plans = GrabberThumbnails.Plan(Files("index.html", "a.mp4"), maxFetches: 4);

        Assert.All(plans, p => Assert.Equal(ThumbnailSource.None, p.Source));
    }

    [Fact]
    public void Plan_PrefersLocalDiskCopies_WithoutTouchingTheCap()
    {
        var files = Files("index.html", "local.png", "remote.png", "remote2.png");
        files[1].LocalPath = "C:\\never-exists-path.jpg";

        // Only "local.png" exists on disk (resolved through the injected check,
        // so the test needs no real file I/O), and the cap stays available for
        // the files that still have to be fetched.
        var plans = GrabberThumbnails.Plan(files, maxFetches: 1,
            exists: path => path == files[1].LocalPath);

        Assert.Equal(ThumbnailSource.None, plans[0].Source);
        Assert.Equal(ThumbnailSource.Local, plans[1].Source);
        Assert.Equal(files[1].LocalPath, plans[1].LocalPath);
        Assert.Equal(ThumbnailSource.Fetch, plans[2].Source);
        Assert.Equal(ThumbnailSource.None, plans[3].Source);
    }

    [Fact]
    public void Plan_RespectsTheFetchCap()
    {
        var files = Files("a.png", "b.png", "c.png", "d.png", "e.png");

        var plans = GrabberThumbnails.Plan(files, maxFetches: 2, exists: _ => false);

        Assert.Equal(2, plans.Count(p => p.Source == ThumbnailSource.Fetch));
        Assert.Equal(3, plans.Count(p => p.Source == ThumbnailSource.None));
    }

    [Fact]
    public void Plan_ALocalOnlySetNeverFetches()
    {
        var files = Files("a.png", "b.png", "c.png");
        foreach (var file in files) file.LocalPath = "C:\\some\\local.png";

        var plans = GrabberThumbnails.Plan(files, maxFetches: 0, exists: _ => true);

        Assert.All(plans, p => Assert.Equal(ThumbnailSource.Local, p.Source));
    }

    [Fact]
    public void Plan_SvgAndIcoAreImagesButNeverFetches()
    {
        var plans = GrabberThumbnails.Plan(Files("art.svg", "favicon.ico"), maxFetches: 5,
            exists: _ => false);

        Assert.All(plans, p => Assert.Equal(ThumbnailSource.None, p.Source));
    }

    [Fact]
    public void Plan_EmptyInputGivesAnEmptyPlan()
    {
        var plans = GrabberThumbnails.Plan(Array.Empty<GrabberFile>(), maxFetches: 4);

        Assert.Empty(plans);
    }

    [Fact]
    public void Plan_EveryRowKeepsACachePath()
    {
        var plans = GrabberThumbnails.Plan(Files("a.png", "index.html"), maxFetches: 4,
            exists: _ => false);

        Assert.All(plans, p => Assert.False(string.IsNullOrEmpty(p.CachePath)));
        Assert.Equal(plans[0].CachePath,
            GrabberThumbnails.ThumbnailCachePath("https://example.test/a.png"));
    }

    [Fact]
    public void TryReadCache_MissingFileIsNullNotAnException()
    {
        var missing = Path.Combine(Path.GetTempPath(), "gannet-thumb-" + Guid.NewGuid().ToString("N") + ".png");

        Assert.Null(GrabberThumbnails.TryReadCache(missing));
        Assert.Null(GrabberThumbnails.TryReadCache(""));
        Assert.Null(GrabberThumbnails.TryReadCache(null!));
    }

    private static List<GrabberFile> Files(params string[] urls)
    {
        var index = 0;
        return urls.Select(url =>
        {
            index++;
            return new GrabberFile
            {
                Url = "https://example.test/" + url,
                FileName = url,
                LocalPath = ""
            };
        }).ToList();
    }
}
