using System.IO;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Shell.Tests;

public class DownloadProgressResumeTests
{
    private sealed class InMemoryRangeSource : IFileRangeSource
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;

        public InMemoryRangeSource(byte[] data, int chunkSize = 64 * 1024)
        {
            _data = data;
            _chunkSize = chunkSize;
        }

        public Task<Stream> OpenAsync(long from, long to, CancellationToken ct)
        {
            var length = (int)Math.Max(0, to - from + 1);
            return Task.FromResult<Stream>(new ChunkedReadStream(_data, (int)from, length, _chunkSize));
        }

        private sealed class ChunkedReadStream : Stream
        {
            private readonly byte[] _data;
            private readonly int _end;
            private readonly int _chunkSize;
            private int _pos;

            public ChunkedReadStream(byte[] data, int start, int length, int chunkSize)
            {
                _data = data;
                _pos = start;
                _end = Math.Min(data.Length, start + length);
                _chunkSize = chunkSize;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => _end;
            public override long Position { get => _pos; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_pos >= _end) return 0;
                var n = Math.Min(Math.Min(count, _chunkSize), _end - _pos);
                Buffer.BlockCopy(_data, _pos, buffer, offset, n);
                _pos += n;
                return n;
            }
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Yield();
                if (_pos >= _end) return 0;
                var n = Math.Min(Math.Min(buffer.Length, _chunkSize), _end - _pos);
                _data.AsSpan(_pos, n).CopyTo(buffer.Span);
                _pos += n;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    [Fact]
    public void ResumeMonotonicity_CumulativeTotalsAboveSeed_NeverDip()
    {
        var row = new DownloadRow();
        row.SetTerminated(DownloadState.Running);

        // Seed at 22.7%
        const long total = 10_000_000;
        const long pausedBytes = 2_270_000;
        row.NoteProgress(0, total);
        row.NoteProgress(pausedBytes, total);
        Assert.Equal(22.7, row.Percent, precision: 4);

        row.SetTerminated(DownloadState.Paused);
        Assert.Equal(22.7, row.Percent, precision: 4);

        // Resume: transition through Queued -> Probing -> Running, then feed cumulative totals >= seed
        row.SetTerminated(DownloadState.Queued);
        Assert.Equal(22.7, row.Percent, precision: 4);
        row.SetTerminated(DownloadState.Probing);
        Assert.Equal(22.7, row.Percent, precision: 4);
        row.SetTerminated(DownloadState.Running);
        Assert.Equal(22.7, row.Percent, precision: 4);

        double previous = row.Percent;
        long[] resumedTotals = [2_270_000, 2_280_000, 2_510_000, 5_000_000, 9_990_000];
        foreach (var bytes in resumedTotals)
        {
            row.NoteProgress(bytes, total);
            Assert.True(row.Percent >= 22.7, $"Expected >= 22.7% after resume, got {row.Percent:F4}%");
            Assert.True(row.Percent >= previous, $"Percent regressed from {previous:F4}% to {row.Percent:F4}%");
            previous = row.Percent;
        }
    }

    [Fact]
    public void PausedAccuracy_MatchesActualBytesAndPreservesFloor()
    {
        var row = new DownloadRow();
        row.SetTerminated(DownloadState.Running);

        const long total = 8_000_000;
        const long downloaded = 1_816_000; // 22.7%
        row.NoteProgress(downloaded, total);
        row.SetTerminated(DownloadState.Paused);

        var expectedPct = 100.0 * downloaded / total;
        Assert.Equal(downloaded, row.Downloaded);
        Assert.Equal(total, row.TotalSize);
        Assert.Equal(expectedPct, row.Percent, precision: 6);
        Assert.Equal($"{expectedPct:F1}%", row.PercentText);

        // Resuming and pausing again with additional bytes preserves cumulative total (no session-only under-count)
        row.SetTerminated(DownloadState.Running);
        const long afterSecondLeg = 2_008_000; // 25.1%
        row.NoteProgress(afterSecondLeg, total);
        row.SetTerminated(DownloadState.Paused);

        var expectedSecondPct = 100.0 * afterSecondLeg / total;
        Assert.Equal(afterSecondLeg, row.Downloaded);
        Assert.Equal(expectedSecondPct, row.Percent, precision: 6);
        Assert.Equal("25.1%", row.PercentText);
    }

    [Fact]
    public void FreshStartRetryRedownload_NoteProgressZeroResetsFloor()
    {
        var row = new DownloadRow();
        row.SetTerminated(DownloadState.Running);

        const long total = 4_000_000;
        row.NoteProgress(2_500_000, total); // 62.5%
        Assert.Equal(62.5, row.Percent, precision: 4);

        // Genuine restart / retry / redownload emits NoteProgress(0, total)
        row.NoteProgress(0, total);
        Assert.Equal(0, row.Downloaded);
        Assert.Equal(0.0, row.Percent, precision: 6);
        Assert.Equal("0.0%", row.PercentText);

        // Subsequent progress tracks from 0 rather than staying pinned at 62.5%
        row.NoteProgress(40_000, total);
        Assert.Equal(1.0, row.Percent, precision: 4);
    }

