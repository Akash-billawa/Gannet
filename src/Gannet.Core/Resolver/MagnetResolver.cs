using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1-R7): the Smart Magnet Resolver orchestrator. Event-driven,
// with ONE persisted deadline per magnet. The ordering invariant (cache commit
// BEFORE release) is enforced in code: RequestRelease is unreachable until
// Cached -> Scanned, and OnCacheFailed parks instead of releasing.
public sealed class MagnetResolver
{
    private readonly ResolverStore _store;
    private readonly MetadataCacheStore _cache;
    private readonly ResolverTimeoutTimer _timer;
    private readonly TorrentJournal _journal;
    private readonly TorrentActionGatePolicy _gate;

    public MagnetResolver(ResolverStore store, MetadataCacheStore cache, ResolverTimeoutTimer timer,
        TorrentJournal journal, TorrentActionGatePolicy? gate = null)
    {
        _store = store; _cache = cache; _timer = timer; _journal = journal;
        _gate = gate ?? new TorrentActionGatePolicy();
    }

    public TorrentActionGatePolicy Gate => _gate;
    public ResolverStore Store => _store;
    public MetadataCacheStore Cache => _cache;
    public ResolverTimeoutTimer Timer => _timer;

    // ---- R2: add path ----------------------------------------------------

    public MagnetAttempt Accept(string rawMagnet, TorrentLinkFollowMode mode, string dir,
        int timeoutSeconds = 600, string seedRatio = "0.0", DateTimeOffset? now = null,
        string? forcedMetadataGid = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var infohash = MagnetRedactor.InfoHashOnly(rawMagnet);

        if (infohash is null)
        {
            var rejected = new MagnetAttempt
            {
                reaadm_id = "reaadm-rejected-" + Guid.NewGuid().ToString("N"),
                infohash = string.Empty, magnet_redacted = "[invalid-magnet]",
                first_seen = ts, last_attempt = ts,
                state = nameof(MagnetResolverState.Rejected), hold_reason = "invalid_magnet", error_code = "27"
            };
            _journal.Append(JournalEvent.Create("error", rejected.reaadm_id,
                actor: "user", evidence: new { code = 27, reason = "invalid_magnet" },
                idempotencyKey: "invalid:" + MagnetRedactor.SafeLabel(rawMagnet)));
            return rejected;
        }

        // Code 12: duplicate infohash names the existing torrent; no timer.
        var existing = _store.FindByInfoHash(infohash);
        if (existing is not null)
        {
            var dup = new MagnetAttempt
            {
                reaadm_id = "reaadm-dup-" + Guid.NewGuid().ToString("N"),
                infohash = infohash, magnet_redacted = MagnetRedactor.SafeLabel(rawMagnet),
                first_seen = ts, last_attempt = ts,
                state = nameof(MagnetResolverState.NeedsAttention), hold_reason = "duplicate_infohash",
                error_code = "12"
            };
            _store.Put(dup);
            _journal.Append(JournalEvent.Create("error", dup.reaadm_id,
                actor: "user", evidence: new { code = 12, existing_reaadm_id = existing.reaadm_id }));
            return dup;
        }

        var plan = MagnetAddComposer.Compose(dir, mode, _cache.HasVerified(infohash),
            btStopTimeoutSeconds: timeoutSeconds, seedRatio: seedRatio);

        var attempt = new MagnetAttempt
        {
            reaadm_id = "reaadm-" + Guid.NewGuid().ToString("N"),
            infohash = infohash,
            magnet_redacted = MagnetRedactor.SafeLabel(rawMagnet),
            first_seen = ts, last_attempt = ts,
            deadline_ts = ts.AddSeconds(timeoutSeconds),
            timeout_s = timeoutSeconds,
            follow_mode = plan.FollowTorrentValue
        };
        _store.Put(attempt);
        var gid = string.IsNullOrWhiteSpace(forcedMetadataGid) ? "gid-meta-" + Guid.NewGuid().ToString("N") : forcedMetadataGid!;
        _store.BindGid(gid, attempt.reaadm_id, "metadata", ts);
        _timer.Set(new ResolverDeadline
        {
            reaadm_id = attempt.reaadm_id, infohash = infohash,
            deadline_utc = attempt.deadline_ts.Value, timeout_s = timeoutSeconds
        });

        _journal.Append(JournalEvent.Create("torrent.added", attempt.reaadm_id, gid,
            actor: "user", evidence: new { infohash, follow_mode = plan.FollowTorrentValue,
                forced_disk_for_mem = plan.ForcedDiskForMem, dir }));
        if (plan.ForcedDiskForMem)
            _journal.Append(JournalEvent.Create("metadata.file_cleaned", attempt.reaadm_id, gid,
                evidence: new { reason = "user_mode_mem", scheduled = true, deviation = plan.DeviationReason }));
        return attempt;
    }

