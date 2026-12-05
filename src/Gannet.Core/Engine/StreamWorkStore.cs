namespace Gannet.Core.Engine;

/// <summary>
/// Scratch-directory bookkeeping shared by the HLS and DASH downloaders.
/// Completed parts are written atomically (temp file + move), so a part file
/// that exists is always complete. A signature file ties the directory to one
/// parsed stream plan; when the manifest changes shape the stale parts are
/// discarded instead of being mixed into the new output.
/// </summary>
public sealed class StreamWorkStore
{
    private const string SignatureFileName = "signature.txt";

    public string Root { get; }

    public StreamWorkStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
    }

    public void Prepare(string signature)
    {
        var signaturePath = Path.Combine(Root, SignatureFileName);
        string? existing = null;
        try
        {
            if (File.Exists(signaturePath)) existing = File.ReadAllText(signaturePath);
        }
        catch (IOException)
        {
            existing = null;
        }
        catch (UnauthorizedAccessException)
        {
            existing = null;
        }

        if (existing is not null && !string.Equals(existing, signature, StringComparison.Ordinal))
        {
            Clear();
        }
        else if (existing is null)
        {
            // No usable signature: untagged parts cannot be trusted, so this
            // is a fresh start for the directory. Clear is a no-op when empty.
            Clear();
        }

        if (!string.Equals(existing, signature, StringComparison.Ordinal))
        {
            try { File.WriteAllText(signaturePath, signature); } catch { }
        }
    }

    /// <summary>Bytes already present from an earlier interrupted run.</summary>
    public long Seed(IEnumerable<string> parts)
    {
        long total = 0;
        foreach (var part in parts)
        {
            try
            {
                if (File.Exists(part)) total += new FileInfo(part).Length;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return total;
    }

    public static bool IsUsablePart(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string TempPath(string path) => path + ".tmp";

    public static async Task WritePartAsync(string path, byte[] payload, CancellationToken ct)
    {
        var temp = TempPath(path);
        try
        {
            await File.WriteAllBytesAsync(temp, payload, ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            DeleteFile(temp);
            throw;
        }
    }

    public static void DeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static void DeleteDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); } catch { }
    }

    public void Clear()
    {
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            DeleteFile(file);
        }
        foreach (var directory in Directory.EnumerateDirectories(Root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }
}
