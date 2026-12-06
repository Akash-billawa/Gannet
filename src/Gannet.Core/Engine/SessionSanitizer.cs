using System.IO;
using System.Text;
using Gannet.Core.Models;

namespace Gannet.Core.Engine;

// aria2 owns the session file format and re-writes it on every save, so a
// one-time scrub is never enough. The file is sanitized:
//   - before every engine start (before --input-file is used), and
//   - at every engine shutdown (after aria2.saveSession, before the process exits),
//   - and at app startup (as part of the store migration pass).
// The magnet submitted for a payload job carries no tracker (see
// Aria2Engine.AddTorrentAsync); the magnet metadata probe runs on a
// dedicated ephemeral engine with no session persistence at all (see
// SharedAria2Engine.GetProbeEngineAsync). The sanitizer is the
// belt-and-braces pass for any residual plaintext written by other paths.
public static class SessionSanitizer
{
    public static int Sanitize(string sessionFile, Action<string>? audit = null)
    {
        string[] lines;
        try
        {
            if (!File.Exists(sessionFile)) return 0;
            lines = File.ReadAllLines(sessionFile);
        }
        catch
        {
            audit?.Invoke("session-sanitize-unreadable");
            return 0;
        }
        if (lines.Length == 0) return 0;

        var dropped = 0;
        var kept = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            if (line.Length == 0 || line.StartsWith('#')) { kept.Add(line); continue; }
            // A line we cannot verify is credential-free is dropped: the
            // engine re-creates those jobs from Gannet's own protected
            // artifacts (sibling descriptor / magnet row), never from a
            // redacted placeholder.
            if (TrackerSecret.ContainsPlaintextSecret(line))
            {
                dropped++;
                continue;
            }
            kept.Add(line);
        }
        if (dropped == 0) return 0;

        try
        {
            TorrentDescriptorStore.WriteAtomic(sessionFile,
                Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, kept) + (kept.Count > 0 ? Environment.NewLine : string.Empty)));
            audit?.Invoke($"session-sanitized-{dropped}");
        }
        catch
        {
            audit?.Invoke("session-sanitize-write-failed");
        }
        return dropped;
    }
}
