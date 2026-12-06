using System;
using System.IO;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — RatioCalculator / RatioLedger pins.
public sealed class Task080RatioTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly string _db;
    private readonly RatioLedger _ledger;

    public Task080RatioTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j080r-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _db = Path.Combine(_dir, "ratio.db");
        _ledger = new RatioLedger(_db); _ledger.Open();
    }
    public void Dispose() { _ledger.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void RatioCalculator_MatchesAria2Formula()
        => Assert.Equal(0.5, RatioCalculator.Compute(50, 100));

    [Fact] public void RatioCalculator_IncludesStartupUploadLength()
        => Assert.Equal(60.0, RatioCalculator.IncludeStartup(10, 50));

    [Fact] public void RatioCalculator_ZeroCompletedLengthGuarded()
        => Assert.Equal(0.0, RatioCalculator.Compute(50, 0));

    [Fact] public void RatioCalculator_LedgerPersistsAcrossSessions()
    {
        var first = _ledger.Sample("reaadm-1", "abc", 50, 100, Now, Now);
        Assert.Single(first.Sessions);
        _ledger.Sample("reaadm-1", "abc", 150, 100, Now.AddMinutes(1), Now.AddMinutes(2));
        Assert.Equal(2, _ledger.Get("reaadm-1")!.Sessions.Count);
        _ledger.Dispose();
        using var again = new RatioLedger(_db); again.Open();
        Assert.Equal(1.5, again.Get("reaadm-1")!.LocalRatio);
    }

    [Fact] public void RatioCalculator_LocalRatioLabelAlwaysTrue()
    {
        var row = _ledger.Sample("reaadm-2", "def", 25, 100, Now, Now);
        Assert.True(row.LocalRatioLabel);
        Assert.Equal(0.25, row.LocalRatio);
    }
}
