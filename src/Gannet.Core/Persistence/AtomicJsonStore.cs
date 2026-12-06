using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Gannet.Core.Persistence;

/// <summary>
/// WP-1.1 crash-safe JSON store: checksummed v1 envelope, sibling temp file,
/// FlushFileBuffers before close, atomic File.Replace with .bak, per-path
/// serialization, legacy v0 detection and zero plaintext writes.
/// </summary>
public sealed class AtomicJsonStore : IAtomicJsonStore
{
    private readonly PersistenceOptions _options;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    // WP-4.1: use the relaxed encoder so the bytes hashed at save time are
    // byte-identical to the payload's raw text on load. System.Text.Json's
    // DateTimeOffset/Guid converters write ISO strings (with '+') directly,
    // bypassing the default encoder; re-serializing the parsed JsonElement into
    // the envelope then re-escaped '+' as '\u002B', breaking checksum
    // validation for any payload containing an offset/special character.
    internal static readonly JsonSerializerOptions CanonicalOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public AtomicJsonStore(PersistenceOptions options) => _options = options;

    private string Resolve(string fileName) => PersistencePathGuard.Resolve(_options.StateDirectory, Path.Combine(_options.StateDirectory, fileName));
    private SemaphoreSlim LockFor(string path) => _locks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));

    public Task SaveAsync<T>(string fileName, string storeName, int schemaVersion, T payload, CancellationToken ct = default) 
        => SaveBytesAsync(fileName, storeName, schemaVersion, JsonSerializer.SerializeToUtf8Bytes(payload, CanonicalOptions), ct);

    public Task SaveElementAsync(string fileName, string storeName, int schemaVersion, JsonElement payload, CancellationToken ct = default)
        => SaveBytesAsync(fileName, storeName, schemaVersion, JsonSerializer.SerializeToUtf8Bytes(payload, CanonicalOptions), ct);

    private async Task SaveBytesAsync(string fileName, string storeName, int schemaVersion, byte[] payloadBytes, CancellationToken ct)
    {
        var target = Resolve(fileName);
        var gate = LockFor(target);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
            using var payloadDoc = JsonDocument.Parse(payloadBytes);
            var envelope = new VersionedEnvelope<JsonElement>
            {
                SchemaVersion = schemaVersion,
                StoreName = storeName,
                WrittenUtc = DateTimeOffset.UtcNow.ToString("O"),
                PayloadSha256 = hash,
                Payload = payloadDoc.RootElement.Clone()
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, CanonicalOptions);

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.WriteThrough | FileOptions.Asynchronous);
                await using (fs.ConfigureAwait(false))
                {
                    await fs.WriteAsync(bytes, ct).ConfigureAwait(false);
                    await fs.FlushAsync(ct).ConfigureAwait(false);
                    fs.Flush(flushToDisk: true);
                }
                Swap(tmp, target);
            }
            catch (IOException ex) when (IsDiskFull(ex))
            {
                TryDelete(tmp);
                throw new PersistenceDiskFullException("Persistence store is full.", ex);
            }
            catch
            {
                TryDelete(tmp);
                throw;
            }
        }
        finally { gate.Release(); }
    }

    private static void Swap(string tmp, string target)
    {
        int[] delays = { 25, 50, 100 };
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(target))
                    File.Replace(tmp, target, target + ".bak", ignoreMetadataErrors: true);
                else
                    File.Move(tmp, target, overwrite: false);
                return;
            }
            catch (IOException swapEx) when (attempt < delays.Length && !File.Exists(tmp))
            {
                if (IsDiskFull(swapEx)) throw new PersistenceDiskFullException("Persistence store is full during atomic swap.", swapEx);
                return; // swap succeeded before the exception surfaced
            }
            catch (IOException ex) when (attempt < delays.Length && IsTransientShare(ex))
            {
                Thread.Sleep(delays[attempt]);
            }
        }
    }

    private static bool IsTransientShare(IOException ex)
    {
        var hr = ex.HResult & 0xFFFF;
        return hr is 0x0020 or 0x0021 or 0x0050; // sharing violation / lock violation / file in use
    }

    private static bool IsDiskFull(IOException ex)
    {
        var hr = ex.HResult & 0xFFFF;
        return hr is 0x0070 or 0x0027; // ERROR_DISK_FULL / ERROR_EA_TABLE_FULL
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public async Task<StoreLoadResult<T>> LoadAsync<T>(string fileName, CancellationToken ct = default) 
        => Cast<T>(await LoadRawAsync(fileName, ct).ConfigureAwait(false));

    public async Task<StoreLoadResult<JsonElement>> LoadRawAsync(string fileName, CancellationToken ct = default)
    {
        var target = Resolve(fileName);
        var gate = LockFor(target);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(target)) return StoreLoadResult<JsonElement>.Missing();
            byte[] bytes;
            try { bytes = await File.ReadAllBytesAsync(target, ct).ConfigureAwait(false); }
            catch (IOException ex) when (IsDiskFull(ex)) { throw new PersistenceDiskFullException("Cannot read persistence store.", ex); }

            JsonDocument doc;
            try { doc = JsonDocument.Parse(bytes); }
            catch (JsonException ex) { return StoreLoadResult<JsonElement>.Corrupt("Invalid JSON: " + ex.Message); }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return StoreLoadResult<JsonElement>.Corrupt("Store root is not a JSON object.");

                var hasVersion = root.TryGetProperty("schemaVersion", out _);
                var hasHash = root.TryGetProperty("payloadSha256", out _);
                if (!hasVersion && !hasHash)
                    return StoreLoadResult<JsonElement>.LegacyV0(root.Clone());

                if (!hasVersion || !hasHash || !root.TryGetProperty("payload", out var payload))
                    return StoreLoadResult<JsonElement>.Corrupt("Envelope is incomplete.");

                var version = root.GetProperty("schemaVersion").GetInt32();
                var expected = root.GetProperty("payloadSha256").GetString();
                if (string.IsNullOrWhiteSpace(expected) || expected.Length != 64)
                    return StoreLoadResult<JsonElement>.Corrupt("Invalid envelope checksum.");

                var payloadBytes = Encoding.UTF8.GetBytes(payload.GetRawText());
                var actualBytes = SHA256.HashData(payloadBytes);
                var expectedBytes = Convert.FromHexString(expected);
                if (expectedBytes.Length != actualBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
                    return StoreLoadResult<JsonElement>.Corrupt("Envelope checksum mismatch (tampering or bit-flip).");

                var result = StoreLoadResult<JsonElement>.Valid(version, payload.Clone());
                return result;
            }
        }
        finally { gate.Release(); }
    }

    private static StoreLoadResult<T> Cast<T>(StoreLoadResult<JsonElement> source) 
    {
        if (source.Status != StoreLoadStatus.Valid)
            return new StoreLoadResult<T> { Status = source.Status, SchemaVersion = source.SchemaVersion, Reason = source.Reason };
        try
        {
            var value = source.Value.Deserialize<T>(CanonicalOptions);
            return value is null
                ? StoreLoadResult<T>.Corrupt("Payload deserialized to null.")
                : StoreLoadResult<T>.Valid(source.SchemaVersion, value);
        }
        catch (JsonException ex)
        {
            return StoreLoadResult<T>.Corrupt("Payload deserialize failed: " + ex.Message);
        }
    }

    public int CleanupOrphanedTempFiles()
    {
        var stateDir = Path.GetFullPath(_options.StateDirectory);
        if (!Directory.Exists(stateDir)) return 0;
        PersistencePathGuard.Resolve(_options.DataRootPath, stateDir);
        var removed = 0;
        foreach (var path in Directory.GetFiles(stateDir, "*.tmp"))
        {
            try
            {
                PersistencePathGuard.Resolve(_options.DataRootPath, path);
                File.Delete(path);
                removed++;
            }
            catch { }
        }
        return removed;
    }
}
