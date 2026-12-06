using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Overrides;

namespace Gannet.Shell;

// TASK 0.74: owns the override stack under the active ProfileRoot. The engine
// seam is an in-memory aria2 mirror used for deterministic UI verification
// of apply/read-back; production wiring to Aria2Engine.ChangeOptionAsync /
// GetOptionsAsync is the F7 Live Settings task (per-torrent apply surface).
public sealed class OverrideService : IDisposable
{
    private readonly TorrentJournal _journal;

    public OverrideService()
    {
        var root = ProfileRoot.Root;
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        Repository = new OverrideRepository(Path.Combine(root, "overrides.db"));
        Store = new OverrideStore(Repository, _journal);
        Applier = new OverrideApplier(Store, _journal);
        Lineage = new LineageResolver(Store);
        Drift = new DriftDetector(Store, _journal);
        _engineMirror = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, string> _engineMirror;

    public OverrideRepository Repository { get; }
    public OverrideStore Store { get; }
    public OverrideApplier Applier { get; }
    public LineageResolver Lineage { get; }
    public DriftDetector Drift { get; }

    // P0 (R-74-01): production path calls the real engine. The in-memory
    // dictionary is a TEST DOUBLE only (UseRealEngine=false in unit tests).
    public bool UseRealEngine { get; init; } = true;

    // TASK 0.76 / DP-76-03: one periodic-style drift poll against the real
    // engine. Auto re-apply only for LIVE Set on public torrents.
    public IReadOnlyList<Gannet.Core.Overrides.DriftResult?> RunDriftPoll(string identityKey, string gid, bool isPrivate)
    {
        var results = new List<Gannet.Core.Overrides.DriftResult?>();
        foreach (var row in Repository.All(identityKey))
        {
            if (row.Mode is not (Gannet.Core.Overrides.OverrideMode.Set or Gannet.Core.Overrides.OverrideMode.Locked)) continue;
            var actual = ReadBackFromEngine(gid, row.option_name);
            var r = Drift.Evaluate(identityKey, row.option_name, row.value, actual, isPrivate, DateTimeOffset.UtcNow);
            results.Add(r);
            if (r.Drifted && r.Disposition == "auto_reapply")
                ChangeOnEngine(gid, row.option_name, row.value);
        }
        return results;
    }

    public OverrideReceipt Apply(string identityKey, string gid, string option, string value,
        bool active, bool isPrivate, DateTimeOffset now, DateTimeOffset? lastAutomaticAction = null,
        int actionsToday = 0)
    {
        var guard = new LockedOptionGuard(Store, _journal);
        return Applier.Apply(identityKey, gid, option, value, active, isPrivate,
            TorrentAutonomyLevel.Automatic, now, lastAutomaticAction, actionsToday,
            (k, o) => guard.IsLockedReadOnly(k, o),
            (g, o, v) => ChangeOnEngine(g, o, v),
            (g, o) => ReadBackFromEngine(g, o));
    }

    private bool ChangeOnEngine(string gid, string option, string value)
    {
        if (!UseRealEngine) { _engineMirror[option] = value; return true; }
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is null) return false;
            engine.ChangeOptionAsync(gid, new Dictionary<string, string> { [option] = value })
                  .GetAwaiter().GetResult();
            return true;
        }
        catch { return false; }
    }

    private string? ReadBackFromEngine(string gid, string option)
    {
        if (!UseRealEngine) return _engineMirror.TryGetValue(option, out var v) ? v : null;
        try
        {
            var engine = SharedAria2Engine.TryGet();
            if (engine is null) return null;
            var result = engine.GetOptionsAsync(gid).GetAwaiter().GetResult();
            return result is JsonObject obj && obj.TryGetPropertyValue(option, out var node)
                ? node?.GetValue<string>() : null;
        }
        catch { return null; }
    }

    public string? EngineReadBack(string option)
        => _engineMirror.TryGetValue(option, out var v) ? v : null;

    public void Dispose() { Repository.Dispose(); _journal.Dispose(); }
}

internal static class LockedOptionGuardExtensions
{
    public static Func<string, string, bool> CanChangeReadOnly(this LockedOptionGuard guard)
        => (key, option) => !guard.IsLockedReadOnly(key, option);
}
