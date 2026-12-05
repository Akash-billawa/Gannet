using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Immutable;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Core.Settings;

namespace Gannet.Shell;

// TASK 0.83 (F18): Shell host for the declarative rules engine. The engine is a
// pure function over a frozen RuleSnapshot; this service is the ONLY place that
// builds the composite (snapshot / per-fact provenance / cached privacy) and routes
// the resulting action requests through the shared Gate + C1 apply path. Rules issue
// no RPC and make no direct engine calls (G2). Off by default (R-83-53).
public sealed class RulesService
{
    private readonly RuleStore _store;
    private readonly RulesContributor _contributor;
    private readonly TorrentActionGatePolicy _gate = new();
    private readonly CapResolver? _resolver;
    private readonly TorrentJournal _journal;
    private readonly Func<Aria2Engine?> _engineProvider;
    private readonly object _gateLock = new();
    private readonly object _applyLock = new();
    // C-83-03: privacy re-derivation cached by metadata identity/version, invalidated
    // on metadata completion. No file parse on the steady-state evaluation path.
    private readonly Dictionary<string, (string Version, TriBool Privacy)> _privacyCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lastRuleByTorrent = new(StringComparer.Ordinal);

    public RulesStoreFacade Store { get; }
    public bool Enabled => RulesFeatureFlags.UseRules;

    public RulesService(string profileRoot, TorrentJournal journal, CapResolver resolver,
        Func<Aria2Engine?>? engineProvider = null)
    {
        _journal = journal;
        _resolver = resolver;
        _engineProvider = engineProvider ?? (() => SharedAria2Engine.TryGet());
        _store = new RuleStore(System.IO.Path.Combine(profileRoot, "rules.json"), journal);
        _contributor = new RulesContributor();
        _contributor.SetRegistered(RulesFeatureFlags.UseRules);
        _resolver?.Register(_contributor);
        Store = new RulesStoreFacade(_store);
    }

    public RulesContributor Contributor => _contributor;