    public bool BeginResolving(string reaadmId)
    {
        var a = _store.Get(reaadmId);
        if (a is null || a.State != MagnetResolverState.Accepted) return false;
        a.State = MagnetResolverState.Resolving;
        a.last_attempt = DateTimeOffset.UtcNow;
        _store.Put(a);
        return true;
    }

    // ---- R3: resolution detection + cache copy (ordering is the feature) --

    public bool OnMetadataResolved(string reaadmId, byte[]? torrentBytes, string source, DateTimeOffset? now = null)
    {
        var a = _store.Get(reaadmId);
        if (a is null || a.State != MagnetResolverState.Resolving) return false;
        var verification = MetadataCacheVerifier.Verify(torrentBytes, a.infohash);
        if (!verification.Verified)
        {
            OnCacheFailed(reaadmId, verification.Error ?? "verification_failed", now);
            return false;
        }
        // T12: a pre-existing .torrent cannot be trusted as a fresh save.
        if (_cache.WasPreExisting(a.infohash))
        {
            OnCacheFailed(reaadmId, "stale_torrent_preexisting", now);
            return false;
        }
        MetadataCacheEntry entry;
        try
        {
            entry = _cache.Write(a.infohash, torrentBytes!, source, now);
            _cache.MarkVerified(a.infohash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException
            or System.Security.Cryptography.CryptographicException)
        {
            // A full disk, blocked cache directory, or DPAPI failure must park
            // the attempt, not escape as an unhandled resolver exception. The
            // user can still choose the gated ContinueWithoutCache path.
            OnCacheFailed(reaadmId, "cache_write_failed:" + ex.GetType().Name, now);
            return false;
        }
        a.source = source;
        a.State = MagnetResolverState.Cached;
        _store.Put(a);
        _journal.Append(JournalEvent.Create("metadata.resolved", reaadmId,
            evidence: new { source, sha256 = entry.sha256, infohash = a.infohash, verified = true }));
        return true;
    }

    public void OnCacheFailed(string reaadmId, string reason, DateTimeOffset? now = null)
    {
        var a = _store.Get(reaadmId);
        if (a is null) return;
        a.State = MagnetResolverState.Parked;
        a.hold_reason = "metadata_cache_failed";
        _store.Put(a);
        _journal.Append(JournalEvent.Create("metadata.cache_failed", reaadmId,
            evidence: new { reason, hold_reason = a.hold_reason }));
        _journal.Append(JournalEvent.Create("parked", reaadmId,
            evidence: new { hold_reason = a.hold_reason }));
    }

    public bool RecordScannerCheckpoint(string reaadmId, DateTimeOffset? now = null)
    {
        var a = _store.Get(reaadmId);
        if (a is null || a.State != MagnetResolverState.Cached) return false;
        a.State = MagnetResolverState.Scanned;
        _store.Put(a);
        // Scanner feature F24 is absent in 0.73: journal an honest skip.
        _journal.Append(JournalEvent.Create("scan.skipped", reaadmId,
            evidence: new { reason = "F24_forward", checkpoint = "getFiles_on_paused_payload" }));
        return true;
    }

    public bool WasCachedBeforeRelease(string reaadmId)
    {
        var events = _journal.Query(reaadmId, limit: 1000);
        var cached = events.FirstOrDefault(e => e.kind == "metadata.resolved");
        var released = events.FirstOrDefault(e => e.kind == "released");
        return cached is not null && (released is null ||
            string.CompareOrdinal(cached.ts_utc, released.ts_utc) < 0);
    }

    // ---- R4: release through the Gate ----------------------------------

    public TorrentActionGatePolicy.Decision RequestRelease(string reaadmId, DateTimeOffset? now = null,
        TorrentAutonomyLevel level = TorrentAutonomyLevel.Automatic, bool isPrivateTorrent = false)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var a = _store.Get(reaadmId);
        var fallback = new TorrentActionGatePolicy.Decision(false, "state-not-scanned", TorrentOperationalPosture.Parked);
        if (a is null || a.State != MagnetResolverState.Scanned) return fallback;

        var decision = EvaluateGate(a, ts, level, isPrivateTorrent);
        _journal.Append(JournalEvent.Create("gate.decision", reaadmId,
            evidence: new { action = "unpause", allowed = decision.Allowed, reason = decision.Reason,
                contributors = new { automatic_actions_today = a.automatic_actions_today,
                    last_automatic_action_utc = a.last_automatic_action_utc } }));

        if (!decision.Allowed)
        {
            a.hold_reason = decision.Reason;
            _store.Put(a);
            return decision;
        }

        a.State = MagnetResolverState.Released;
        a.hold_reason = string.Empty;
        _store.Put(a);
        _journal.Append(JournalEvent.Create("released", reaadmId,
            evidence: new { gate = "allowed", position = "deferred_T3" }));
        // T3 (queue position) is not built — journal honestly, never claim restore.
        _journal.Append(JournalEvent.Create("position.restore_deferred", reaadmId,
            evidence: new { reason = "T3_forward" }));
        return decision;
    }

