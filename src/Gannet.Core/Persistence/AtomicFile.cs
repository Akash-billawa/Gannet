using System;
using System.IO;
using System.Text.Json;

namespace Gannet.Core.Persistence;

/// <summary>
/// One crash-safe synchronous text write used by the feature stores.
///
/// Writes a sibling temp file, then swaps it in with <see cref="File.Replace(string,string,string?)"/>
/// when the target already exists (preserving its identity) and <see cref="File.Move(string,string)"/>
/// otherwise, deleting the temp file if the swap throws. This is the exact
/// behaviour that was previously copy-pasted into each `*Store` class; keeping
/// it here means a fix lands everywhere at once.
/// </summary>
public static class AtomicFile
{
    /// <summary>Serialization shape shared by every feature store.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static void WriteAllText(string path, string contents)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, contents);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }
}
