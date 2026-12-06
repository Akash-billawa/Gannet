namespace Gannet.Core.Persistence;

public interface IAtomicJsonStore
{
    Task<StoreLoadResult<T>> LoadAsync<T>(string fileName, CancellationToken ct = default) ;
    Task SaveAsync<T>(string fileName, string storeName, int schemaVersion, T payload, CancellationToken ct = default) ;
    int CleanupOrphanedTempFiles();
    /// <summary>Raw v1 payload element, used by migrations that preserve legacy data verbatim.</summary>
    Task<StoreLoadResult<System.Text.Json.JsonElement>> LoadRawAsync(string fileName, CancellationToken ct = default);
    /// <summary>Saves a JsonElement payload without a class constraint (struct payloads).</summary>
    Task SaveElementAsync(string fileName, string storeName, int schemaVersion, System.Text.Json.JsonElement payload, CancellationToken ct = default);
}
