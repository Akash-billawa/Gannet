using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Seeding;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — SeedController pins (Gate + PositionRestorer + payload safety).
public sealed class Task080ControllerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly SeedController _ctrl;

    public Task080ControllerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j080c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _ctrl = new SeedController(_journal);
    }
    public void Dispose() { _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private const TorrentAutonomyLevel Auto = TorrentAutonomyLevel.Automatic;

    [Fact] public void Controller_PauseSeedThroughGate()
    {
        var r = _ctrl.PauseSeed("a", _ => true, Auto, false, Now);
        Assert.True(r.Allowed);
        Assert.NotEmpty(_journal.Query(kind: "gate.decision"));
        Assert.NotEmpty(_journal.Query(kind: "seed.paused"));
    }

    [Fact] public void Controller_ResumeSeedThroughGate()
    {
        var r = _ctrl.ResumeSeed("a", _ => true, _ => true, Auto, false, Now);
        Assert.True(r.Allowed);
        Assert.NotEmpty(_journal.Query(kind: "seed.resumed"));
    }

    [Fact] public void Controller_ResumeSeedFiresPositionRestorer()
    {
        var r = _ctrl.ResumeSeed("a", _ => true, _ => true, Auto, false, Now);
        Assert.True(r.PositionRestored);
        var ev = _journal.Query(kind: "seed.resumed")[0];
        Assert.Contains("\"position_restored\":true", ev.evidence_json);
    }

    [Fact] public void Controller_ForceStopPreservesPayload()
    {
        var r = _ctrl.ForceStopSeed("a", _ => true, Auto, false, Now);
        Assert.True(r.Allowed);
        var ev = _journal.Query(kind: "seed.stopped")[0];
        Assert.Contains("payload_preserved", ev.evidence_json);
        Assert.Contains("\"reason\":\"user_force\"", ev.evidence_json);
    }

    [Fact] public void Controller_PrivateTrackerForceStopAskFirst()
    {
        var r = _ctrl.ForceStopSeed("a", _ => true, Auto, true, Now);
        Assert.False(r.Allowed);
        Assert.Contains("gate_refused", r.Reason);
        var gd = _journal.Query(kind: "gate.decision")[0];
        Assert.Contains("ask-first-required", gd.evidence_json);
    }

    [Fact] public void Controller_RefusedByGateCooldown()
    {
        var r = _ctrl.PauseSeed("a", _ => true, Auto, false, Now, Now.AddSeconds(-10), 0);
        Assert.False(r.Allowed);
        var gd = _journal.Query(kind: "gate.decision")[0];
        Assert.Contains("cooldown", gd.evidence_json);
    }
}
