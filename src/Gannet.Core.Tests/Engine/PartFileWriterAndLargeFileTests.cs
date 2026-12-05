using System.Security.Cryptography;
using Gannet.Core.Engine;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

public class PartFileWriterAndLargeFileTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp21-part-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static async Task<(PartFileWriter Writer, CheckpointJournal Journal, string Root)> NewWriterAsync(
        Func<string, string>? format = null, Func<string, long>? free = null)
    {
        var root = NewRoot();
        var journal = new CheckpointJournal(new PersistenceOptions { DataRootPath = root });
        var writer = new PartFileWriter(new SafeFileGuard(), journal, format, free);
        await writer.OpenAsync(root, Path.Combine(root, "payload.rdmpart"), long.MaxValue, true);
        return (writer, journal, root);
    }

    [Fact]
    public async Task ConcurrentOutOfOrderSegmentWrites_ProduceByteIdenticalResult()
    {
        var (writer, journal, root) = await NewWriterAsync();
        try
        {
            var total = 8192;
            var expected = new byte[total];
            RandomNumberGenerator.Fill(expected);
            var id = Guid.NewGuid();
            var tasks = Enumerable.Range(0, 8).Select(seg => Task.Run(async () =>
            {
                var offset = seg * (total / 8);
                var length = total / 8;
                await writer.WriteSegmentAsync(id, seg, offset, expected.AsMemory(offset, length), null, false);
            }));
            await Task.WhenAll(tasks);
            var actual = await writer.ReadAtAsync(0, total);
            Assert.Equal(expected, actual);
            Assert.Equal(total, writer.CurrentPhysicalLength);
            Assert.Equal(SHA256.HashData(expected), SHA256.HashData(actual));
        }
        finally
        {
            await writer.DisposeAsync();
            await journal.DisposeAsync();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Theory]
    [InlineData(5_368_709_120L, 4_294_967_296L)]   // 5 GiB file, sentinel at exact 4 GiB boundary
    [InlineData(107_374_182_400L, 107_374_000_000L)] // 100 GiB file, far sentinel
    public async Task Sparse64BitOffsets_WriteAndReadBackWithoutAllocatingWholeFile(long total, long sentinelOffset)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root2 = NewRoot();
        var journal2 = new CheckpointJournal(new PersistenceOptions { DataRootPath = root2 });
        var writer = new PartFileWriter(new SafeFileGuard(), journal2);
        await writer.OpenAsync(root2, Path.Combine(root2, "payload.rdmpart"), total, true);
        var root = root2;
        try
        {
            var sentinel = new byte[512];
            RandomNumberGenerator.Fill(sentinel);
            var id = Guid.NewGuid();
            await writer.WriteSegmentAsync(id, 0, 0, sentinel, null, false);
            await writer.WriteSegmentAsync(id, 1, sentinelOffset, sentinel, null, false);
            Assert.Equal(sentinelOffset + sentinel.Length, writer.CurrentPhysicalLength);

            var read = await writer.ReadAtAsync(sentinelOffset, sentinel.Length);
            Assert.Equal(sentinel, read);
            var length = writer.CurrentPhysicalLength;
            Assert.True(length > int.MaxValue, "64-bit offset must be exercised");
        }
        finally
        {
            await writer.DisposeAsync();
            await journal2.DisposeAsync();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task Fat32AndFreeSpacePreChecks_TriggerExpectedFlags()
    {
        var root = Path.GetPathRoot(Path.GetFullPath(NewRoot()))!;
        var journal = new CheckpointJournal(new PersistenceOptions { DataRootPath = root });
        var fat32 = new PartFileWriter(new SafeFileGuard(), journal, _ => "FAT32", _ => long.MaxValue);
        var fat = fat32.CheckDiskAndFilesystem(root, 4_294_967_296L);
        Assert.True(fat.Fat32FileSizeLimitExceeded);
        Assert.Contains("FAT32", fat.Reason, StringComparison.OrdinalIgnoreCase);

        var low = new PartFileWriter(new SafeFileGuard(), journal, _ => "NTFS", _ => 1024);
        var disk = low.CheckDiskAndFilesystem(root, 1_000_000_000L);
        Assert.True(disk.InsufficientDiskSpace);
        Assert.True(disk.MissingBytes > 0);
        await journal.DisposeAsync();
    }
}
