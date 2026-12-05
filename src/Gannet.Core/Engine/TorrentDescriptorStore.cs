using System.IO;
using System.Text;
using System.Text.Json;
using Gannet.Core.Models;

namespace Gannet.Core.Engine;

// Durable sibling store for the .torrent descriptor of a submitted torrent row.
// aria2's session file keeps no usable descriptor; Gannet re-adds rows from
// these bytes. The descriptor embeds the torrent's announce list, which may
// carry a tracker passkey - so at rest the descriptor is DPAPI-protected
// (Windows, CurrentUser) inside a versioned marker, exactly like the row
// store's URLs (see TrackerSecret / SecretProtector).
//
// At rest: `gannet-descriptor-v1:` + base64(DPAPI ciphertext of the raw
// .torrent bytes). In memory: always the original plaintext bytes.
//
// Legacy plaintext descriptors (written by older builds) are read through
// and re-protected on the next write; MigratePlaintext() rewrites them in
// place, atomically and idempotently.
public static class TorrentDescriptorStore
{
    // Version marker for the protected descriptor format. Deliberately
    // unlikely to collide with bencode ('d...'), so a plaintext torrent can
    // never be mistaken for ciphertext.
    public const string ProtectedMarker = "gannet-descriptor-v1:";

    // --- writing ------------------------------------------------------

    public static void Write(string journalPath, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(journalPath) || bytes.Length == 0) return;
        if (bytes.Length > TorrentPreview.MaxTorrentBytes) return;
        var path = journalPath + ".torrent";
        var protectedBytes = Protect(bytes);
        WriteAtomic(path, protectedBytes);
    }

    // Writes a descriptor payload to an absolute path, protected at rest.
    // Used for the magnet metadata cache (<infohash>.torrent), which aria2
    // writes in plaintext on every probe.
    public static void WriteAbsolute(string path, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(path) || bytes.Length == 0) return;
        if (bytes.Length > TorrentPreview.MaxTorrentBytes) return;
        WriteAtomic(path, Protect(bytes));
    }

    // --- reading ------------------------------------------------------

    public static byte[]? TryRead(string journalPath, string? expectedInfoHash)
    {
        if (string.IsNullOrWhiteSpace(journalPath)) return null;
        var path = journalPath + ".torrent";
        try
        {
            if (!File.Exists(path)) return null;
            var fi = new FileInfo(path);
            if (fi.Length <= 0 || fi.Length > TorrentPreview.MaxTorrentBytes * 2) return null;
            var raw = File.ReadAllBytes(path);
            return TryReadBytes(raw, expectedInfoHash);
        }
        catch { return null; }
    }

    // Reads a descriptor payload from raw bytes (protected or legacy plaintext).
    public static byte[]? TryReadBytes(byte[] raw, string? expectedInfoHash)
    {
        if (raw.Length == 0) return null;
        var bytes = Unprotect(raw);
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            var preview = TorrentPreview.Parse(bytes);
            if (!preview.Available) return null;
            if (!string.IsNullOrWhiteSpace(expectedInfoHash)
                && !string.Equals(preview.InfoHashHex, expectedInfoHash, StringComparison.OrdinalIgnoreCase))
            {
                // A descriptor that does not belong to this row's infohash is
                // refused: re-attaching the wrong swarm is worse than degraded
                // recovery.
                return null;
            }
            return bytes;
        }
        catch { return null; }
    }

    public static bool IsProtected(ReadOnlySpan<byte> raw)
    {
        if (raw.Length <= ProtectedMarker.Length) return false;
        return Encoding.ASCII.GetString(raw[..ProtectedMarker.Length])
            .Equals(ProtectedMarker, StringComparison.Ordinal);
    }

    // --- migration ----------------------------------------------------

    // Rewrites any plaintext descriptor in the roots as protected v1.
    // Idempotent; never strands the only copy (a protection failure keeps
    // the plaintext file and reports via the returned counter).
    public static int MigratePlaintext(IEnumerable<string> directories, Action<string>? audit = null)
    {
        var migrated = 0;
        foreach (var dir in directories)
        {
            if (!Directory.Exists(dir)) continue;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.torrent", SearchOption.AllDirectories); }
            catch { continue; }
            foreach (var path in files)
            {
                try
                {
                    var raw = File.ReadAllBytes(path);
                    if (raw.Length == 0) continue;
                    if (IsProtected(raw)) continue;
                    // Validate before converting: a corrupt descriptor is not
                    // overwritten with anything.
                    var preview = TorrentPreview.Parse(raw);
                    if (!preview.Available)
                    {
                        audit?.Invoke("migrate-descriptor-invalid");
                        continue;
                    }
                    var protectedBytes = Protect(raw);
                    if (IsProtected(protectedBytes))
                    {
                        WriteAtomic(path, protectedBytes);
                        migrated++;
                        audit?.Invoke("migrated-descriptor");
                    }
                    else
                    {
                        // DPAPI unavailable on this host: keep the plaintext
                        // file, report it, never discard it.
                        audit?.Invoke("migrate-descriptor-failed");
                    }
                }
                catch (Exception ex)
                {
                    // Never let the migration strand the descriptor.
                    audit?.Invoke("migrate-descriptor-failed:" + ex.GetType().Name);
                }
            }
        }
        return migrated;
    }

    // --- internals ----------------------------------------------------

    private static byte[] Protect(byte[] plaintext)
    {
        // DPAPI is unavailable off Windows; keep the plaintext value rather
        // than dropping the credential (detectable by callers via IsProtected).
        try
        {
            // Protect(byte[]) on a large blob is fine: DPAPI handles ~MB payloads.
            var protectedText = SecretProtector.Protect(Encoding.Latin1.GetString(plaintext));
            if (protectedText is null) return plaintext;
            // If protection was unavailable, the value comes back unchanged.
            if (protectedText == Encoding.Latin1.GetString(plaintext)) return plaintext;
            return Encoding.ASCII.GetBytes(ProtectedMarker + protectedText);
        }
        catch
        {
            return plaintext;
        }
    }

    private static byte[]? Unprotect(byte[] raw)
    {
        if (!IsProtected(raw)) return raw; // legacy plaintext: caller verifies structure
        try
        {
            var markerText = Encoding.ASCII.GetString(raw);
            var protectedText = markerText.Substring(ProtectedMarker.Length);
            var plainText = SecretProtector.Unprotect(protectedText);
            if (plainText.Length == 0) return null; // marker but undecryptable (foreign user / corruption)
            return Encoding.Latin1.GetBytes(plainText);
        }
        catch { return null; }
    }

    internal static void WriteAtomic(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir is not null) Directory.CreateDirectory(dir);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }
}
