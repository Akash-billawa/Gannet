using System.Security;
using Gannet.Core.Security;

namespace Gannet.Core.Categories;

public sealed class CategoryMatcher : ICategoryMatcher
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();
    private readonly ICategoryRepository _repository;
    private readonly ISafeFileGuard _guard;
    private CategoryStoreSnapshot _snapshot = new(Array.Empty<DownloadCategory>(), 1);

    public CategoryMatcher(ICategoryRepository repository, ISafeFileGuard? guard = null)
    {
        _repository = repository;
        _guard = guard ?? new SafeFileGuard();
    }

    public async Task<CategoryStoreSnapshot> InitializeAsync(CancellationToken ct = default)
    {
        _snapshot = await _repository.LoadAsync(ct).ConfigureAwait(false);
        return _snapshot;
    }

    public IReadOnlyList<DownloadCategory> GetCategories() => _snapshot.Categories.ToArray();

    public async Task<DownloadCategory> AddCategoryAsync(string name, string folderName,
        IReadOnlyList<string> extensions, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A category name is required.", nameof(name));
        var category = new DownloadCategory(Guid.NewGuid(), name.Trim(), SanitizeFolder(folderName),
            NormalizeExtensions(extensions), Array.Empty<string>(), false);
        _snapshot = _snapshot with { Categories = _snapshot.Categories.Append(category).ToArray() };
        await _repository.SaveAsync(_snapshot, ct).ConfigureAwait(false);
        return category;
    }

    public async Task UpdateCategoryAsync(DownloadCategory category, CancellationToken ct = default)
    {
        var existing = _snapshot.Categories.FirstOrDefault(c => c.Id == category.Id)
            ?? throw new KeyNotFoundException("Category not found.");
        if (existing.IsBuiltIn) throw new InvalidOperationException("Built-in categories cannot be changed.");
        var updated = category with { Extensions = NormalizeExtensions(category.Extensions) };
        _snapshot = _snapshot with
        {
            Categories = _snapshot.Categories.Select(c => c.Id == category.Id ? updated : c).ToArray()
        };
        await _repository.SaveAsync(_snapshot, ct).ConfigureAwait(false);
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        var category = _snapshot.Categories.FirstOrDefault(c => c.Id == id)
            ?? throw new KeyNotFoundException("Category not found.");
        if (category.IsBuiltIn) throw new InvalidOperationException("Built-in categories cannot be deleted.");
        _snapshot = _snapshot with { Categories = _snapshot.Categories.Where(c => c.Id != id).ToArray() };
        await _repository.SaveAsync(_snapshot, ct).ConfigureAwait(false);
    }

    public async Task ResetBuiltInDefaultsAsync(bool removeCustomCategories = false, CancellationToken ct = default)
    {
        var builtIns = JsonCategoryRepository.BuiltIns();
        var custom = removeCustomCategories ? Array.Empty<DownloadCategory>()
            : _snapshot.Categories.Where(c => !c.IsBuiltIn).ToArray();
        _snapshot = _snapshot with { Categories = builtIns.Concat(custom).ToArray() };
        await _repository.SaveAsync(_snapshot, ct).ConfigureAwait(false);
    }

    public CategoryMatchResult Match(string fileName, string? contentType = null, Guid? customCategoryId = null)
    {
        if (customCategoryId is { } id)
        {
            var custom = _snapshot.Categories.FirstOrDefault(c => c.Id == id);
            if (custom is not null) return new CategoryMatchResult(custom.Id, custom.Name, "Selected category");
        }
        var lower = fileName.ToLowerInvariant();
        var compound = new[] { ".tar.gz", ".tar.xz", ".tar.bz2" }.FirstOrDefault(e => lower.EndsWith(e, StringComparison.Ordinal));
        var extension = compound is not null ? Path.GetExtension(compound) : Path.GetExtension(lower);

        var ordered = _snapshot.Categories.Where(c => !c.IsBuiltIn || c.Id != WellKnownCategoryIds.General)
            .Concat(_snapshot.Categories.Where(c => c.Id == WellKnownCategoryIds.General));
        foreach (var category in ordered)
        {
            if (category.Extensions.Any(e => string.Equals(e.TrimStart('.'), extension.TrimStart('.'),
                    StringComparison.OrdinalIgnoreCase)))
                return new CategoryMatchResult(category.Id, category.Name, "File extension");
        }
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            foreach (var category in _snapshot.Categories.Where(c => c.MimePrefixes.Count > 0))
            {
                if (category.MimePrefixes.Any(p => contentType.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    return new CategoryMatchResult(category.Id, category.Name, "File type");
            }
        }
        var general = _snapshot.Categories.First(c => c.Id == WellKnownCategoryIds.General);
        return new CategoryMatchResult(general.Id, general.Name, "General category");
    }

    public IReadOnlyList<string> NormalizeExtensions(IReadOnlyList<string> chips)
        => chips.Select(c => c.Trim().TrimStart('.').ToLowerInvariant())
            .Where(c => c.Length > 0 && c.All(ch => !Invalid.Contains(ch)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public string BuildSafeFolder(string folderName, string destinationRoot)
    {
        var root = Path.GetFullPath(destinationRoot);
        var safe = SanitizeFolder(folderName);
        var full = Path.Combine(root, safe);
        _guard.ValidatePathWithinRoot(root, full);
        return full;
    }

    private static string SanitizeFolder(string name)
    {
        var safe = new string((name ?? string.Empty).Where(c => !Invalid.Contains(c)).ToArray()).Trim();
        return safe.Length == 0 ? "General" : safe;
    }
}
