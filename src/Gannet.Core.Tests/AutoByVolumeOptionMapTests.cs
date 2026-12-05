using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.48 (Feature F7 / B5, spec page 6): the volume-aware Auto-by-volume
// resolution and the explicit falloc degrade rules, pinned deterministically.
public sealed class AutoByVolumeOptionMapTests
{
    private const long Fine = 1024;

    private sealed class FakeFilesystemInspector : IFilesystemInspector
    {
        private readonly FilesystemVolumeInfo? _info;

        public FakeFilesystemInspector(string driveFormat, long freeSpace) =>
            _info = new FilesystemVolumeInfo(driveFormat, freeSpace);

        public FakeFilesystemInspector(Exception failure) => _failure = failure;

        private readonly Exception? _failure;

        public FilesystemVolumeInfo? Probe(string path) =>
            _failure is not null ? throw _failure : _info;
    }

    private sealed class FakeNtfsFailureInspector : IFilesystemInspector
    {
        public FilesystemVolumeInfo? Probe(string path) => throw new IOException("volume unreadable");
    }

    private static Aria2EngineCapabilities Capabilities(IReadOnlyList<string> supported) =>
        new("binary", "sha", 1, DateTime.MinValue, "1.37.0",
            new[] { "Async DNS" }, supported, DateTime.MinValue);

    private static readonly IReadOnlyList<string> AllMethods = new[] { "none", "prealloc", "trunc", "falloc" };

    [Fact]
    public void DefaultFactorySettings_FileAllocation_IsNone_ByteIdenticalToGolden()
    {
        var result = TorrentOptionBuilder.Build(new TorrentSettings()).Options;

        Assert.Equal("none", result["file-allocation"]);
    }

    [Fact]
    public void AutoByVolume_Ntfs_ProbeConfirmsFalloc_EmitsFalloc()
    {
        var settings = new TorrentSettings
        {
            FileAllocation = TorrentFileAllocationMode.AutoByVolume,
            AutoFileAllocationByVolume = false
        };
        var inspector = new FakeFilesystemInspector("NTFS", 10L * 1024 * 1024 * 1024);

        var built = TorrentOptionBuilder.Build(settings, targetDirectory: @"C:\downloads", inspector: inspector,
            capabilities: Capabilities(AllMethods)).Options;

        Assert.Equal("falloc", built["file-allocation"]);
    }

    [Fact]
    public void LegacyAutoFileAllocationByVolume_Ntfs_ProbeConfirmsFalloc_EmitsFalloc()
    {
        var settings = new TorrentSettings { AutoFileAllocationByVolume = true };
        var inspector = new FakeFilesystemInspector("ntfs", 10L * 1024 * 1024 * 1024); // case-insensitive

        var built = TorrentOptionBuilder.Build(settings, targetDirectory: @"C:\downloads", inspector: inspector,
            capabilities: Capabilities(AllMethods)).Options;

        Assert.Equal("falloc", built["file-allocation"]);
    }

    [Fact]
    public void AutoByVolume_Ntfs_ProbeDoesNotConfirmFalloc_EmitsNone()
    {
        var settings = new TorrentSettings { FileAllocation = TorrentFileAllocationMode.AutoByVolume };
        var inspector = new FakeFilesystemInspector("NTFS", 10L * 1024 * 1024 * 1024);

        var built = TorrentOptionBuilder.Build(settings, targetDirectory: @"C:\downloads", inspector: inspector,
            capabilities: Capabilities(new[] { "none", "prealloc" })).Options;

        Assert.Equal("none", built["file-allocation"]);
    }

    [Fact]
    public void AutoByVolume_NonNtfs_EmitsNone_EvenWhenProbeWouldSupportFalloc()
    {
        foreach (var format in new[] { "FAT32", "FAT16", "vfat", "exFAT", "ReFS", "unknown-format-42" })
        {
            var settings = new TorrentSettings { FileAllocation = TorrentFileAllocationMode.AutoByVolume };
            var inspector = new FakeFilesystemInspector(format, 10L * 1024 * 1024 * 1024);

            var built = TorrentOptionBuilder.Build(settings, targetDirectory: @"C:\downloads",
                inspector: inspector, capabilities: Capabilities(AllMethods)).Options;

            Assert.Equal("none", built["file-allocation"]);
        }
    }

    [Fact]
    public void AutoByVolume_VolumeProbeThrows_EmitsNone()
    {
        var settings = new TorrentSettings { FileAllocation = TorrentFileAllocationMode.AutoByVolume };
        var inspector = new FakeNtfsFailureInspector();

        var built = TorrentOptionBuilder.Build(settings, targetDirectory: @"C:\downloads",
            inspector: inspector, capabilities: Capabilities(AllMethods)).Options;

        Assert.Equal("none", built["file-allocation"]);
    }

    [Fact]
    public void AutoByVolume_NoTargetDirectory_EmitsNone()
    {
        var settings = new TorrentSettings { FileAllocation = TorrentFileAllocationMode.AutoByVolume };

        var built = TorrentOptionBuilder.Build(settings, capabilities: Capabilities(AllMethods)).Options;

        Assert.Equal("none", built["file-allocation"]);
    }

    [Fact]
    public void ExplicitFalloc_ProbeDoesNotSupport_DegradesToNone()
    {
        var settings = new TorrentSettings
        {
            FileAllocation = TorrentFileAllocationMode.Falloc,
            AutoFileAllocationByVolume = false
        };

        var built = TorrentOptionBuilder.Build(settings, capabilities: Capabilities(new[] { "none", "prealloc" })).Options;

        Assert.Equal("none", built["file-allocation"]);
    }

    [Fact]
    public void ExplicitFalloc_ProbeSupports_EmitsFalloc()
    {
        var settings = new TorrentSettings
        {
            FileAllocation = TorrentFileAllocationMode.Falloc,
            AutoFileAllocationByVolume = false
        };

        var built = TorrentOptionBuilder.Build(settings, capabilities: Capabilities(AllMethods)).Options;

        Assert.Equal("falloc", built["file-allocation"]);
    }

    [Fact]
    public void ExplicitPrealloc_UnconditionallyEmitsPrealloc()
    {
        var settings = new TorrentSettings
        {
            FileAllocation = TorrentFileAllocationMode.Prealloc,
            AutoFileAllocationByVolume = false
        };

        var built = TorrentOptionBuilder.Build(settings, capabilities: Capabilities(new[] { "none" })).Options;

        Assert.Equal("prealloc", built["file-allocation"]);
    }

    [Fact]
    public void EnumAppendedAutoByVolumeValue_DoesNotShiftExistingIntegerAssignments()
    {
        // Golden invariant: None=0, Prealloc=1, Falloc=2 untouched; the new
        // member AutoByVolume=3 is appended.
        Assert.Equal(0, (int)TorrentFileAllocationMode.None);
        Assert.Equal(1, (int)TorrentFileAllocationMode.Prealloc);
        Assert.Equal(2, (int)TorrentFileAllocationMode.Falloc);
        Assert.Equal(3, (int)TorrentFileAllocationMode.AutoByVolume);
    }
}
