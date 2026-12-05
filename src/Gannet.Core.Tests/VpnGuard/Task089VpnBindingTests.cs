using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.VpnGuard;

namespace Gannet.Core.Tests.VpnGuard;

// TASK 0.89 (F23 Slice 6): pure Core persistence & validation pins for
// BoundAdapterGuid and frozen VpnAction boundaries.
public sealed class Task089VpnBindingTests : IDisposable
{
    private readonly string _dir;

    public Task089VpnBindingTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "vpn089-bind-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string NewPath(string ext) => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);

    [Fact]
    public void BoundAdapterGuid_PersistsThroughVpnGuardStore()
    {
        var storePath = NewPath(".json");
        var journal = new TorrentJournal(NewPath(".db"));
        var store = new VpnGuardStore(storePath, journal);

        const string guid = "b1e0a2b0-1234-4c56-8def-0123456789ab";
        var saved = store.TrySave(VpnGuardConfig.Default with { BoundAdapterGuid = guid });
        Assert.True(saved);

        var reloaded = new VpnGuardStore(storePath, journal).Load();
        Assert.True(reloaded.IsValid);
        Assert.Equal(guid, reloaded.BoundAdapterGuid);

        Assert.True(store.TrySave(reloaded with { BoundAdapterGuid = null }));
        var cleared = new VpnGuardStore(storePath, journal).Load();
        Assert.Null(cleared.BoundAdapterGuid);
    }

    [Fact]
    public void InvalidBoundAdapterGuid_IsRejected()
    {
        var storePath = NewPath(".json");
        var journal = new TorrentJournal(NewPath(".db"));
        var store = new VpnGuardStore(storePath, journal);

        var invalid = VpnGuardConfig.Default with { BoundAdapterGuid = "not-a-guid" };
        Assert.False(invalid.IsValid);
        Assert.Contains("invalid_adapter_guid", invalid.Validate());

        Assert.False(store.TrySave(invalid));
        Assert.False(store.Exists);
        Assert.NotEmpty(journal.Query(kind: "vpn.invalid_store"));
    }

    [Fact]
    public void OutOfRangeListenPort_StillRejected()
    {
        var storePath = NewPath(".json");
        var journal = new TorrentJournal(NewPath(".db"));
        var store = new VpnGuardStore(storePath, journal);

        var lowPort = VpnGuardConfig.Default with { ListenPort = 0 };
        var highPort = VpnGuardConfig.Default with { ListenPort = 65536 };

        Assert.Contains("port_out_of_range", lowPort.Validate());
        Assert.Contains("port_out_of_range", highPort.Validate());
        Assert.False(store.TrySave(lowPort));
        Assert.False(store.TrySave(highPort));
    }

    [Fact]
    public void VpnActionEnum_HasNoNewKillswitchAction()
    {
        Assert.Equal(
            new[] { "PauseAll", "ResumeAll", "EngineRestart" },
            Enum.GetNames<VpnAction>());
        Assert.DoesNotContain(
            Enum.GetNames<VpnAction>(),
            name => name.Contains("ForcePause", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("200 ms", VpnFacts.HonestLimitsDisclosure);
        Assert.Contains("NOT achievable", VpnFacts.HonestLimitsDisclosure);
    }
}
