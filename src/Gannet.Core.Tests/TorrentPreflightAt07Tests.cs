using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.36 (AT-07 / D-025): filesystem & pre-flight refusal edge cases.
//  - FAT32 single-file limit (4 GiB - 1 = 4,294,967,295 bytes) via the injectable
//    IFilesystemInspector seam (CHECK: exact boundary, both enforcement legs).
//  - Windows per-component segment limit (255 UTF-16 code units).
//  - Zero-footprint writability probe: an ACL write-denied folder refuses cleanly
//    instead of crashing or passing pre-flight.
// The FAT32 refusals are ALSO verified live in TEST E (see HANDOFF-task-0.36).
public sealed class TorrentPreflightAt07Tests
{
    private const long FatLimit = 4_294_967_295L;      // 4 GiB - 1
    private const long FatLimitPlusOne = FatLimit + 1; // 4 GiB
    private const long PlentyOfSpace = 9_000_000_000_000L;

    [Fact]
    public void Fat32SelectedFileExactlyAtLimitIsAllowed()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT32", PlentyOfSpace);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = FatLimit }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, FatLimit, 0, inspector);

        Assert.Null(error);
        try { Directory.Delete(Path.Combine(temp.Path, "torrent-root")); } catch { }
    }

    [Fact]
    public void Fat32SelectedFileOneByteOverLimitIsRefusedWithExplicitMessage()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT32", PlentyOfSpace);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = FatLimitPlusOne }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, FatLimitPlusOne, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("FAT32", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4,294,967,295", error);
    }

    [Fact]
    public void Fat32MultiFileTorrentRefusesWhenSecondMemberExceedsLimit()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT32", PlentyOfSpace);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "small.bin", Length = 10 },
            new TorrentFileInfo { Index = 2, Path = "big.bin", Length = FatLimitPlusOne }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 5_000_000_000L, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("FAT32", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fat32DirectHttpFallbackExactlyAtLimitIsAllowed()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT32", PlentyOfSpace);

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "payload.bin"), null, FatLimit, 0, inspector);

        Assert.Null(error);
    }

    [Fact]
    public void Fat32DirectHttpFallbackOneByteOverLimitIsRefused()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT32", PlentyOfSpace);

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "payload.bin"), null, FatLimitPlusOne, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("FAT32", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4,294,967,295", error);
    }

    [Fact]
    public void Fat16FallbackLimitMatchesFat32Rule()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("FAT16", PlentyOfSpace);

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "payload.bin"), null, FatLimitPlusOne, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("FAT32", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VfatFallbackOneByteOverLimitIsRefused()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("vfat", PlentyOfSpace);

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "payload.bin"), null, FatLimitPlusOne, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("FAT32", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NtfsAllowsFileLargerThanFatLimit()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("NTFS", PlentyOfSpace);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = FatLimitPlusOne }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, FatLimitPlusOne, 0, inspector);

        Assert.Null(error);
        try { Directory.Delete(Path.Combine(temp.Path, "torrent-root")); } catch { }
    }

    [Fact]
    public void ExFatAllowsFileLargerThanFatLimit()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("exFAT", PlentyOfSpace);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = FatLimitPlusOne }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, FatLimitPlusOne, 0, inspector);

        Assert.Null(error);
        try { Directory.Delete(Path.Combine(temp.Path, "torrent-root")); } catch { }
    }

    [Fact]
    public void FakeInspectorReportingInsufficientFreeSpaceRefusesCleanly()
    {
        using var temp = new TempFolder();
        var inspector = new FakeFilesystemInspector("NTFS", 1000);

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "payload.bin"), null, 5_000_000_000L, 0, inspector);

        Assert.NotNull(error);
        Assert.Contains("Not enough free space", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SingleFilenameLongerThan255CharsIsRefusedWithSpecificDiagnostic()
    {
        using var temp = new TempFolder();
        var fileName = new string('n', 256) + ".bin"; // 260-char single segment

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, fileName), null, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("255", error);
        Assert.Contains("too long", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TorrentMemberComponentLongerThan255CharsIsRefusedWithSpecificDiagnostic()
    {
        using var temp = new TempFolder();
        // One path segment of 256 chars inside a multi-file torrent member path.
        var member = "dir/" + new string('m', 256) + "/payload.bin";
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = member, Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 10, 0);

        Assert.NotNull(error);
        Assert.Contains("255", error);
        Assert.Contains("too long", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TorrentMemberComponentExactly255CharsIsNotComponentRefused()
    {
        using var temp = new TempFolder();
        // A 255-char segment is legal at the component level; the >259 combined
        // destination path rule is what refuses this shape (see the >259 tests).
        var member = new string('m', 255);
        var selected = new[]
        {
            new TorrentFileInfo { Index = 1, Path = member, Length = 10 }
        };

        var error = TorrentPreflight.CheckFileSystem(
            Path.Combine(temp.Path, "torrent-root"), selected, 10, 0);

        // Refused by the combined >259 rule, NOT by the per-component rule.
        Assert.NotNull(error);
        Assert.DoesNotContain("Individual path segments", error, StringComparison.OrdinalIgnoreCase);
    }

    // AT-07 unwritable-folder guard, exercised the same way TEST D does it live:
    // strip write permission from a disposable folder via icacls, expect a
    // deterministic refusal (not an UnauthorizedAccessException), restore ACLs.
    [Fact]
    public void WriteDeniedFolderRefusesWithAccessDeniedDiagnostic()
    {
        using var temp = new TempFolder();
        var dir = Path.Combine(temp.Path, "denied");
        Directory.CreateDirectory(dir);
        var user = Environment.UserName;

        var denyExit = Icacls($"\"{dir}\" /deny \"{user}:(OI)(CI)(W,WD,AD)\"");
        Assert.True(denyExit == 0, "icacls deny failed to apply - test environment cannot pin the ACL scenario.");

        try
        {
            var target = Path.Combine(dir, "payload.bin");
            var error = TorrentPreflight.CheckFileSystem(target, null, 10, 0);
            Assert.NotNull(error);
            Assert.Contains("not writable", error, StringComparison.OrdinalIgnoreCase);
            // The refusal message must quote the destination folder it refused.
            Assert.Contains("denied", error);
        }
        finally
        {
            Icacls($"\"{dir}\" /remove:d \"{user}\"");
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static int Icacls(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("icacls", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.WaitForExit(15_000);
        return process.ExitCode;
    }

    private sealed class FakeFilesystemInspector : IFilesystemInspector
    {
        private readonly FilesystemVolumeInfo _info;

        public FakeFilesystemInspector(string driveFormat, long freeSpace)
            => _info = new FilesystemVolumeInfo(driveFormat, freeSpace);

        public FilesystemVolumeInfo? Probe(string path) => _info;
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gannet-at07-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
