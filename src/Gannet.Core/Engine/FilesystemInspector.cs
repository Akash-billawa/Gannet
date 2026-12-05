namespace Gannet.Core.Engine;

// TASK 0.36 (AT-07 / D-025): injectable seam over volume metadata (DriveInfo)
// so the filesystem-dependent pre-flight rules (FAT32 single-file limit,
// free-space) are unit-testable without a real FAT32 volume. The default
// implementation is a thin DriveInfo wrapper; production behaviour is
// identical to querying the volume directly.
public interface IFilesystemInspector
{
    // Returns volume metadata for the volume hosting `path`, or null when the
    // volume cannot be resolved (caller decides how to report that).
    // Throws on unexpected probing failures - callers treat that as an honest
    // pre-flight refusal, never as a crash.
    FilesystemVolumeInfo? Probe(string path);
}

public readonly record struct FilesystemVolumeInfo(string DriveFormat, long AvailableFreeSpace);

public sealed class DriveInfoFilesystemInspector : IFilesystemInspector
{
    public FilesystemVolumeInfo? Probe(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return null;
        var drive = new DriveInfo(root);
        return new FilesystemVolumeInfo(drive.DriveFormat, drive.AvailableFreeSpace);
    }
}