    // Startup bridge: RulesFeatureFlags is in-memory, so without this a user's
    // enabled ruleset would silently stop driving actions after an app restart.
    // No store => the feature stays OFF (the default).
    public bool ActivatePersistedIfEnabled()
    {
        if (!_store.Exists || !_store.Load().MasterEnabled)
        {
            SetEnabled(false);
            return false;
        }
        SetEnabled(true);
        return true;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled == Enabled) return;
        RulesFeatureFlags.UseRules = enabled;
        _contributor.SetRegistered(enabled);
        if (!enabled)
        {
            _contributor.Withdraw();
            lock (_applyLock) { _lastRuleByTorrent.Clear(); }
        }
        _journal.Append(JournalEvent.Create("rules.flag_changed",
            evidence: new { enabled }));
    }

    public bool SetMasterEnabled(bool enabled)
    {
        var updated = _store.Load() with { MasterEnabled = enabled };
        var saved = _store.TrySave(updated);
        if (saved && !enabled) _contributor.Withdraw();
        return saved;
    }

    public bool SetDryRun(bool dryRun)
    {
        var updated = _store.Load() with { DryRun = dryRun };
        var saved = _store.TrySave(updated);
        if (saved && dryRun) _contributor.Withdraw();
        return saved;
    }

    public void InvalidatePrivacy(string torrentId)
    {
        lock (_gateLock) { _privacyCache.Remove(torrentId); }
    }

    public TriBool CachedPrivacy(string torrentId, string metadataVersion, Func<TriBool> derive)
    {
        lock (_gateLock)
        {
            if (_privacyCache.TryGetValue(torrentId, out var cached) && cached.Version == metadataVersion)
                return cached.Privacy;
            var value = derive();
            _privacyCache[torrentId] = (metadataVersion, value);
            return value;
        }
    }

    // Pure evaluation over the frozen composite. Returns decisions for the Shell to
    // route; never touches the engine. Dry-run decisions carry no side effects here.
    public EvaluationResult Evaluate(RuleSnapshot snapshot, DateTimeOffset now)
        => RuleEvaluator.Evaluate(snapshot, _store.Load(), now);

    // Route a cap contribution into C1 (MEDIUM, rules.f18). No direct engine call.
    public bool PublishContribution(IReadOnlyDictionary<string, long> values, DateTimeOffset now, string reason = "rules")
        => Enabled ? _contributor.Publish(values, now, reason) : false;

    // Project F18's tri-state privacy to the bool-only Gate arg: Unknown -> true (AskFirst).
    public bool PrivacyToGateBool(TriBool privacy) => Kleene.PrivacyToGateBool(privacy);

    // Cooldown/bookkeeping per torrent (the Gate is stateless; the host owns the clock state).
    private readonly Dictionary<string, DateTimeOffset> _lastActionUtc = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _actionsToday = new(StringComparer.Ordinal);
    private readonly HashSet<string> _blockedThisWindow = new(StringComparer.Ordinal);

    public sealed record ApplyResult(int Requested, int Applied, int Blocked, int DryRun, ImmutableArray<string> Receipts);

    // Q-83-01: THE ACTUATOR. Every action request from a True rule goes through the shared
    // Gate, then to a REAL engine action (Pause/Unpause/changeOption) with read-back. Rules
    // issue no engine call except through this path (G2). Cap contributions are NOT applied
    // here — they go through PublishContribution -> C1 (the 0.82 wiring).
    public ApplyResult Apply(EvaluationResult evaluation, DateTimeOffset now)
    {
        int requested = 0, applied = 0, blocked = 0, dryRun = 0;
        var receipts = ImmutableArray.CreateBuilder<string>();
        if (!Enabled) return new ApplyResult(0, 0, 0, 0, receipts.ToImmutable());

        lock (_applyLock)
        {
            Aria2Engine? engine = null;
            bool engineResolved = false;

            foreach (var d in evaluation.Decisions)
            {
                _journal.Append(JournalEvent.Create("rules.decision", torrentId: JournalRedactor.Redact(d.TorrentId),
                    autonomy: d.Autonomy.ToString(),
                    evidence: new
                    {
                        torrent = JournalRedactor.Redact(d.TorrentId),
                        rule = d.RuleId,
                        action = d.Action?.ToString(),
                        reason = JournalRedactor.Redact(d.Reason),
                        dry_run = d.DryRun
                    }));
                _lastRuleByTorrent.TryGetValue(d.TorrentId, out var prevRule);
                if (prevRule is null && d.RuleId is not null)
                {
                    _lastRuleByTorrent[d.TorrentId] = d.RuleId;
                    _journal.Append(JournalEvent.Create("rules.triggered", torrentId: d.TorrentId,
                        autonomy: d.Autonomy.ToString(),
                        evidence: new
                        {
                            torrent = d.TorrentId,
                            rule = d.RuleId,
                            action = d.Action?.ToString(),
                            dry_run = d.DryRun,
                            reason = d.Reason
                        }));
                }
                else if (prevRule is not null && d.RuleId is null)
                {
                    _lastRuleByTorrent.Remove(d.TorrentId);
                    _journal.Append(JournalEvent.Create("rules.cleared", torrentId: d.TorrentId,
                        evidence: new
                        {
                            torrent = d.TorrentId,
                            previous_rule = prevRule,
                            reason = d.Reason
                        }));
                }
                else if (prevRule is not null && d.RuleId is not null
                         && !string.Equals(prevRule, d.RuleId, StringComparison.Ordinal))
                {
                    _lastRuleByTorrent[d.TorrentId] = d.RuleId;
                }
            }

            foreach (var d in evaluation.Decisions.Where(x => x.Action.HasValue))
            {
                var action = d.Action!.Value;
                requested++;
                if (d.DryRun) { dryRun++; JournalDryRun(d); continue; }
                if (action == RuleAction.ContributeGlobalCap) continue; // handled via C1 by the caller

                _lastActionUtc.TryGetValue(d.TorrentId, out var last);
                _actionsToday.TryGetValue(d.TorrentId, out var todays);
                var gate = _gate.Evaluate(d.Autonomy, PrivacyToGateBool(d.Privacy), false, now,
                    last, todays, null);
                _journal.Append(JournalEvent.Create("rules.gate_decision",
                    evidence: new { torrent = d.TorrentId, action = action.ToString(), allowed = gate.Allowed, reason = gate.Reason }));

                if (!gate.Allowed)
                {
                    blocked++;
                    // D-83-02: edge-triggered — one rules.gate_blocked per torrent per cooldown window.
                    var windowKey = $"{d.TorrentId}:{now:yyyyMMddHHmm}";
                    if (_blockedThisWindow.Add(windowKey))
                        _journal.Append(JournalEvent.Create("rules.gate_blocked",
                            evidence: new { torrent = d.TorrentId, action = action.ToString(), reason = gate.Reason }));
                    continue;
                }

                if (!engineResolved) { engine = _engineProvider(); engineResolved = true; }
                if (engine is null) { blocked++; continue; }
                var ok = InvokeEngine(engine, d, action);
                if (ok)
                {
                    applied++;
                    _lastActionUtc[d.TorrentId] = now;
                    _actionsToday[d.TorrentId] = todays + 1;
                    string? rb = action == RuleAction.Pause || action == RuleAction.Resume
                        ? ReadStatus(engine, d.TorrentId) : ReadOption(engine, d.TorrentId, OptionFor(action));
                    receipts.Add($"{d.TorrentId}:{action}:{rb ?? "readback-unavailable"}");
                    _journal.Append(JournalEvent.Create("rules.action_applied",
                        evidence: new { torrent = d.TorrentId, action = action.ToString(), rule = d.RuleId, read_back = rb }));
                }
            }

            int evaluated = evaluation.Decisions.Length;
            int matched = evaluation.Decisions.Count(d => d.RuleId is not null);
            int unknown = evaluation.Decisions.Count(d => string.Equals(d.Reason, "unknown_fact", StringComparison.Ordinal));
            _journal.Append(JournalEvent.Create("rules.evaluation",
                evidence: new
                {
                    evaluated,
                    matched,
                    unknown,
                    dry_run = dryRun,
                    blocked
                }));
        }
        return new ApplyResult(requested, applied, blocked, dryRun, receipts.ToImmutable());
    }

    private static string OptionFor(RuleAction action) => action switch
    {
        RuleAction.SetTorrentDownloadLimit => "max-download-limit",
        RuleAction.SetTorrentUploadLimit => "max-upload-limit",
        _ => ""
    };

    private static bool InvokeEngine(Aria2Engine engine, RuleDecision d, RuleAction action)
    {
        try
        {
            switch (action)
            {
                case RuleAction.Pause: engine.PauseAsync(d.TorrentId).GetAwaiter().GetResult(); return true;
                case RuleAction.Resume: engine.UnpauseAsync(d.TorrentId).GetAwaiter().GetResult(); return true;
                case RuleAction.SetTorrentDownloadLimit:
                case RuleAction.SetTorrentUploadLimit:
                    var val = d.Parameters.TryGetValue("value", out var v) ? v : "";
                    if (string.IsNullOrEmpty(val)) return false;
                    engine.ChangeOptionAsync(d.TorrentId, new Dictionary<string, string> { [OptionFor(action)] = val })
                        .GetAwaiter().GetResult();
                    return true;
                default: return false;
            }
        }
        catch { return false; }
    }

    private static string? ReadStatus(Aria2Engine engine, string gid)
    {
        try
        {
            var map = engine.TellStatusAsync(gid).GetAwaiter().GetResult() as System.Text.Json.Nodes.JsonObject;
            return map is not null && map.TryGetPropertyValue("status", out var s) && s is not null ? s.GetValue<string>() : null;
        }
        catch { return null; }
    }

    private static string? ReadOption(Aria2Engine engine, string gid, string option)
    {
        try
        {
            var map = engine.GetOptionsAsync(gid).GetAwaiter().GetResult() as System.Text.Json.Nodes.JsonObject;
            return map is not null && map.TryGetPropertyValue(option, out var s) && s is not null ? s.GetValue<string>() : null;
        }
        catch { return null; }
    }

    private void JournalDryRun(RuleDecision d)
        => _journal.Append(JournalEvent.Create("rules.dryrun_decision",
            evidence: new { torrent = d.TorrentId, rule = d.RuleId, action = d.Action?.ToString(), reason = d.Reason }));
}

// Thin read/write facade so the Shell panel and tests can persist rules without
// exposing the whole store.
public sealed class RulesStoreFacade
{
    private readonly RuleStore _store;
    public RulesStoreFacade(RuleStore store) { _store = store; }
    public Ruleset Load() => _store.Load();
    public bool TrySave(Ruleset ruleset) => _store.TrySave(ruleset);
    public IReadOnlyList<string> Validate(Ruleset ruleset) => _store.Validate(ruleset);
}
