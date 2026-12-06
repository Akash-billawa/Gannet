using Gannet.Core.Categories;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Categories;

public class CategoryMatcherAndRepositoryTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp3-cat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static CategoryMatcher NewMatcher(string root)
        => new(new JsonCategoryRepository(new AtomicJsonStore(
            new PersistenceOptions { DataRootPath = root })));

    [Fact]
    public async Task BootstrapsBuiltIns_AndMatchesExtensionsAndMime()
    {
        var root = NewRoot();
        try
        {
            var matcher = NewMatcher(root);
            await matcher.InitializeAsync();
            var categories = matcher.GetCategories();
            Assert.Equal(6, categories.Count);
            Assert.True(categories.All(c => c.IsBuiltIn));
            Assert.Equal(WellKnownCategoryIds.Documents, matcher.Match("report.pdf").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Compressed, matcher.Match("archive.tar.gz").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Music, matcher.Match("song.mp3").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Programs, matcher.Match("setup.exe").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Video, matcher.Match("movie.mkv").CategoryId);
            Assert.Equal(WellKnownCategoryIds.General, matcher.Match("mystery.xyz").CategoryId);
            Assert.Equal(WellKnownCategoryIds.Video, matcher.Match("noextension", "video/mp4").CategoryId);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ExtensionChips_CustomCategoryCrud_AndReset()
    {
        var root = NewRoot();
        try
        {
            var matcher = NewMatcher(root);
            await matcher.InitializeAsync();
            var normalized = matcher.NormalizeExtensions(new[] { ".PDF", " pdf ", "PDF", "zip" });
            Assert.Equal(new[] { "pdf", "zip" }, normalized);

            var custom = await matcher.AddCategoryAsync("Ebooks", "Ebooks", new[] { ".epub", ".mobi" });
            Assert.Equal(custom.Id, matcher.Match("book.epub").CategoryId);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                matcher.DeleteCategoryAsync(WellKnownCategoryIds.Video));
            await matcher.DeleteCategoryAsync(custom.Id);
            await matcher.ResetBuiltInDefaultsAsync();
            Assert.Equal(6, matcher.GetCategories().Count);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
