using Gannet.Core.Grabber;

namespace Gannet.Core.Tests;

public class GrabberPathsTests
{
    [Fact]
    public void RelativeSubfolders_MirrorTheSiteLayout()
    {
        var path = GrabberPaths.BuildRelativePath(
            "http://example.com/docs/img/logo.png", useRelativeSubfolders: true);

        Assert.Equal(Path.Combine("docs", "img", "logo.png"), path);
    }

    [Fact]
    public void FlatMode_KeepsOnlyTheFileName()
    {
        var path = GrabberPaths.BuildRelativePath(
            "http://example.com/docs/img/logo.png", useRelativeSubfolders: false);

        Assert.Equal("logo.png", path);
    }

    [Fact]
    public void DirectoryUrl_BecomesIndexHtml()
    {
        Assert.Equal(Path.Combine("docs", "index.html"),
            GrabberPaths.BuildRelativePath("http://example.com/docs/", true, isPage: true));
        Assert.Equal("index.html",
            GrabberPaths.BuildRelativePath("http://example.com/", false, isPage: true));
    }

    [Fact]
    public void QueryVariants_GetAStableDistinctSuffix()
    {
        var first = GrabberPaths.BuildRelativePath(
            "http://example.com/img/a.png?v=1", useRelativeSubfolders: false);
        var second = GrabberPaths.BuildRelativePath(
            "http://example.com/img/a.png?v=2", useRelativeSubfolders: false);
        var repeat = GrabberPaths.BuildRelativePath(
            "http://example.com/img/a.png?v=1", useRelativeSubfolders: false);

        Assert.Matches(@"^a_[0-9a-f]{8}\.png$", first);
        Assert.Matches(@"^a_[0-9a-f]{8}\.png$", second);
        Assert.NotEqual(first, second);
        Assert.Equal(first, repeat);
    }

    [Fact]
    public void QueryVariants_KeepTheirOwnSubfolder()
    {
        var path = GrabberPaths.BuildRelativePath(
            "http://example.com/docs/img/a.png?size=large", useRelativeSubfolders: true);

        var directory = Path.GetDirectoryName(path);
        Assert.Equal(Path.Combine("docs", "img"), directory);
        Assert.Matches(@"^a_[0-9a-f]{8}\.png$", Path.GetFileName(path));
    }

    [Fact]
    public void TraversalSegments_AreNeutralized()
    {
        var path = GrabberPaths.BuildRelativePath(
            "http://example.com/%2e%2e/%2e%2e/evil.txt", useRelativeSubfolders: true);

        Assert.DoesNotContain("..", path.Split(Path.DirectorySeparatorChar));
        Assert.Equal("evil.txt", Path.GetFileName(path));
        Assert.Equal("_", GrabberPaths.SanitizeSegment(".."));
        Assert.Equal("_", GrabberPaths.SanitizeSegment("."));
    }

    [Fact]
    public void InvalidCharacters_AreReplaced()
    {
        var name = GrabberPaths.SanitizeFileName("pic:1?*<>|\".jpg");

        Assert.Equal("pic_1______.jpg", name);
    }

    [Fact]
    public void ReservedDeviceNames_AreEscaped()
    {
        Assert.Equal("_CON.txt", GrabberPaths.SanitizeFileName("CON.txt"));
        Assert.Equal("_lpt1", GrabberPaths.SanitizeFileName("lpt1"));
    }

    [Fact]
    public void LongNames_AreClampedButKeepTheExtension()
    {
        var name = GrabberPaths.SanitizeFileName(new string('a', 400) + ".jpeg");

        Assert.True(name.Length <= GrabberPaths.MaxFileNameLength);
        Assert.EndsWith(".jpeg", name);
        Assert.StartsWith("aaaa", name);
    }

    [Fact]
    public void MakeUniqueFileName_KeepsTheSuffixOnAMaximumLengthName()
    {
        var fileName = new string('a', GrabberPaths.MaxFileNameLength - 4) + ".html";
        var unique = GrabberPaths.MakeUniqueFileName(fileName, candidate =>
            string.Equals(candidate, fileName, StringComparison.OrdinalIgnoreCase));

        Assert.True(unique.Length <= GrabberPaths.MaxFileNameLength);
        Assert.EndsWith("_2.html", unique, StringComparison.Ordinal);
    }

    [Fact]
    public void MakeUniqueFileName_FollowsTheDocumentedNumbering()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "index.html" };

        Assert.Equal("index_2.html",
            GrabberPaths.MakeUniqueFileName("index.html", existing.Contains));
        existing.Add("index_2.html");
        Assert.Equal("index_3.html",
            GrabberPaths.MakeUniqueFileName("index.html", existing.Contains));
    }

    [Fact]
    public void GetSafeFullPath_RejectsEscapes()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-grabber-path-test");

        var inside = GrabberPaths.GetSafeFullPath(root, Path.Combine("docs", "a.txt"));
        Assert.StartsWith(Path.GetFullPath(root), inside);

        Assert.Throws<ArgumentException>(() =>
            GrabberPaths.GetSafeFullPath(root, Path.Combine("..", "evil.txt")));
    }

    [Fact]
    public void HtmlEntitiesInPath_AreDecoded()
    {
        var path = GrabberPaths.BuildRelativePath(
            "http://example.com/a%20b/c%20d.txt", useRelativeSubfolders: true);

        Assert.Equal(Path.Combine("a b", "c d.txt"), path);
    }
}