    [Fact]
    public void UninterruptedParity_ContiguousSequenceMatchesExactRatio()
    {
        var row = new DownloadRow();
        row.SetTerminated(DownloadState.Running);

        const long total = 1_000_000;
        row.NoteProgress(0, total);
        Assert.Equal(0.0, row.Percent, precision: 6);

        for (long done = 50_000; done <= 950_000; done += 50_000)
        {
            row.NoteProgress(done, total);
            Assert.Equal(100.0 * done / total, row.Percent, precision: 6);
        }

        row.NoteProgress(total, total);
        Assert.Equal(99.9, row.Percent, precision: 6);

        row.SetTerminated(DownloadState.Completed);
        Assert.Equal(100.0, row.Percent, precision: 6);
        Assert.Equal("100%", row.PercentDisplayText);
        Assert.Equal(1.0, row.ProgressValue, precision: 6);
    }

    [Fact]
    public void RunningCapAndTerminal100AndTotalGrowsClamp_BehaveAsExpected()
    {
        var row = new DownloadRow();
        row.SetTerminated(DownloadState.Running);

        // Running never advertises 100.0%
        row.NoteProgress(1_000_000, 1_000_000);
        Assert.Equal(99.9, row.Percent, precision: 6);
        Assert.Equal("99.9%", row.PercentText);
        Assert.Equal(0.999, row.ProgressValue, precision: 6);

        // Terminal Completed unlocks 100.0%
        row.SetTerminated(DownloadState.Completed);
        Assert.Equal(100.0, row.Percent, precision: 6);
        Assert.Equal("100.0%", row.PercentText);
        Assert.Equal("100%", row.PercentDisplayText);
        Assert.Equal(1.0, row.ProgressValue, precision: 6);

        // When _total grows materially, floor re-anchors to new denominator
        var growingRow = new DownloadRow();
        growingRow.SetTerminated(DownloadState.Running);
        growingRow.NoteProgress(500_000, 1_000_000); // 50%
        Assert.Equal(50.0, growingRow.Percent, precision: 4);

        growingRow.NoteProgress(500_000, 2_000_000); // 25%
        Assert.Equal(25.0, growingRow.Percent, precision: 4);

        // When downloaded > total, _total clamps up to downloaded
        growingRow.NoteProgress(2_500_000, 2_000_000);
        Assert.Equal(2_500_000, growingRow.TotalSize);
        Assert.Equal(99.9, growingRow.Percent, precision: 4);
    }

    [Fact]
    public async Task SegmentedDownloader_PartialSegmentsOnResume_PreservesMonotonicPercentAndAccuratePause()
    {
        // 8 MB payload split into 8 segments of 1 MB each; pause before any segment finishes
        const long totalSize = 8L * 1024 * 1024;
        var payload = new byte[totalSize];
        new Random(42).NextBytes(payload);

        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-bug001-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stagedPath = Path.Combine(tempDir, "file.bin.rdmpart");
        var journalPath = Path.Combine(tempDir, "file.json");

        try
        {
            var plan = new DownloadJournalData
            {
                Url = "https://example.invalid/file.bin",
                TotalSize = totalSize,
                AcceptRanges = true,
                StartedAt = DateTime.UtcNow,
                Segments = Segmentation.PlanSegments(totalSize, 8)
            };
            Assert.Equal(8, plan.Segments.Count);

            var source = new InMemoryRangeSource(payload, chunkSize: 32 * 1024);
            var row = new DownloadRow
            {
                Url = plan.Url,
                TargetPath = Path.Combine(tempDir, "file.bin"),
                JournalPath = journalPath
            };
            row.SetTerminated(DownloadState.Running);

            // Leg 1: pause around ~22.7% while all 8 segments are partial (none completed)
            using (var cts1 = new CancellationTokenSource())
            {
                var leg1 = new SegmentedDownloader(source, plan, journalPath, new SegmentedDownloaderOptions { ConnectionCount = 8 });
                leg1.Progress += p =>
                {
                    row.NoteProgress(p.DownloadedBytes, p.TotalBytes);
                    if (p.DownloadedBytes >= totalSize * 227 / 1000 && !cts1.IsCancellationRequested)
                    {
                        cts1.Cancel();
                    }
                };
                var r1 = await leg1.RunAsync(stagedPath, cts1.Token);
                Assert.True(r1.Cancelled);
                Assert.False(r1.Completed);
            }
            row.SetTerminated(DownloadState.Paused);

            var journal1 = JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journalPath))!;
            Assert.All(journal1.Segments, s => Assert.NotEqual(SegmentStatus.Completed, s.Status));
            var diskBytesLeg1 = journal1.Segments.Sum(s => s.Downloaded);
            Assert.True(diskBytesLeg1 >= totalSize * 227 / 1000);
            Assert.Equal(diskBytesLeg1, row.Downloaded);
            var pausedPct1 = row.Percent;
            Assert.Equal(100.0 * diskBytesLeg1 / totalSize, pausedPct1, precision: 6);

