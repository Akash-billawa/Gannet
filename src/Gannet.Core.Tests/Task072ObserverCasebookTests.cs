using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Casebook;
using Gannet.Core.Engine;
using Gannet.Core.Identity;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.72 Phases B/C/D: Observer state machine, log-tap, casebook pins.
public sealed class Task072ObserverCasebookTests : IDisposable
{
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    public Task072ObserverCasebookTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j072b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "j.db"));
    }
    public void Dispose() { _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private static TorrentStateTransitionEngine.Status St(bool seeder = false, long completed = 100,
        string status = "active", bool verify = false, long? verified = null, int code = 0)
        => new(1000, completed, 0, 0, 5, seeder ? 1 : 0, seeder, code, code > 0 ? "err" : null, null, verified, verify, status);

    [Fact]
    public void Observer_PollsActiveEvery1500ms_IdleEvery5000ms()
    {
        var o = new TorrentObserver(_journal);
        Assert.Equal(TorrentObserverSizingBudget.ActivePollIntervalMs, o.PollTierMs(true));
        Assert.Equal(TorrentObserverSizingBudget.IdlePollIntervalMs, o.PollTierMs(false));
    }

    [Fact]
    public void Observer_UsesNarrowKeysOnly_NoBitfield()
    {
        var s = new ObserverPollScheduler();
        Assert.Contains("completedLength", s.NarrowKeys);
        Assert.True(s.RequestsForbiddenKey("bitfield"));
        Assert.True(s.RequestsForbiddenKey("getPeers"));
        Assert.True(s.RequestsForbiddenKey("files"));
        Assert.False(s.RequestsForbiddenKey("seeder"));
    }

    [Fact]
    public void Observer_DetectsActiveToSeeding_WhenSeederTrue()
    {
        var e = new TorrentStateTransitionEngine();
        Assert.Equal("Seeding", e.Classify(St(seeder: true, status: "active")));
        Assert.Equal("Running", e.Classify(St(status: "active")));
    }

    [Fact]
    public void Observer_ExcludesAllocatingFromStallAndEta()
    {
        var e = new TorrentStateTransitionEngine();
        Assert.Equal("Allocating", e.Classify(St(completed: 0), onDiskBytes: 250));
        Assert.False(TorrentStateTransitionEngine.IsActiveDownload(St(seeder: true)));
    }

    [Fact]
    public void Observer_EmitsVerifying_WhenVerifiedLengthPresent()
        => Assert.Equal("Verifying", new TorrentStateTransitionEngine().Classify(St(verify: true)));

    [Fact]
    public void Observer_DebouncesError_RequiresEventOrTwoSamples()
    {
        var e = new TorrentStateTransitionEngine();
        var err = St(status: "error", code: 9);
        Assert.Null(e.Evaluate("r", err)); // first sample held
        Assert.Null(e.Evaluate("r", err)); // second sample still held (needs 2 consecutive)
        var t = e.Evaluate("r", err);       // third -> emit
        Assert.NotNull(t);
        Assert.Equal("Error", t!.To);
    }

    [Fact]
    public void Observer_RemapsGid_OnReAdd()
    {
        var m = new TorrentIdentityMap();
        m.Bind("r1", "gid-old");
        m.Bind("r1", "gid-new");
        Assert.Equal("r1", m.Resolve("gid-new"));
        Assert.Equal(2, m.History("r1").Count);
        Assert.True(m.IsRemap("r1", "gid-old"));
    }

    [Fact]
    public void Observer_ReconcilesOnStartup_WithoutDuplicateEvents()
    {
        var o = new TorrentObserver(_journal);
        Assert.True(o.ReconcileState("r1", "g1", "Running"));
        Assert.False(o.ReconcileState("r1", "g1", "Running"));
        Assert.Equal(1, _journal.Count());
    }

    [Fact]
    public void LogTap_RedactsToSchemeHostPort()
    {
        var tap = new TorrentLogTap();
        var red = tap.RedactLine("errorCode=19 https://tracker.example:1337/announce?passkey=SECRET failed");
        Assert.NotNull(red);
        Assert.Contains("https://tracker.example:1337", red);
        Assert.DoesNotContain("SECRET", red);
        Assert.DoesNotContain("?", red);
    }

    [Fact]
    public void LogTap_IgnoresBenignLines() => Assert.Null(new TorrentLogTap().RedactLine("all ok, downloading fine"));

    [Fact]
    public void Casebook_MapsAllRequiredCodes()
    {
        foreach (var c in Aria2ErrorCodeCasebook.RequiredCodes)
        {
            var e = Aria2ErrorCodeCasebook.Lookup(c);
            Assert.Equal(c, e.code);
            Assert.False(string.IsNullOrEmpty(e.doctor_cause));
        }
    }

    [Fact]
    public void Casebook_UnknownCode_FallsToNeedsAttention()
    {
        var e = Aria2ErrorCodeCasebook.Lookup(999);
        Assert.Equal("needs_attention", e.hold_reason);
        Assert.Contains("unmapped", e.doctor_cause, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(9, "not_enough_space")]
    [InlineData(12, "duplicate_infohash")]
    [InlineData(13, "file_exists")]
    [InlineData(14, "rename_failed")]
    [InlineData(19, "dns_failure")]
    [InlineData(27, "invalid_magnet")]
    [InlineData(28, "option_rejected")]
    public void Casebook_CodeMappings(int code, string hold)
        => Assert.Equal(hold, Aria2ErrorCodeCasebook.Lookup(code).hold_reason);

    [Fact]
    public void Casebook_EveryEntry_HasEvidenceFieldsConfidenceAndOneTest()
    {
        foreach (var c in Aria2ErrorCodeCasebook.RequiredCodes)
        {
            var e = Aria2ErrorCodeCasebook.Lookup(c);
            Assert.NotEmpty(e.doctor_evidence_fields);
            Assert.Contains(e.confidence, new[] { "High", "Medium", "Low" });
            Assert.False(string.IsNullOrEmpty(e.one_test));
            Assert.Equal("Suggest", e.autonomy_suggestion);
        }
    }

    [Fact]
    public void Casebook_DoctorCard_MaxThreeDiagnoses_WithSampleAge()
    {
        var cards = DoctorCardFactory.Build(13, "as of 12:00:00Z");
        Assert.NotEmpty(cards);
        Assert.True(cards.Count <= 3);
        Assert.Contains("as of", cards[0].SampleAge);
    }
}
