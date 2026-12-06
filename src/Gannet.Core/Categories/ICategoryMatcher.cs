namespace Gannet.Core.Categories;

public interface ICategoryMatcher
{
    Task<CategoryStoreSnapshot> InitializeAsync(CancellationToken ct = default);
    IReadOnlyList<DownloadCategory> GetCategories();
    Task<DownloadCategory> AddCategoryAsync(string name, string folderName, IReadOnlyList<string> extensions,
        CancellationToken ct = default);
    Task UpdateCategoryAsync(DownloadCategory category, CancellationToken ct = default);
    Task DeleteCategoryAsync(Guid id, CancellationToken ct = default);
    Task ResetBuiltInDefaultsAsync(bool removeCustomCategories = false, CancellationToken ct = default);
    CategoryMatchResult Match(string fileName, string? contentType = null, Guid? customCategoryId = null);
    IReadOnlyList<string> NormalizeExtensions(IReadOnlyList<string> chips);
    string BuildSafeFolder(string folderName, string destinationRoot);
}
