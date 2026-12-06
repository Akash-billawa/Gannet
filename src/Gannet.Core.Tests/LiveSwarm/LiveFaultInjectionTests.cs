using System.Diagnostics;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Resolver;
using Xunit;

namespace Gannet.Core.Tests.LiveSwarm;

// Opt-in live fault coverage: real public metadata, a real aria2 process kill,
// and real resolver stores reloaded from disk. Skipped by default in CI.
public sealed class LiveFaultInjectionTests : IDisposable
{
    private readonly string _dir;

    public LiveFaultInjectionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-live-faults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [LiveFaultFact]
    [Trait("Category", "LiveFault")]
    public async Task EngineKillRestart_PreservesDeadlineAndVerifiedCache()
    {
        var aria2c = LiveSwarmTestSupport.FindAria2c();
        Assert.False(string.IsNullOrWhiteSpace(aria2c),
            "GANNET_LIVE_FAULTS=1 requires aria2c.exe via GANNET_ARIA2_EXE or publish_out/aria2c.exe.");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var (bytes, preview) = await LiveSwarmTestSupport.FetchSintelMetadataAsync(aria2c!, _dir, cts.Token);
        Assert.Equal(LiveSwarmTestSupport.SintelInfoHash, preview.InfoHashHex);

        var root = Path.Combine(_dir, "engine-restart");
        Directory.CreateDirectory(root);
        var journalPath = Path.Combine(root, "journal.db");
        var journal = new TorrentJournal(journalPath);
        var store = new ResolverStore(Path.Combine(root, "resolver"));
        var cache = new MetadataCacheStore(Path.Combine(root, "cache"));
        var timer = new ResolverTimeoutTimer(Path.Combine(root, "resolver", "deadlines.json"));
        var resolver = new MagnetResolver(store, cache, timer, journal);

        var attempt = resolver.Accept(LiveSwarmTestSupport.SintelMagnet,
            TorrentLinkFollowMode.Payload, Path.Combine(root, "downloads"));
        resolver.BeginResolving(attempt.reaadm_id);
        Assert.True(resolver.OnMetadataResolved(attempt.reaadm_id, bytes, "engine_save"));
        var deadlineBefore = timer.Get(attempt.reaadm_id)!.deadline_utc;

        var engine = await LiveSwarmTestSupport.StartEngineAsync(aria2c!, root);
        Assert.True(engine.IsRunning);
        var killedPid = engine.ProcessId;
        using (var process = Process.GetProcessById(killedPid)) process.Kill(true);
        try { await engine.DisposeAsync(); } catch { }

        var restarted = await LiveSwarmTestSupport.StartEngineAsync(aria2c!, root);
        var version = await restarted.GetVersionAsync();
        await restarted.DisposeAsync();
        Assert.Equal("1.37.0", version.Version);

        journal.Dispose();

        var reloadStore = new ResolverStore(Path.Combine(root, "resolver"));
        var reloadCache = new MetadataCacheStore(Path.Combine(root, "cache"));
        var reloadTimer = new ResolverTimeoutTimer(Path.Combine(root, "resolver", "deadlines.json"));
        using var reloadJournal = new TorrentJournal(journalPath);
        var reloadResolver = new MagnetResolver(reloadStore, reloadCache, reloadTimer, reloadJournal);

        var reloadAttempt = reloadResolver.Store.Get(attempt.reaadm_id);
        Assert.NotNull(reloadAttempt);
        Assert.Equal(attempt.reaadm_id, reloadAttempt!.reaadm_id);
        Assert.Equal(MagnetResolverState.Cached, reloadAttempt.State);
        Assert.Equal(deadlineBefore, reloadTimer.Get(attempt.reaadm_id)!.deadline_utc);
        Assert.True(reloadCache.HasVerified(LiveSwarmTestSupport.SintelInfoHash));
        var cached = reloadCache.TryRead(LiveSwarmTestSupport.SintelInfoHash, out _);
        Assert.NotNull(cached);
        Assert.True(cached!.AsSpan().SequenceEqual(bytes));
    }

    [LiveFaultFact]
    [Trait("Category", "LiveFault")]
    public async Task EngineSavedFallback_RepairsEmptyCache()
    {
        var aria2c = LiveSwarmTestSupport.FindAria2c();
        Assert.False(string.IsNullOrWhiteSpace(aria2c),
            "GANNET_LIVE_FAULTS=1 requires aria2c.exe via GANNET_ARIA2_EXE or publish_out/aria2c.exe.");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var (bytes, preview) = await LiveSwarmTestSupport.FetchSintelMetadataAsync(aria2c!, _dir, cts.Token);
        Assert.Equal(LiveSwarmTestSupport.SintelInfoHash, preview.InfoHashHex);

        var root = Path.Combine(_dir, "fallback-repair");
        Directory.CreateDirectory(root);
        using var journal = new TorrentJournal(Path.Combine(root, "journal.db"));
        var store = new ResolverStore(Path.Combine(root, "resolver"));
        var cache = new MetadataCacheStore(Path.Combine(root, "cache"));
        var timer = new ResolverTimeoutTimer(Path.Combine(root, "resolver", "deadlines.json"));
        var resolver = new MagnetResolver(store, cache, timer, journal);

        Assert.False(cache.HasVerified(LiveSwarmTestSupport.SintelInfoHash));
        var entry = resolver.RepairFromFallback(LiveSwarmTestSupport.SintelInfoHash, bytes);

        Assert.Equal("engine_saved_fallback", entry.source);
        Assert.True(cache.HasVerified(LiveSwarmTestSupport.SintelInfoHash));
        var repaired = cache.TryRead(LiveSwarmTestSupport.SintelInfoHash, out _);
        Assert.NotNull(repaired);
        Assert.True(repaired!.AsSpan().SequenceEqual(bytes));
        Assert.NotEmpty(journal.Query(kind: "metadata.cache_repaired"));
    }
}
