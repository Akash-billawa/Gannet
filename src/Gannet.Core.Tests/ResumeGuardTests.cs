using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Core.Tests;

public class ResumeGuardTests
{
    private const string LastModified = "Wed, 21 Oct 2026 12:00:00 GMT";

    private static DownloadJournalData Journal(
        long size = 1024,
        string? etag = "\"abc\"",
        string? lastModified = LastModified,
        bool acceptRanges = true) => new()
    {
        Url = "http://127.0.0.1:32414/download/resume.bin",
        TotalSize = size,
        ETag = etag,
        LastModified = lastModified,
        AcceptRanges = acceptRanges
    };

    private static DownloadJournalData Probe(
        long size = 1024,
        string? etag = "\"abc\"",
        string? lastModified = LastModified,
        bool acceptRanges = true) => new()
    {
        Url = "http://127.0.0.1:32414/download/resume.bin",
        TotalSize = size,
        ETag = etag,
        LastModified = lastModified,
        AcceptRanges = acceptRanges
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SizeChange_Restarts_EvenWhenIgnoreModificationTime(bool ignoreModificationTime)
    {
        var decision = ResumeGuard.Decide(
            Journal(size: 1024),
            Probe(size: 1025),
            ignoreModificationTime);

        Assert.Equal(ResumeDecision.Restart, decision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ETagChange_Restarts_EvenWhenIgnoreModificationTime(bool ignoreModificationTime)
    {
        var decision = ResumeGuard.Decide(
            Journal(etag: "\"abc\""),
            Probe(etag: "\"def\""),
            ignoreModificationTime);

        Assert.Equal(ResumeDecision.Restart, decision);
    }

    [Fact]
    public void LastModifiedOnly_ChangeRestarts_WhenIgnoreOptionIsOff()
    {
        var decision = ResumeGuard.Decide(
            Journal(lastModified: "Wed, 21 Oct 2026 12:00:00 GMT"),
            Probe(lastModified: "Thu, 22 Oct 2026 12:00:00 GMT"),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Restart, decision);
    }

    [Fact]
    public void LastModifiedOnly_ChangeContinues_WhenIgnoreOptionIsOn()
    {
        var decision = ResumeGuard.Decide(
            Journal(lastModified: "Wed, 21 Oct 2026 12:00:00 GMT"),
            Probe(lastModified: "Thu, 22 Oct 2026 12:00:00 GMT"),
            ignoreModificationTime: true);

        Assert.Equal(ResumeDecision.Continue, decision);
    }

    [Fact]
    public void MatchingValidators_Continue()
    {
        var decision = ResumeGuard.Decide(
            Journal(),
            Probe(),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Continue, decision);
    }

    [Theory]
    [InlineData(null, "\"abc\"", LastModified, LastModified)]
    [InlineData("\"abc\"", null, LastModified, LastModified)]
    [InlineData("\"abc\"", "\"abc\"", null, LastModified)]
    [InlineData("\"abc\"", "\"abc\"", LastModified, null)]
    [InlineData(null, null, null, null)]
    public void AbsentValidators_DoNotForceRestart(string? journalEtag, string? probeEtag,
        string? journalLastModified, string? probeLastModified)
    {
        var decision = ResumeGuard.Decide(
            Journal(etag: journalEtag, lastModified: journalLastModified),
            Probe(etag: probeEtag, lastModified: probeLastModified),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Continue, decision);
    }

    [Fact]
    public void LostRangeSupport_Restarts()
    {
        var decision = ResumeGuard.Decide(
            Journal(acceptRanges: true),
            Probe(acceptRanges: false),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Restart, decision);
    }

    [Fact]
    public void RangeSupportAlreadyAbsent_Continues()
    {
        var decision = ResumeGuard.Decide(
            Journal(acceptRanges: false),
            Probe(acceptRanges: true),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Continue, decision);
    }

    [Fact]
    public void LastModifiedFormats_CompareAsUtcInstants()
    {
        var decision = ResumeGuard.Decide(
            Journal(lastModified: "Wed, 21 Oct 2026 12:00:00 GMT"),
            Probe(lastModified: "2026-10-21T12:00:00Z"),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Continue, decision);
    }

    [Fact]
    public void UnparsableLastModified_FallsBackToOrdinalComparison()
    {
        var decision = ResumeGuard.Decide(
            Journal(lastModified: "not-a-date"),
            Probe(lastModified: "also-not-a-date"),
            ignoreModificationTime: false);

        Assert.Equal(ResumeDecision.Restart, decision);
    }
}
