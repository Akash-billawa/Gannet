using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class TorrentSelectionSummaryHelperTests
{
    [Fact]
    public void SingleFile_Selected_DoesNotSayLargestSelected()
    {
        const long size = 859846823L; // ~820 MB
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 1,
            totalBytes: size,
            selectedCount: 1,
            selectedBytes: size,
            largestFileLength: size,
            isLargestSelected: true);

        Assert.Equal("1 file · 820.0 MB", detail);
        Assert.DoesNotContain("largest", detail, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SingleFile_Unselected_ReportsNoFilesSelected()
    {
        const long size = 859846823L;
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 1,
            totalBytes: size,
            selectedCount: 0,
            selectedBytes: 0,
            largestFileLength: size,
            isLargestSelected: false);

        Assert.Equal("1 file · 820.0 MB · no files selected", detail);
        Assert.DoesNotContain("largest", detail, System.StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MultiFile_AllSelected_ReportsAllSelected()
    {
        const long total = 3L * 1024 * 1024 * 1024; // 3 GB
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 5,
            totalBytes: total,
            selectedCount: 5,
            selectedBytes: total,
            largestFileLength: 2L * 1024 * 1024 * 1024,
            isLargestSelected: false);

        Assert.Equal("5 files · 3.00 GB · all selected", detail);
    }

    [Fact]
    public void MultiFile_OnlyLargestSelected_AccuratelyReportsLargestSelected()
    {
        const long total = 3L * 1024 * 1024 * 1024;
        const long largest = 2L * 1024 * 1024 * 1024;
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 5,
            totalBytes: total,
            selectedCount: 1,
            selectedBytes: largest,
            largestFileLength: largest,
            isLargestSelected: true);

        Assert.Equal("5 files · 3.00 GB · largest selected (2.00 GB)", detail);
    }

    [Fact]
    public void MultiFile_SubsetSelected_ReportsCountAndSize()
    {
        const long total = 3L * 1024 * 1024 * 1024;
        const long subset = 1500L * 1024 * 1024;
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 5,
            totalBytes: total,
            selectedCount: 2,
            selectedBytes: subset,
            largestFileLength: 2L * 1024 * 1024 * 1024,
            isLargestSelected: false);

        Assert.Equal("5 files · 3.00 GB · 2 selected (1.46 GB)", detail);
    }

    [Fact]
    public void MultiFile_NoneSelected_ReportsNone()
    {
        const long total = 3L * 1024 * 1024 * 1024;
        var detail = TorrentSelectionSummaryHelper.FormatResolutionDetail(
            totalFilesCount: 5,
            totalBytes: total,
            selectedCount: 0,
            selectedBytes: 0,
            largestFileLength: 2L * 1024 * 1024 * 1024,
            isLargestSelected: false);

        Assert.Equal("5 files · 3.00 GB · no files selected", detail);
    }
}
