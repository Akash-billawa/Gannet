using System;
using System.IO;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Watchdog;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class WatchdogHostTests : IDisposable
{
    private readonly string _root;

    public WatchdogHostTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gannet-watchdog-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    [Fact]
    public void OnEnginePollObserved_ForwardsWorkingSetBytes_AndEscalatesMemoryLadder()
    {
        using var journal = new TorrentJournal(Path.Combine(_root, "journal.db"));
        var resolver = new CapResolver(journal);
        using var host = new WatchdogHost(_root, journal, resolver, () => 2_000_000_000L);
        host.SaveConfig(host.Config with
        {
            MemoryBudgetBytes = 1_000_000_000L,
            MemoryBrakeDownloadBytes = 512_000,
            MemoryEmergencyDownloadBytes = 128_000,
            EngageDwellMs = 0,
            EmergencyDwellMs = 0
        });

        ResourceSnapshot? published = null;
        host.SnapshotPublished += (_, s) => published = s;

        host.OnEnginePollObserved(new long[] { 10 }, engineRunning: true, DateTimeOffset.UtcNow);

        Assert.NotNull(published);
        Assert.True(published!.WorkingSetBytes.IsAvailable);
        Assert.Equal(2_000_000_000L, published.WorkingSetBytes.Value);
        Assert.NotNull(host.LastResult);
        Assert.True(host.LastResult!.MemoryPressure);
        Assert.Equal(BrakeLevel.Emergency, host.LastResult.MemoryLevel);
        Assert.Equal(BrakeLevel.Emergency, host.LastResult.Level);
    }

    [Fact]
    public void OnEnginePollObserved_WhenWorkingSetSamplerThrows_DegradesToUnknownWithoutCrashing()
    {
        using var journal = new TorrentJournal(Path.Combine(_root, "journal.db"));
        var resolver = new CapResolver(journal);
        using var host = new WatchdogHost(_root, journal, resolver, () => throw new InvalidOperationException("transient OS failure"));
        host.SaveConfig(host.Config with
        {
            MemoryBudgetBytes = 1_000_000_000L,
            EngageDwellMs = 0,
            EmergencyDwellMs = 0
        });

        ResourceSnapshot? published = null;
        host.SnapshotPublished += (_, s) => published = s;

        host.OnEnginePollObserved(new long[] { 10 }, engineRunning: true, DateTimeOffset.UtcNow);

        Assert.NotNull(published);
        Assert.True(published!.WorkingSetBytes.IsUnknown);
        Assert.NotNull(host.LastResult);
        Assert.Equal(WatchdogStatus.Degraded, host.LastResult!.Status);
        Assert.False(host.LastResult.MemoryPressure);
        Assert.Equal(BrakeLevel.Normal, host.LastResult.MemoryLevel);
    }

    [Fact]
    public void OnEnginePollObserved_ForwardsAvailableDiskBytes_AndShowsItInPanel()
    {
        using var journal = new TorrentJournal(Path.Combine(_root, "journal.db"));
        var resolver = new CapResolver(journal);
        using var host = new WatchdogHost(_root, journal, resolver,
            availableDiskSampler: () => 12_345_678L);

        ResourceSnapshot? published = null;
        host.SnapshotPublished += (_, s) => published = s;

        host.OnEnginePollObserved(new long[] { 10 }, engineRunning: true, DateTimeOffset.UtcNow);

        Assert.NotNull(published);
        Assert.True(published!.AvailableDiskBytes.IsAvailable);
        Assert.Equal(12_345_678L, published.AvailableDiskBytes.Value);

        Assert.NotNull(host.LastResult);
        Assert.True(host.LastResult!.DiskPressure);

        var vm = host.BuildPanelViewModel();
        var row = Assert.Single(vm.Signals.Where(s => s.Name == "availableDiskBytes"));
        Assert.Equal("Available", row.Health);
        Assert.Contains("12,345,678 B", row.Value);
        Assert.Contains("disk reserve low", vm.Advisory);
        Assert.Contains("advisory only, not a brake", vm.Advisory);
    }

    [Fact]
    public void OnEnginePollObserved_DefaultSampler_MeasuresLiveWorkingSetBytes()
    {
        using var journal = new TorrentJournal(Path.Combine(_root, "journal.db"));
        var resolver = new CapResolver(journal);
        using var host = new WatchdogHost(_root, journal, resolver);

        ResourceSnapshot? published = null;
        host.SnapshotPublished += (_, s) => published = s;

        host.OnEnginePollObserved(new long[] { 1 }, engineRunning: true, DateTimeOffset.UtcNow);

        Assert.NotNull(published);
        Assert.True(published!.WorkingSetBytes.IsAvailable);
        Assert.True(published.WorkingSetBytes.Value > 0);
    }
}
