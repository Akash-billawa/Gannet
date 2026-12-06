using Gannet.Core.Persistence;

namespace Gannet.Core.Categories;

public sealed class JsonCategoryRepository : ICategoryRepository
{
    private const string FileName = "categories.json";
    private readonly IAtomicJsonStore _store;
    public JsonCategoryRepository(IAtomicJsonStore store) => _store = store;

    public static DownloadCategory[] BuiltIns() => new[]
    {
        new DownloadCategory(WellKnownCategoryIds.Compressed, "Compressed", "Compressed",
            new[] { "zip", "rar", "7z", "tar", "gz", "xz", "bz2" }, new[] { "application/zip" }, true),
        new DownloadCategory(WellKnownCategoryIds.Documents, "Documents", "Documents",
            new[] { "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt" }, new[] { "application/pdf" }, true),
        new DownloadCategory(WellKnownCategoryIds.Music, "Music", "Music",
            new[] { "mp3", "flac", "wav", "m4a", "aac", "ogg" }, new[] { "audio/" }, true),
        new DownloadCategory(WellKnownCategoryIds.Programs, "Programs", "Programs",
            new[] { "exe", "msi", "appx", "msix", "apk" }, Array.Empty<string>(), true),
        new DownloadCategory(WellKnownCategoryIds.Video, "Video", "Video",
            new[] { "mp4", "mkv", "avi", "mov", "webm", "m4v" }, new[] { "video/" }, true),
        new DownloadCategory(WellKnownCategoryIds.General, "General", "General",
            Array.Empty<string>(), Array.Empty<string>(), true)
    };

    public async Task<CategoryStoreSnapshot> LoadAsync(CancellationToken ct = default)
    {
        var loaded = await _store.LoadAsync<CategoryStoreSnapshot>(FileName, ct).ConfigureAwait(false);
        if (loaded.Status != StoreLoadStatus.Valid || loaded.Value?.Categories is null || loaded.Value.Categories.Count == 0)
        {
            var defaults = new CategoryStoreSnapshot(BuiltIns(), 1);
            await SaveAsync(defaults, ct).ConfigureAwait(false);
            return defaults;
        }
        var categories = loaded.Value.Categories.ToList();
        if (WellKnownCategoryIds.BuiltIn.Any(id => categories.All(c => c.Id != id)))
        {
            categories.AddRange(BuiltIns().Where(c => categories.All(x => x.Id != c.Id)));
            var merged = new CategoryStoreSnapshot(categories, 1);
            await SaveAsync(merged, ct).ConfigureAwait(false);
            return merged;
        }
        return loaded.Value with { SchemaVersion = 1 };
    }

    public Task SaveAsync(CategoryStoreSnapshot snapshot, CancellationToken ct = default)
        => _store.SaveAsync(FileName, "categories", 1, snapshot with { SchemaVersion = 1 }, ct);
}