    public TorrentActionGatePolicy.Decision ContinueWithoutCache(string reaadmId, DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var a = _store.Get(reaadmId);
        var deny = new TorrentActionGatePolicy.Decision(false, "state-not-parked", TorrentOperationalPosture.Parked);
        if (a is null || a.State != MagnetResolverState.Parked) return deny;
        var decision = EvaluateGate(a, ts, TorrentAutonomyLevel.Automatic, false);
        _journal.Append(JournalEvent.Create("gate.decision", reaadmId,
            evidence: new { action = "continue_without_cache", allowed = decision.Allowed, reason = decision.Reason }));
        if (!decision.Allowed) return decision;
        a.State = MagnetResolverState.Scanned;
        a.hold_reason = string.Empty;
        _store.Put(a);
        _journal.Append(JournalEvent.Create("metadata.cache_failed_user_override", reaadmId,
            evidence: new { hold_reason_before = "metadata_cache_failed" }));
        return decision;
    }

    private TorrentActionGatePolicy.Decision EvaluateGate(MagnetAttempt a, DateTimeOffset now,
        TorrentAutonomyLevel level, bool isPrivateTorrent)
    {
        var d = _gate.Evaluate(level, isPrivateTorrent, false, now,
            a.last_automatic_action_utc, a.automatic_actions_today, null, TorrentOperationalPosture.Parked);
        if (d.Allowed)
        {
            a.last_automatic_action_utc = now;
            a.automatic_actions_today++;
            _store.Put(a);
        }
        return d;
    }

    // ---- R5: timeout / Parked / retry ----------------------------------

    public bool FireTimeout(string reaadmId, DateTimeOffset now, int peerCount = 0)
    {
        var a = _store.Get(reaadmId);
        if (a is null) return false;
        if (!_timer.TryFire(reaadmId, peerCount, now, out var deadline)) return false;
        a.State = MagnetResolverState.Parked;
        a.hold_reason = "no_metadata_source";
        _store.Put(a);
        _journal.Append(JournalEvent.Create("metadata.timeout", reaadmId,
            evidence: new { elapsed_s = deadline!.ElapsedSeconds(now), peer_count_at_timeout = peerCount,
                deadline_source = "resolver" }));
        _journal.Append(JournalEvent.Create("parked", reaadmId,
            evidence: new { hold_reason = "no_metadata_source" }));
        return true;
    }

