using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class BrowserCaptureDedupeTests
{
    private static DownloadRow MakeRow(
        DownloadState state = DownloadState.Running,
        string targetPath = @"C:\Downloads\Report.pdf",
        long totalSize = 10240,
        string parentUrl = "https://example.com/downloads",
        string sourceUrl = "blob:https://example.com/1234",
        DateTime? lastAttemptUtc = null)
    {
        var row = new DownloadRow
        {
            Url = "http://127.0.0.1:50000/download/abc?token=tok1",
            TargetPath = targetPath,
            ParentUrl = parentUrl,
            SourceUrl = sourceUrl
        };
        row.NoteProgress(0, totalSize);
        row.State = state;
        if (lastAttemptUtc is { } ts)
        {
            row.StampLastAttempt(ts);
        }
        return row;
    }

    [Theory]
    [InlineData(DownloadState.Running)]
    [InlineData(DownloadState.Paused)]
    [InlineData(DownloadState.Queued)]
    [InlineData(DownloadState.Probing)]
    public void IsDuplicateBrowserCaptureRow_MatchingActiveRow_ReturnsTrue(DownloadState activeState)
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(
            state: activeState,
            targetPath: @"C:\Downloads\Report.pdf",
            totalSize: 10240,
            parentUrl: "https://example.com/downloads",
            sourceUrl: "blob:https://example.com/first",
            lastAttemptUtc: now - TimeSpan.FromSeconds(30));

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "HTTPS://EXAMPLE.COM/downloads",
            sourceUrl: "blob:https://example.com/second",
            utcNow: now);

        Assert.True(duplicate);
    }

    [Fact]
    public void IsDuplicateBrowserCaptureRow_DifferentSize_ReturnsFalse()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(totalSize: 10240, lastAttemptUtc: now - TimeSpan.FromSeconds(10));

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 20480,
            parentUrl: "https://example.com/downloads",
            sourceUrl: "blob:https://example.com/1234",
            utcNow: now);

        Assert.False(duplicate);
    }

    [Theory]
    [InlineData(DownloadState.Completed)]
    [InlineData(DownloadState.Error)]
    [InlineData(DownloadState.Cancelled)]
    [InlineData(DownloadState.Stalled)]
    public void IsDuplicateBrowserCaptureRow_NonActiveState_ReturnsFalse(DownloadState state)
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(state: state, lastAttemptUtc: now - TimeSpan.FromSeconds(10));

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "https://example.com/downloads",
            sourceUrl: "blob:https://example.com/1234",
            utcNow: now);

        Assert.False(duplicate);
    }

    [Fact]
    public void IsDuplicateBrowserCaptureRow_OlderThanWindow_ReturnsFalse()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(lastAttemptUtc: now - TimeSpan.FromSeconds(121));

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "https://example.com/downloads",
            sourceUrl: "blob:https://example.com/1234",
            utcNow: now);

        Assert.False(duplicate);
    }

    [Fact]
    public void IsDuplicateBrowserCaptureRow_MissingTimestamp_ReturnsFalse()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(state: DownloadState.Queued, lastAttemptUtc: null);

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "https://example.com/downloads",
            sourceUrl: "blob:https://example.com/1234",
            utcNow: now);

        Assert.False(duplicate);
    }

    [Fact]
    public void IsDuplicateBrowserCaptureRow_DifferentParentUrl_ReturnsFalse()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(
            parentUrl: "https://example.com/page-a",
            lastAttemptUtc: now - TimeSpan.FromSeconds(10));

        var duplicate = DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "https://example.com/page-b",
            sourceUrl: "blob:https://example.com/1234",
            utcNow: now);

        Assert.False(duplicate);
    }

    [Fact]
    public void IsDuplicateBrowserCaptureRow_EmptyParentUrlFallsBackToSourceUrl()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var existing = MakeRow(
            parentUrl: "",
            sourceUrl: "https://cdn.example.com/file.zip",
            lastAttemptUtc: now - TimeSpan.FromSeconds(10));

        Assert.True(DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "",
            sourceUrl: "https://cdn.example.com/file.zip",
            utcNow: now));

        Assert.False(DownloadManager.IsDuplicateBrowserCaptureRow(
            existing,
            rawFileName: "Report.pdf",
            expectedTotalSize: 10240,
            parentUrl: "",
            sourceUrl: "https://cdn.example.com/other.zip",
            utcNow: now));
    }

    [Fact]
    public async Task AddFromUrlHeldAsync_DuplicateBrowserStream_ReturnsExistingRowWithoutCreatingSecondRow()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-dedupe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var manager = new DownloadManager(
                () => new AppSettings { DefaultDirectory = tempRoot, TempDirectory = tempRoot },
                () => { });

            var first = await manager.AddFromUrlHeldAsync(
                "http://127.0.0.1:50000/download/session1?token=aaa",
                directory: tempRoot,
                connections: 1,
                fileNameOverride: "archive.zip",
                referrer: "https://example.com/downloads",
                streamType: "browser-stream",
                sourceUrl: "blob:https://example.com/item1",
                expectedFileSize: 54321);
            first.StampLastAttempt(DateTime.UtcNow);

            var second = await manager.AddFromUrlHeldAsync(
                "http://127.0.0.1:50000/download/session2?token=bbb",
                directory: tempRoot,
                connections: 1,
                fileNameOverride: "archive.zip",
                referrer: "https://example.com/downloads",
                streamType: "browser-stream",
                sourceUrl: "blob:https://example.com/item2",
                expectedFileSize: 54321);

            Assert.Same(first, second);
            Assert.Single(manager.Rows);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task AddFromUrlHeldAsync_BrowserStreamWithNullConnections_UsesSettingsResolvedDefault()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gannet-bs-conns-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var settings = new AppSettings
            {
                DefaultDirectory = tempRoot,
                TempDirectory = tempRoot,
                DefaultConnections = 8
            };
            var manager = new DownloadManager(() => settings, () => { });

            const string bridgeUrl = "http://127.0.0.1:50000/download/session-conns?token=tok";
            var row = await manager.AddFromUrlHeldAsync(
                bridgeUrl,
                directory: tempRoot,
                connections: null,
                fileNameOverride: "archive.zip",
                referrer: "https://example.com/downloads",
                streamType: "browser-stream",
                sourceUrl: "blob:https://example.com/item1",
                expectedFileSize: 54321);

            Assert.Equal(settings.ResolveConnectionsForUrl(bridgeUrl, null), row.Connections);
            Assert.Equal(8, row.Connections);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
