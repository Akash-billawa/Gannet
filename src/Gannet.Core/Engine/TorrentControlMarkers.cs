using System;
using System.IO;

namespace Gannet.Core.Engine;

// D-031: aria2 keeps a .aria2 control file until the selected payload is
// fully downloaded and every piece passes hash-verification. The artefact is
// the cheapest piece-integrity evidence a recovery pass can inspect, but
// a marker may be:
//
//   - Present  - the engine never finished this payload (incomplete piece
//                bitmap lives in the artefact). Do NOT call the payload
//                complete under any circumstances.
//   - Absent   - either the payload was completed at some point (aria2
//                removed the artefact on completion), or the payload was
//                preallocated to full declared size and never finished, or
//                the artefact was lost independently (manual deletion, crash
//                boundary). Absence is NOT evidence of integrity.
//   - Inaccessible - the path exists but could not be inspected (ACL / lock /
//                  malformed root). This is not equivalent to Absent: we may
//                  not silently proceed as if it were gone.
//
// A missing or unreadable artefact must fail safely toward recovery rather
// than Completion.
public enum TorrentControlState { Absent = 0, Present = 1, Inaccessible = 2 }

public static class TorrentControlMarkers
{
    public static bool HasControlFile(string? targetPath, string? torrentRootFolder = null)
        => GetControlState(targetPath, torrentRootFolder) == TorrentControlState.Present;

    // Tri-state inspection. Never throws; never silently upgrades unknowns
    // to evidence of absence.
    public static TorrentControlState GetControlState(string? targetPath, string? torrentRootFolder = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return TorrentControlState.Absent;

        var candidates = new[] { targetPath + ".aria2" };
        var root = (torrentRootFolder ?? string.Empty).Trim('/');
        if (root.Length > 0 && !Path.IsPathRooted(root) && !root.Contains('/') && !root.Contains('\\'))
        {
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                candidates = new[] { targetPath + ".aria2", Path.Combine(dir, root + ".aria2") };
            }
        }

        var sawInaccessible = false;
        foreach (var candidate in candidates)
        {
            try
            {
                var fi = new FileInfo(candidate);
                if (fi.Exists)
                {
                    try
                    {
                        using var probe = File.OpenRead(candidate);
                        return TorrentControlState.Present;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        sawInaccessible = true;
                    }
                    catch (IOException)
                    {
                        sawInaccessible = true;
                    }
                    catch (Exception)
                    {
                        sawInaccessible = true;
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                sawInaccessible = true;
            }
            catch (IOException)
            {
                sawInaccessible = true;
            }
            catch (Exception)
            {
                sawInaccessible = true;
            }
        }

        return sawInaccessible ? TorrentControlState.Inaccessible : TorrentControlState.Absent;
    }
}