    public TorrentActionGatePolicy.Decision Retry(string reaadmId, DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        var a = _store.Get(reaadmId);
        var deny = new TorrentActionGatePolicy.Decision(false, "state-not-parked", TorrentOperationalPosture.Parked);
        if (a is null) return deny;
        if (a.State != MagnetResolverState.Parked)
        {
            // The first Retry moves Parked -> Accepted. A second press inside
            // the cool-down must still report the Gate's real reason (DP-73-16),
            // not hide it behind the state check.
            var pre = _gate.Evaluate(TorrentAutonomyLevel.Automatic, false, false, ts,
                a.last_automatic_action_utc, a.automatic_actions_today, null, TorrentOperationalPosture.Parked);
            if (!pre.Allowed)
            {
                _journal.Append(JournalEvent.Create("gate.decision", reaadmId,
                    evidence: new { action = "retry", allowed = false, reason = pre.Reason }));
                return pre;
            }
            return deny;
        }
        var decision = EvaluateGate(a, ts, TorrentAutonomyLevel.Automatic, false);
        _journal.Append(JournalEvent.Create("gate.decision", reaadmId,
            evidence: new { action = "retry", allowed = decision.Allowed, reason = decision.Reason }));
        if (!decision.Allowed) return decision;
        a.State = MagnetResolverState.Accepted;
        a.hold_reason = string.Empty;
        a.deadline_ts = ts.AddSeconds(a.timeout_s);
        _store.Put(a);
        _timer.Set(new ResolverDeadline { reaadm_id = a.reaadm_id, infohash = a.infohash,
            deadline_utc = a.deadline_ts.Value, timeout_s = a.timeout_s });
        return decision;
    }

    // ---- Detection (followedBy / state truth / GID remap) --------------

    public bool LinkPayloadGid(string reaadmId, string metadataGid, string payloadGid, DateTimeOffset? now = null)
    {
        var a = _store.Get(reaadmId);
        if (a is null || string.IsNullOrWhiteSpace(payloadGid)) return false;
        var ts = now ?? DateTimeOffset.UtcNow;
        _store.BindGid(metadataGid, reaadmId, "metadata", ts);
        _store.BindGid(payloadGid, reaadmId, "payload", ts);
        _journal.Append(JournalEvent.Create("gid_history", reaadmId, metadataGid,
            evidence: new { role = "metadata" }));
        _journal.Append(JournalEvent.Create("gid_history", reaadmId, payloadGid,
            evidence: new { role = "payload", linked_from = metadataGid }));
        return true;
    }

    public string? FindPayloadGidByInfoHash(string infohash, IReadOnlyList<string>? candidates = null)
    {
        var attempt = _store.FindByInfoHash(infohash);
        if (attempt is null) return null;
        var gids = _store.GidsFor(attempt.reaadm_id).Where(g => g.role == "payload").Select(g => g.gid).ToList();
        if (candidates is not null)
        {
            var match = gids.FirstOrDefault(g => candidates.Contains(g, StringComparer.Ordinal));
            if (match is not null) return match;
            return candidates.FirstOrDefault(); // tolerate missing followedBy
        }
        return gids.FirstOrDefault();
    }

    public bool HandlesEngineRestart(string reaadmId, string payloadGid, DateTimeOffset? now = null)
    {
        var a = _store.Get(reaadmId);
        if (a is null) return false;
        // Deadline persisted in _timer; just rebind the payload GID found by
        // the startup reconciler, preserving one reaadm_id and one timeline.
        return LinkPayloadGid(reaadmId, "gid-meta-restart", payloadGid, now);
    }

    // ---- R6/R7: errors, cache repair/eviction --------------------------

    public ResolverErrorOutcome MapError(int code) => MagnetErrorMapper.Map(code);

    public MetadataCacheEntry RepairFromFallback(string infohash, byte[] bytes, DateTimeOffset? now = null)
    {
        var entry = _cache.Write(infohash, bytes, "engine_saved_fallback", now);
        _cache.MarkVerified(infohash);
        _journal.Append(JournalEvent.Create("metadata.cache_repaired", null,
            evidence: new { infohash, source = "engine_saved_fallback" }));
        return entry;
    }

    public IReadOnlyList<MetadataCacheEntry> Evict(DateTimeOffset now, int maxAgeDays = 90)
    {
        var evicted = _cache.Evict(now, maxAgeDays);
        foreach (var e in evicted)
            _journal.Append(JournalEvent.Create("metadata.evicted", null,
                evidence: new { infohash = e.infohash, age_days = Math.Max(0, (int)(now - e.saved_at).TotalDays) }));
        return evicted;
    }
}
