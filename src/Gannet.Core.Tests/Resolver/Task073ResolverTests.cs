using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Identity;
using Gannet.Core.Journal;
using Gannet.Core.Resolver;
using Xunit;

namespace Gannet.Core.Tests.Resolver;

// TASK 0.73 §5 — full unit-test name list. Each test is deterministic: an
// explicit clock, an isolated temp profile root, and no network/engine IO.
public sealed class Task073ResolverTests : IDisposable
{
    private readonly string _dir;
    private readonly TorrentJournal _journal;
    private readonly ResolverStore _store;
    private readonly MetadataCacheStore _cache;
    private readonly ResolverTimeoutTimer _timer;
    private readonly MagnetResolver _resolver;
    private readonly byte[] _torrent;
    private readonly string _infohash;
    private readonly string _magnet;
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    public Task073ResolverTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-j073-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _journal = new TorrentJournal(Path.Combine(_dir, "journal.db"));
        _store = new ResolverStore(Path.Combine(_dir, "resolver"));
        _cache = new MetadataCacheStore(Path.Combine(_dir, "cache"));
        _timer = new ResolverTimeoutTimer(Path.Combine(_dir, "resolver", "deadlines.json"));
        _resolver = new MagnetResolver(_store, _cache, _timer, _journal);
        _torrent = SingleFileTorrent();
        _infohash = TorrentPreview.Parse(_torrent).InfoHashHex;
        _magnet = "magnet:?xt=urn:btih:" + _infohash + "&dn=fixture";
    }

    public void Dispose() { _journal.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private MagnetAttempt Resolving(string? magnet = null, TorrentLinkFollowMode mode = TorrentLinkFollowMode.Payload)
    {
        var a = _resolver.Accept(magnet ?? _magnet, mode, Path.Combine(_dir, "downloads"), now: Now);
        _resolver.BeginResolving(a.reaadm_id);
        return a;
    }

    // ---------- ResolverState (7) ----------

    [Fact]
    public void Resolver_StartsAccepted_OnMagnetAdd()
    {
        var a = _resolver.Accept(_magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        Assert.Equal(MagnetResolverState.Accepted, a.State);
        Assert.Equal(Now.AddSeconds(600), a.deadline_ts);
        Assert.NotNull(_timer.Get(a.reaadm_id));
    }

    [Fact]
    public void Resolver_TransitionsAcceptedToResolving()
    {
        var a = _resolver.Accept(_magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        Assert.True(_resolver.BeginResolving(a.reaadm_id));
        Assert.Equal(MagnetResolverState.Resolving, _store.Get(a.reaadm_id)!.State);
    }

    [Fact]
    public void Resolver_TransitionsResolvingToCached_OnVerifiedBytes()
    {
        var a = Resolving();
        Assert.True(_resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now));
        Assert.Equal(MagnetResolverState.Cached, _store.Get(a.reaadm_id)!.State);
        Assert.True(_cache.HasVerified(_infohash));
    }

    [Fact]
    public void Resolver_TransitionsCachedToReleased_OnlyAfterGateAllow()
    {
        var a = Resolving();
        Assert.False(_resolver.RequestRelease(a.reaadm_id, Now).Allowed); // not cached yet
        _resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now);
        _resolver.RecordScannerCheckpoint(a.reaadm_id, Now);
        var d = _resolver.RequestRelease(a.reaadm_id, Now);
        Assert.True(d.Allowed);
        Assert.Equal(MagnetResolverState.Released, _store.Get(a.reaadm_id)!.State);
    }

    [Fact]
    public void Resolver_TransitionsToParked_OnDeadlineNotError()
    {
        var a = Resolving();
        Assert.False(_resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(599)));
        Assert.True(_resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(601)));
        var state = _store.Get(a.reaadm_id)!;
        Assert.Equal(MagnetResolverState.Parked, state.State);
        Assert.Equal("no_metadata_source", state.hold_reason);
        Assert.Empty(_journal.Query(a.reaadm_id, kind: "error"));
        Assert.NotEmpty(_journal.Query(a.reaadm_id, kind: "metadata.timeout"));
    }

    [Fact]
    public void Resolver_RejectsInvalidMagnet_WithoutStartingTimer()
    {
        var a = _resolver.Accept("not a magnet at all", TorrentLinkFollowMode.Payload, _dir, now: Now);
        Assert.Equal(MagnetResolverState.Rejected, a.State);
        Assert.Null(_timer.Get(a.reaadm_id));
        Assert.Equal("27", a.error_code);
    }

    [Fact]
    public void Resolver_RestoresDeadline_AfterRestart()
    {
        var a = _resolver.Accept(_magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        var restarted = new ResolverTimeoutTimer(Path.Combine(_dir, "resolver", "deadlines.json"));
        var d = restarted.Get(a.reaadm_id);
        Assert.NotNull(d);
        Assert.Equal(a.deadline_ts, d!.deadline_utc);
        Assert.Equal("resolver", d.deadline_source);
    }

    // ---------- AddComposer (9) ----------

    [Fact]
    public void AddComposer_SetsPauseMetadataTrue()
        => Assert.Equal("true", MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options["pause-metadata"]);

    [Fact]
    public void AddComposer_SetsBtSaveMetadataTrue_WhenCachingRequired()
        => Assert.Equal("true", MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options["bt-save-metadata"]);

    [Fact]
    public void AddComposer_SetsBtStopTimeoutExplicitly()
        => Assert.Equal("600", MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options["bt-stop-timeout"]);

    [Fact]
    public void AddComposer_WritesSeedRatioExplicitly_NeverImplicitOne()
    {
        var o = MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options;
        Assert.True(o.ContainsKey("seed-ratio"));
        Assert.NotEqual("1", o["seed-ratio"]);
    }

    [Fact]
    public void AddComposer_PinsDirAtAddTime()
        => Assert.Equal(_dir, MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options["dir"]);

    [Fact]
    public void AddComposer_HonorsFollowTorrentMem_WhenCacheExistsAndVerifies()
        => Assert.Equal("mem", MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.PayloadInMemory, true).FollowTorrentValue);

    [Fact]
    public void AddComposer_ForcesDiskForMem_WhenNoCache_AndJournalsDeviation()
    {
        var plan = MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.PayloadInMemory, false);
        Assert.Equal("true", plan.FollowTorrentValue);
        Assert.True(plan.ForcedDiskForMem);
        Assert.NotNull(plan.DeviationReason);
        var a = _resolver.Accept(_magnet, TorrentLinkFollowMode.PayloadInMemory, _dir, now: Now);
        Assert.True(_journal.Query(a.reaadm_id, kind: "metadata.file_cleaned").Count > 0);
    }

    [Fact]
    public void AddComposer_NeverSetsRemoveControlFile()
        => Assert.False(MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false).Options.ContainsKey("remove-control-file"));

    [Fact]
    public void AddComposer_RejectsUnknownOption()
    {
        var plan = MagnetAddComposer.Compose(_dir, TorrentLinkFollowMode.Payload, false,
            extra: new Dictionary<string, string> { ["bogus-option"] = "1" });
        Assert.Contains(plan.Errors, e => e.Contains("unknown-option"));
    }

    // ---------- Detection (5) ----------

    [Fact]
    public void Detector_UsesFollowedBy_ToLinkPayloadGid()
    {
        var a = Resolving();
        Assert.True(_resolver.LinkPayloadGid(a.reaadm_id, "gid-meta-1", "gid-payload-1", Now));
        Assert.Equal("metadata", _store.Gid("gid-meta-1")!.role);
        Assert.Equal("payload", _store.Gid("gid-payload-1")!.role);
        Assert.Equal(a.reaadm_id, _store.ResolveReaadmId("gid-payload-1"));
    }

    [Fact]
    public void Detector_FindsPayloadGidByInfohash_WhenEventMissed()
    {
        var a = Resolving();
        _resolver.LinkPayloadGid(a.reaadm_id, "gid-meta-1", "gid-payload-2", Now);
        Assert.Equal("gid-payload-2", _resolver.FindPayloadGidByInfoHash(_infohash));
    }

    [Fact]
    public void Detector_DoesNotEmitTwoTorrents_ForOneReaadmId()
    {
        var a = Resolving();
        _resolver.LinkPayloadGid(a.reaadm_id, "gid-meta-1", "gid-payload-1", Now);
        Assert.Equal(a.reaadm_id, _store.ResolveReaadmId("gid-meta-1"));
        Assert.Equal(a.reaadm_id, _store.ResolveReaadmId("gid-payload-1"));
        var map = new TorrentIdentityMap();
        map.BindWithRole(a.reaadm_id, "gid-meta-1", "metadata");
        map.BindWithRole(a.reaadm_id, "gid-payload-1", "payload");
        Assert.True(map.LinksTwoRolesToOneTorrent(a.reaadm_id));
    }

    [Fact]
    public void Detector_ToleratesMissingFollowedBy()
    {
        var a = Resolving();
        _resolver.LinkPayloadGid(a.reaadm_id, "gid-meta-1", "gid-payload-1", Now);
        Assert.NotNull(_resolver.FindPayloadGidByInfoHash(_infohash, new[] { "unknown-gid" }));
    }

    [Fact]
    public void Detector_HandlesEngineRestart_MidResolution()
    {
        var a = Resolving();
        var deadlineBefore = _timer.Get(a.reaadm_id)!.deadline_utc;
        Assert.True(_resolver.HandlesEngineRestart(a.reaadm_id, "gid-payload-restart", Now));
        Assert.Equal(a.reaadm_id, _store.ResolveReaadmId("gid-payload-restart"));
        Assert.Equal(deadlineBefore, _timer.Get(a.reaadm_id)!.deadline_utc);
    }

    // ---------- Cache (10) ----------

    [Fact]
    public void Cache_CopiesBeforeUnpause_OrderingEnforced()
    {
        var a = Resolving();
        _resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now);
        _resolver.RecordScannerCheckpoint(a.reaadm_id, Now);
        _resolver.RequestRelease(a.reaadm_id, Now);
        Assert.True(_resolver.WasCachedBeforeRelease(a.reaadm_id));
        var kinds = _journal.Query(a.reaadm_id).Select(e => e.kind).ToList();
        Assert.True(kinds.IndexOf("metadata.resolved") < kinds.IndexOf("released"));
    }

    [Fact]
    public void Cache_VerifiesParseAndInfohash()
        => Assert.True(MetadataCacheVerifier.Verify(_torrent, _infohash).Verified);

    [Fact]
    public void Cache_RejectsMismatchedInfohash()
    {
        var v = MetadataCacheVerifier.Verify(_torrent, new string('a', 40));
        Assert.False(v.Verified);
        Assert.Equal("infohash_mismatch", v.Error);
    }

    [Fact]
    public void Cache_HandlesStaleTorrentInDir_DoesNotTrustPreexistingFile()
    {
        var a = Resolving();
        _cache.MarkPreExisting(_infohash);
        Assert.False(_resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now));
        Assert.Equal(MagnetResolverState.Parked, _store.Get(a.reaadm_id)!.State);
        Assert.Equal("metadata_cache_failed", _store.Get(a.reaadm_id)!.hold_reason);
        Assert.False(_cache.HasVerified(_infohash));
    }

    [Fact]
    public void Cache_EncryptsAtRest_DpapiRoundTrip()
    {
        Assert.True(MetadataEncryption.RoundTripsByteEqual(_torrent));
        _cache.Write(_infohash, _torrent, "engine_save", Now);
        var onDisk = File.ReadAllBytes(Path.Combine(_cache.Root, "blobs", _infohash + ".blob"));
        Assert.False(onDisk.AsSpan().SequenceEqual(_torrent));
        Assert.Equal(_torrent, _cache.TryRead(_infohash, out _));
    }

    [Fact]
    public void Cache_FailureBlocksRelease_AndSetsParked()
    {
        var a = Resolving();
        _resolver.OnCacheFailed(a.reaadm_id, "simulated_write_failure", Now);
        Assert.Equal(MagnetResolverState.Parked, _store.Get(a.reaadm_id)!.State);
        Assert.False(_resolver.RequestRelease(a.reaadm_id, Now).Allowed);
    }

    // Live filesystem failure, not a hand-called OnCacheFailed: the blobs
    // directory is replaced by a file so the real Write throws. The resolver
    // must turn that I/O failure into Parked, and the gated override must still
    // be available.
    [Fact]
    public void Cache_WriteFailure_ParksAndAllowsGatedOverride()
    {
        var a = Resolving();
        var blobs = Path.Combine(_cache.Root, "blobs");
        Directory.Delete(blobs, recursive: true);
        File.WriteAllText(blobs, "blocked");

        Assert.False(_resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now));
        Assert.Equal(MagnetResolverState.Parked, _store.Get(a.reaadm_id)!.State);
        Assert.Equal("metadata_cache_failed", _store.Get(a.reaadm_id)!.hold_reason);
        Assert.False(_resolver.RequestRelease(a.reaadm_id, Now).Allowed);
        var cacheFailed = Assert.Single(_journal.Query(a.reaadm_id, kind: "metadata.cache_failed"));
        Assert.Contains("cache_write_failed:", cacheFailed.evidence_json);

        var overrideDecision = _resolver.ContinueWithoutCache(a.reaadm_id, Now);
        Assert.True(overrideDecision.Allowed);
        Assert.Equal(MagnetResolverState.Scanned, _store.Get(a.reaadm_id)!.State);
        Assert.NotEmpty(_journal.Query(a.reaadm_id, kind: "gate.decision"));
        Assert.NotEmpty(_journal.Query(a.reaadm_id, kind: "metadata.cache_failed_user_override"));
    }

    [Fact]
    public void Cache_OverrideContinuesWithoutCache_OnlyViaGate()
    {
        var a = Resolving();
        _resolver.OnCacheFailed(a.reaadm_id, "readonly_cache", Now);
        var d = _resolver.ContinueWithoutCache(a.reaadm_id, Now);
        Assert.True(d.Allowed);
        Assert.Equal(MagnetResolverState.Scanned, _store.Get(a.reaadm_id)!.State);
        Assert.NotEmpty(_journal.Query(a.reaadm_id, kind: "gate.decision"));
        Assert.NotEmpty(_journal.Query(a.reaadm_id, kind: "metadata.cache_failed_user_override"));
    }

    [Fact]
    public void Cache_RepairsFromEngineSavedFallback()
    {
        var e = _resolver.RepairFromFallback(_infohash, _torrent, Now);
        Assert.Equal("engine_saved_fallback", e.source);
        Assert.True(_cache.HasVerified(_infohash));
        Assert.NotEmpty(_journal.Query(kind: "metadata.cache_repaired"));
    }

    [Fact]
    public void Cache_EvictsAfter90Days_WithJournalEvent()
    {
        _cache.Write(_infohash, _torrent, "engine_save", Now.AddDays(-100));
        var evicted = _resolver.Evict(Now);
        Assert.Single(evicted);
        Assert.NotEmpty(_journal.Query(kind: "metadata.evicted"));
        Assert.False(_cache.HasVerified(_infohash));
    }

    [Fact]
    public void Cache_EvictionNeverDeletesPayload()
    {
        var payload = Path.Combine(_dir, "downloads", "payload.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        File.WriteAllBytes(payload, new byte[] { 1, 2, 3 });
        _cache.Write(_infohash, _torrent, "engine_save", Now.AddDays(-100));
        _resolver.Evict(Now);
        Assert.True(File.Exists(payload));
    }

    // ---------- Release (5) ----------

    [Fact]
    public void Release_RequiresGateAllow()
    {
        var a = _store.Get(Resolving().reaadm_id)!;
        Assert.False(_resolver.RequestRelease(a.reaadm_id, Now).Allowed);
        Assert.Equal(MagnetResolverState.Resolving, _store.Get(a.reaadm_id)!.State);
    }

    [Fact]
    public void Release_RefusedByCooldown_StaysPaused()
    {
        var a = _store.Get(Resolving().reaadm_id)!;
        a.State = MagnetResolverState.Scanned;
        a.last_automatic_action_utc = Now.AddSeconds(-10);
        _store.Put(a);
        var d = _resolver.RequestRelease(a.reaadm_id, Now);
        Assert.False(d.Allowed);
        Assert.Equal("cooldown-active", d.Reason);
        Assert.Equal(MagnetResolverState.Scanned, _store.Get(a.reaadm_id)!.State);
    }

    [Fact]
    public void Release_RefusedByDailyCap_StaysPaused()
    {
        var a = _store.Get(Resolving().reaadm_id)!;
        a.State = MagnetResolverState.Scanned;
        a.automatic_actions_today = 6;
        _store.Put(a);
        var d = _resolver.RequestRelease(a.reaadm_id, Now);
        Assert.False(d.Allowed);
        Assert.Equal("daily-cap-exhausted", d.Reason);
    }

    [Fact]
    public void Release_JournalsPositionDeferred_NotRestored()
    {
        var a = Resolving();
        _resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now);
        _resolver.RecordScannerCheckpoint(a.reaadm_id, Now);
        _resolver.RequestRelease(a.reaadm_id, Now);
        var e = Assert.Single(_journal.Query(a.reaadm_id, kind: "position.restore_deferred"));
        Assert.Contains("T3_forward", e.evidence_json);
    }

    [Fact]
    public void Release_ScannerStubJournalsSkippedWhenF24Absent()
    {
        var a = Resolving();
        _resolver.OnMetadataResolved(a.reaadm_id, _torrent, "engine_save", Now);
        _resolver.RecordScannerCheckpoint(a.reaadm_id, Now);
        var e = Assert.Single(_journal.Query(a.reaadm_id, kind: "scan.skipped"));
        Assert.Contains("F24_forward", e.evidence_json);
    }

    // ---------- Timeout (4) ----------

    [Fact]
    public void Timeout_FiresAtPersistedDeadline()
    {
        var a = Resolving();
        Assert.False(_resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(599)));
        Assert.True(_resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(600)));
        Assert.True(_timer.Get(a.reaadm_id)!.fired);
    }

    [Fact]
    public void Timeout_MapsSurfaceCode2ToParked()
    {
        var outcome = _resolver.MapError(2);
        Assert.Equal(MagnetResolverState.Parked, outcome.State);
        Assert.Equal("no_metadata_source", outcome.HoldReason);
        var a = Resolving();
        _resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(601));
        Assert.Empty(_journal.Query(a.reaadm_id, kind: "error"));
    }

    [Fact]
    public void Timeout_PeerCountCapturedAtTimeout()
    {
        var a = Resolving();
        _resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(601), peerCount: 7);
        Assert.Contains("peer_count_at_timeout", _journal.Query(a.reaadm_id, kind: "metadata.timeout").Single().evidence_json);
        Assert.Equal(7, _timer.Get(a.reaadm_id)!.peer_count_at_timeout);
    }

    [Fact]
    public void Timeout_RetryRespectsGateCooldown()
    {
        var a = Resolving();
        _resolver.FireTimeout(a.reaadm_id, Now.AddSeconds(601));
        Assert.True(_resolver.Retry(a.reaadm_id, Now).Allowed);
        var second = _resolver.Retry(a.reaadm_id, Now); // immediately again: Gate cooldown still active
        Assert.False(second.Allowed);
        Assert.Equal("cooldown-active", second.Reason);
    }

    // ---------- Errors (9) ----------

    [Fact]
    public void Error2_SurfaceCodeMapsToParked_NotError()
    {
        var o = MagnetErrorMapper.Map(2);
        Assert.Equal(MagnetResolverState.Parked, o.State);
        Assert.False(o.Terminal);
        Assert.True(MagnetErrorMapper.IsOwnedByResolver(2));
    }

    [Fact]
    public void Error12_DuplicateInfohash_NamesExistingReaadmId()
    {
        var first = _resolver.Accept(_magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        var second = _resolver.Accept(_magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        Assert.Equal("duplicate_infohash", second.hold_reason);
        Assert.Contains(first.reaadm_id, _journal.Query(second.reaadm_id, kind: "error").Single().evidence_json);
        Assert.Null(_timer.Get(second.reaadm_id));
    }

    [Theory]
    [InlineData(13, "file_exists")]
    [InlineData(14, "rename_failed")]
    [InlineData(28, "option_rejected")]
    public void Error13_14_28_UserAndConfig_NeedsAttention(int code, string reason)
    {
        var o = MagnetErrorMapper.Map(code);
        Assert.Equal(MagnetResolverState.NeedsAttention, o.State);
        Assert.Equal(reason, o.HoldReason);
    }

    [Fact]
    public void Error13_FileExists_NeedsAttention() => Assert.Equal("file_exists", MagnetErrorMapper.Map(13).HoldReason);

    [Fact]
    public void Error14_RenameFailed_NeedsAttention() => Assert.Equal("rename_failed", MagnetErrorMapper.Map(14).HoldReason);

    [Theory]
    [InlineData(25)]
    [InlineData(26)]
    public void Error25_26_CorruptTorrent_Rejected(int code)
    {
        var o = MagnetErrorMapper.Map(code);
        Assert.Equal(MagnetResolverState.Rejected, o.State);
        Assert.Equal("corrupt_torrent", o.HoldReason);
    }

    [Fact]
    public void Error27_InvalidMagnet_Rejected()
    {
        var o = MagnetErrorMapper.Map(27);
        Assert.Equal(MagnetResolverState.Rejected, o.State);
        Assert.Equal("invalid_magnet", o.HoldReason);
    }

    [Fact]
    public void Error28_OptionRejected_NeedsAttention() => Assert.Equal("option_rejected", MagnetErrorMapper.Map(28).HoldReason);

    [Fact]
    public void Error9_15_16_17_18_19_ForwardedToCasebook()
    {
        foreach (var code in new[] { 9, 15, 16, 17, 18, 19 })
        {
            Assert.True(MagnetErrorMapper.IsForwardedToCasebook(code));
            Assert.StartsWith("casebook:", MagnetErrorMapper.Map(code).HoldReason);
        }
    }

    [Fact]
    public void ErrorUnknown_FallsToNeedsAttention()
    {
        var o = MagnetErrorMapper.Map(999);
        Assert.Equal(MagnetResolverState.NeedsAttention, o.State);
        Assert.Equal("unmapped_code", o.HoldReason);
    }

    // ---------- Redaction (3) ----------

    [Fact]
    public void Redactor_StoresInfohashOnly_NotRawMagnet()
    {
        var magnet = _magnet + "&tr=http%3A%2F%2Ftracker.example%2Fannounce%3Fpasskey%3DSECRET";
        var a = _resolver.Accept(magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        Assert.DoesNotContain("SECRET", a.magnet_redacted);
        Assert.DoesNotContain("tr=", a.magnet_redacted);
        Assert.Contains(_infohash[..10], a.magnet_redacted);
    }

    [Fact]
    public void Redactor_ReducesTrToSchemeHostPort()
        => Assert.Equal("udp://tracker.example:1337", MagnetRedactor.ReduceTracker("udp://tracker.example:1337/announce?passkey=SECRET"));

    [Fact]
    public void Redactor_EvidenceAndExportByteScanFindsNoPasskey()
    {
        var magnet = _magnet + "&tr=http%3A%2F%2Ftracker.example%2Fannounce%3Fpasskey%3DSECRET";
        var a = _resolver.Accept(magnet, TorrentLinkFollowMode.Payload, _dir, now: Now);
        var json = new JournalExporter().Export(_journal.Query(a.reaadm_id)).Json;
        Assert.DoesNotContain("SECRET", json);
        Assert.DoesNotContain("passkey=", json);
        Assert.DoesNotContain("magnet:?", json);
    }

    // ---------- bencode fixture helpers (mirror TorrentPreviewTests) -------

    private static byte[] SingleFileTorrent() => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("info", BDict(
            ("length", Int(1234)),
            ("name", Enc("sample.bin")),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

    private static byte[] Enc(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Cat(Encoding.ASCII.GetBytes(bytes.Length + ":"), bytes);
    }
    private static byte[] Int(long value) => Encoding.ASCII.GetBytes($"i{value}e");
    private static byte[] BDict(params (string Key, byte[] Value)[] entries)
    {
        var parts = new List<byte[]> { new[] { (byte)'d' } };
        foreach (var (k, v) in entries) { parts.Add(Enc(k)); parts.Add(v); }
        parts.Add(new[] { (byte)'e' });
        return Cat(parts.ToArray());
    }
    private static byte[] Cat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var o = 0;
        foreach (var p in parts) { Array.Copy(p, 0, result, o, p.Length); o += p.Length; }
        return result;
    }
}
