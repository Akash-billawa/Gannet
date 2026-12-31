using System.IO;
using Microsoft.Data.Sqlite;

namespace Gannet.TestSupport;

public sealed class TempDir : IDisposable
{
    private const int MaxRetries = 5;
    private const int RetryDelayMs = 75;

    public string Path { get; }

    public TempDir(string prefix = "test")
    {
        var label = string.IsNullOrWhiteSpace(prefix) ? "test" : prefix.Trim().Trim('-');
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gannet-{label}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public void Dispose()
    {
        TryDelete(Path);
    }

    public static bool TryDelete(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        try { SqliteConnection.ClearAllPools(); } catch { }

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    return true;
                }

                if (!Directory.Exists(path))
                    return true;

                Directory.Delete(path, recursive: true);
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (FileNotFoundException)
            {
                return true;
            }
            catch when (attempt < MaxRetries)
            {
                try { SqliteConnection.ClearAllPools(); } catch { }
                Thread.Sleep(RetryDelayMs);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    public override string ToString() => Path;
}
