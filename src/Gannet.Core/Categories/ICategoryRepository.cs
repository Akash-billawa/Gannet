namespace Gannet.Core.Categories;

public interface ICategoryRepository
{
    Task<CategoryStoreSnapshot> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(CategoryStoreSnapshot snapshot, CancellationToken ct = default);
}