            // Leg 2: resume from journal; verify seeded TotalDownloaded == diskBytesLeg1 and no % dip
            row.SetTerminated(DownloadState.Running);
            var observedPercentsLeg2 = new List<double>();
            using (var cts2 = new CancellationTokenSource())
            {
                var leg2 = new SegmentedDownloader(source, journal1, journalPath, new SegmentedDownloaderOptions { ConnectionCount = 8 });
                Assert.Equal(diskBytesLeg1, leg2.TotalDownloaded);

                leg2.Progress += p =>
                {
                    row.NoteProgress(p.DownloadedBytes, p.TotalBytes);
                    observedPercentsLeg2.Add(row.Percent);
                    if (p.DownloadedBytes >= totalSize * 450 / 1000 && !cts2.IsCancellationRequested)
                    {
                        cts2.Cancel();
                    }
                };
                var r2 = await leg2.RunAsync(stagedPath, cts2.Token);
                Assert.True(r2.Cancelled);
            }
            row.SetTerminated(DownloadState.Paused);

            Assert.NotEmpty(observedPercentsLeg2);
            Assert.All(observedPercentsLeg2, pct => Assert.True(pct >= pausedPct1,
                $"Resumed percent {pct:F4}% dipped below paused {pausedPct1:F4}%"));

            var journal2 = JsonSerializer.Deserialize<DownloadJournalData>(File.ReadAllText(journalPath))!;
            var diskBytesLeg2 = journal2.Segments.Sum(s => s.Downloaded);
            Assert.Equal(diskBytesLeg2, row.Downloaded);
            Assert.Equal(100.0 * diskBytesLeg2 / totalSize, row.Percent, precision: 6);

            // Leg 3: resume to completion and verify exact byte-for-byte integrity and 100%
            row.SetTerminated(DownloadState.Running);
            var leg3 = new SegmentedDownloader(source, journal2, journalPath, new SegmentedDownloaderOptions { ConnectionCount = 8 });
            Assert.Equal(diskBytesLeg2, leg3.TotalDownloaded);
            leg3.Progress += p => row.NoteProgress(p.DownloadedBytes, p.TotalBytes);
            var r3 = await leg3.RunAsync(stagedPath);
            Assert.True(r3.Completed);
            Assert.Equal(99.9, row.Percent, precision: 6);

            row.NoteProgress(totalSize, totalSize);
            row.SetTerminated(DownloadState.Completed);
            Assert.Equal(100.0, row.Percent, precision: 6);
            Assert.Equal(payload, File.ReadAllBytes(stagedPath));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SegmentedDownloader_AcceptRangesFalse_SingleSegmentKeepsSeed_MultiSegmentResetsToZero()
    {
        var singlePlan = new DownloadJournalData
        {
            Url = "https://example.invalid/single.bin",
            TotalSize = 1_000_000,
            AcceptRanges = false,
            Segments = [new SegmentState { Index = 0, Start = 0, End = 999_999, Downloaded = 300_000, Status = SegmentStatus.Pending }]
        };
        var single = new SegmentedDownloader(new InMemoryRangeSource(new byte[1_000_000]), singlePlan,
            Path.Combine(Path.GetTempPath(), $"unused-{Guid.NewGuid():N}.json"));
        Assert.Equal(300_000, single.TotalDownloaded);

        var multiNoRangePlan = new DownloadJournalData
        {
            Url = "https://example.invalid/multi.bin",
            TotalSize = 1_000_000,
            AcceptRanges = false,
            Segments =
            [
                new SegmentState { Index = 0, Start = 0, End = 499_999, Downloaded = 500_000, Status = SegmentStatus.Completed },
                new SegmentState { Index = 1, Start = 500_000, End = 999_999, Downloaded = 100_000, Status = SegmentStatus.Pending }
            ]
        };
        var multi = new SegmentedDownloader(new InMemoryRangeSource(new byte[1_000_000]), multiNoRangePlan,
            Path.Combine(Path.GetTempPath(), $"unused-{Guid.NewGuid():N}.json"));
        Assert.Equal(0, multi.TotalDownloaded);
    }

    [Fact]
    public void StartRunAsync_SegmentedResumePath_SeedsWithoutEmittingZero()
    {
        var shellDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell"));
        var source = File.ReadAllText(Path.Combine(shellDir, "DownloadManager.cs"));

        var startMarker = "public async Task StartRunAsync(DownloadRow row, DownloadJournalData? probeData)";
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("public IReadOnlyList<ConnectionSnapshot>", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var body = source[start..end];
        Assert.DoesNotContain("NoteProgress(0", body, StringComparison.Ordinal);
        Assert.Contains("if (probeData is null && downloader.TotalDownloaded > row.Downloaded)", body, StringComparison.Ordinal);
        Assert.Contains("row.NoteProgress(downloader.TotalDownloaded, data.TotalSize);", body, StringComparison.Ordinal);
    }
}
