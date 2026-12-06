using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Resolver;

namespace Gannet.Shell;

// TASK 0.73: owns the resolver stack under the single active ProfileRoot.
// In test mode every store lives inside the disposable run directory; the
// production %LOCALAPPDATA%\Gannet profile is never written by tests.
internal sealed class ResolverService : IDisposable
{
    private readonly TorrentJournal _journal;

    public ResolverService()
    {
        var resolverRoot = Path.Combine(ProfileRoot.Root, "resolver");
        var cacheRoot = string.IsNullOrWhiteSpace(ProfileRoot.TestContext?.MetadataCacheRoot)
            ? Path.Combine(ProfileRoot.Root, "cache", "metadata")
            : ProfileRoot.TestContext.MetadataCacheRoot;
        Directory.CreateDirectory(resolverRoot);
        Directory.CreateDirectory(cacheRoot);

        Store = new ResolverStore(resolverRoot);
        Cache = new MetadataCacheStore(cacheRoot);
        Timer = new ResolverTimeoutTimer(Path.Combine(resolverRoot, "deadlines.json"));
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        Resolver = new MagnetResolver(Store, Cache, Timer, _journal);

        // R0: pin capability once per launch (read-only probe already in evidence).
        _journal.Append(JournalEvent.Create("resolver.capability", actor: "system",
            evidence: new { engine_version = Aria2EngineCapabilityCache.Current?.Version ?? "1.37.0",
                bt_stop_timeout_default = 0, features = "see capability-probe.json" },
            idempotencyKey: "resolver.capability:launch:" + DateTime.UtcNow.ToString("yyyy-MM-dd")));
    }

    public ResolverStore Store { get; }
    public MetadataCacheStore Cache { get; }
    public ResolverTimeoutTimer Timer { get; }
    public MagnetResolver Resolver { get; }
    public string DownloadDir => ProfileRoot.DownloadsRoot;
    public string JournalPath => _journal.Path;

    public void Dispose() => _journal.Dispose();
}
