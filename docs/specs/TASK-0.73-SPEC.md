**TASK 0.73 — Smart Magnet Resolver (F3) — Authoritative Specification (restated, unabridged)**

**Recorded owner decisions carried into this spec:**
- **D‑73‑01 (accepted, 2026‑11‑17):** default `follow-torrent=mem` behavior is the forced‑disk‑for‑metadata‑phase + clean‑after‑copy deviation in §2.4, journaled per magnet. DP‑73‑15 records it.
- **D‑73‑02 (accepted, 2026‑11‑17):** code‑2 timeout mapping is owned by this resolver. Closes **R‑72‑03**.
- **D‑73‑03 (accepted, 2026‑11‑17):** **R‑72‑01** (100‑magnet soak) and **R‑72‑02** (fault subset) are folded into this task via DP‑73‑13 and DP‑73‑08/09/10. Marked closed in the completion report.

---

## 0. Agent operating instructions

1. **Use the DeskPet tool for every manual test in §7.** DeskPet performs the UI actions (paste magnet, click Retry, open resolver card, open exported journal in viewer) and captures screenshots; you assert against the Journal, cache store, engine state, and filesystem. RPC‑only checks are not a substitute for a DeskPet ID.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek is your guide for test design and log interpretation, never a source of truth about aria2. Follow §8.
3. **Do not stop until the user says stop.** On a failed test: journal `resolver.task{test_id, outcome=fail}`, classify with §8, open a fix sub‑task, continue to the next test. Keep the regression/soak loop running during the handshake wait.
4. **This is the first feature with mutating actions.** Every resolver action that changes engine state (unpause/release, retry, cache repair, forced‑disk override) goes through the T0.71 `TorrentActionGatePolicy`: cool‑down, daily cap, circuit breaker, private‑torrent AskFirst, never delete payload. Journal `gate.decision{action, allowed, reason, contributors}` for every attempt, including refusals.
5. **Hard invariants unchanged:** never delete payload or `.aria2`; never change a `Locked` override; never store a passkey, tracker query, or raw magnet URI on disk or in an export; never mutate outside the Gate.

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Resolver state machine** | `Accepted → Resolving → Cached → Scanned → Released / Rejected / TimedOut(Parked)` with crash‑safe persisted timers |
| **Add path** | Magnet classification (xt‑only, tr‑bearing, malformed), option composition for the metadata phase, `pause-metadata=true`, `bt-save-metadata=true`, explicit `bt-stop-timeout`, `dir` pinned at add, explicit seed options |
| **Resolution detection** | Event **and** state truth (T4 pattern): `followedBy` on metadata GID **or** `bittorrent` section on payload GID; never rely on a single event that can be missed while Gannet is closed |
| **GID remap** | Metadata GID → payload GID linked to one stable `reaadm_id`; `gid_history` row; Timeline continuity (C4 applied) |
| **Metadata cache** | Copy **before** any destination rule and **before** unpause; parse + infohash‑match verification; DPAPI‑encrypted at rest (Windows‑only scope); 90‑day eviction inherited from T0.70 with journaled `metadata.evicted` |
| **Engine‑native fallback** | `bt-load-saved-metadata=true` at startup; four `source` values; cache repair event |
| **Release gate** | Scanner checkpoint via `getFiles` on paused payload download; unpause only through Gate; queue position handled honestly (T3 not built — journal `position.restore_deferred{reason=T3_forward}`) |
| **Timeout / Parked** | Resolver‑owned authoritative deadline (not aria2’s surface code) → `Parked{no_metadata_source}`; never `Error`; retry available |
| **Error mapping** | Codes 2 (owned here), 12, 13, 14, 25, 26, 27, 28 for magnet paths; unknown → `NeedsAttention{unmapped_code}`; forward 9/15–19 to existing Doctor casebook entries (0.72) |
| **`follow-torrent=mem` conflict** | Per D‑73‑01: forced‑disk‑for‑metadata‑phase + clean‑after‑copy, journaled per magnet (see §2.4) |
| **UI** | Resolver card (state, source, sample age, evidence), Retry, Continue‑without‑cache (gated override), Open folder; Timeline events |
| **Tests/evidence** | Unit + integration + 18 DeskPet IDs + 100‑magnet soak + completion report |

### 1.2 Out of scope (forward references)

- Self‑healing rungs (F2), queue ownership/position restore (T3/F5), bitfield sampling and `getPeers` (F6), Storage Manager path moves (F20), Privacy Guard (F23), Scanner rules beyond the checkpoint call (F24), Rules engine (F18), full HTTP‑download resolver (HTTP identity keys land with F8).
- Full payload completion contract (F17/T4) — resolver only detects **metadata** resolution; payload completion remains 0.72 Observer behavior.

### 1.3 Pre‑flight IDs (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| **P‑73‑01** | 0.72 artifacts compile; Observer/Journal runtime is live (startup backfill + add + pause/resume) | Block; journal `task.blocked{reason=observer_runtime}` |
| **P‑73‑02** | Bundled `aria2c.exe` reports **1.37.0** and supports `followedBy`, `pause-metadata`, `bt-save-metadata`, `bt-load-saved-metadata` (probe via `getGlobalOption`/`getOption` read‑back) | Block; journal capability probe result |
| **P‑73‑03** | `bt-stop-timeout` default is confirmed **0 (disabled)** on the build; resolver must set it explicitly at add | If not 0, still set explicitly and journal `engine.default_differs` |
| **P‑73‑04** | Metadata cache store path is writable and DPAPI encryption round‑trips (encrypt → decrypt → byte‑equal) | Block cache; resolver refuses to release (fail‑safe) |
| **P‑73‑05** | Existing bencode/`.torrent` parser (from v1/T0.60 integrity work) can parse a `.torrent` and compute infohash | Block; reuse — do not write a second parser |

All five results go to `docs/evidence/TASK-0.73/build/capability-probe.md` and journal `resolver.capability{engine_version, features, bt_stop_timeout_default}`.

---

## 2. Verified aria2 facts this task depends on

Each is a design constraint, not a comment.

**2.1 `bt-save-metadata` writes `<infohash>.torrent` into `dir` and does not overwrite** (manual). This is the T12 trap: a stale file with the same name silently suppresses the save. Resolver must verify presence **and** parse/infohash‑match; if the on‑disk file pre‑existed it cannot be trusted as fresh, and the resolver must obtain bytes from a trustworthy source (engine fallback, forced‑disk path) or fail to Parked — never silently release.

**2.2 `bt-load-saved-metadata` default `false`** (manual): when true, engine reads saved file before DHT. Resolver sets this at startup as the second path; not a substitute for the Gannet cache, the fallback when the Gannet cache is missing/corrupt.

**2.3 `pause-metadata=true`** pauses the download created from resolved metadata. Enables the scanner checkpoint: `getFiles` on the paused **payload** download before any bytes land. Effective only with RPC enabled (already invariant).

**2.4 `follow-torrent` modes (`true|false|mem`)** — T0.70 accepted all three. With `mem`, the `.torrent` is kept in memory and **not written to disk**, so there are no bytes to copy. **Accepted decision D‑73‑01:** when the user’s mode is `mem` and no verified Gannet cache row exists for the infohash, the resolver adds the magnet with `follow-torrent=true` + `bt-save-metadata=true` for the metadata phase only, copies and verifies bytes into the cache, then cleans the on‑disk `.torrent` using the existing T0.69 metadata‑cleanliness component (journal `metadata.file_cleaned{reason=user_mode_mem}`). If the cache row already exists and verifies, `mem` is honored as‑is. Journaled per magnet.

**2.5 Metadata GID ≠ payload GID.** Magnet add returns the metadata download GID; on completion, aria2 creates a new download exposed via `followedBy` on the metadata GID. Resolver must link both GIDs to one `reaadm_id`; Timeline must not show two torrents.

**2.6 `bt-stop-timeout` default 0 = disabled.** A magnet that never resolves sits forever unless the resolver sets a value at add. Resolver sets `bt-stop-timeout` explicitly (default 600 s, configurable) and treats **its own persisted deadline** as authoritative; whatever surface error code the engine emits on stop (possibly 2) is mapped to `Parked{no_metadata_source}`, never `Error`. (Ownership recorded in D‑73‑02.)

**2.7 Magnet URIs carry `tr=` announce URLs which may contain passkeys.** Redaction covers the raw magnet, not just HTTP logs: store `xt` infohash only; tracker URLs reduced to `scheme://host:port`; evidence screenshots cropped/masked.

**2.8 Path options on an active download restart it from zero and orphan partials (T2 class).** The resolver never changes `dir`/`out`/`index-out` on an active download; the only path mutation is `dir` **at add time**, before the download exists, which is safe.

---

## 3. Implementation phases

### Core implementation phases (R0–R5)

**R0 — Pre‑flight and capability pinning.**
Run P‑73‑01…05; persist results; write `resolver.capability{engine_version, features, bt_stop_timeout_default}`.
Exit: all five green or a precise block event.

**R1 — Domain model and stores.**

Deliverables:
- `Gannet.Core/Resolver/MagnetResolverState.cs` — enum + transition table
- `Gannet.Core/Resolver/MagnetResolver.cs` — orchestrator (event‑driven + one persisted timer)
- `Gannet.Core/Resolver/MagnetAddComposer.cs` — option set for the metadata phase (dir, bt‑save‑metadata, pause‑metadata, bt‑stop‑timeout, follow‑torrent policy, explicit seed options — seed‑ratio never implicit, T8)
- `Gannet.Core/Resolver/MetadataCacheStore.cs` — DPAPI‑encrypted blob + `sha256` + `infohash` + `source` + `saved_at` + ACL path
- `Gannet.Core/Resolver/MetadataCacheVerifier.cs` — parse + infohash match (reuses P‑73‑05 parser)
- `Gannet.Core/Resolver/ResolverTimeoutTimer.cs` — persisted deadline; survives restart
- `Gannet.Core/Resolver/MagnetRedactor.cs` — infohash‑only storage, `tr` reduction, screenshot‑safe strings

Data model additions:

| Store | Key | Contents |
|---|---|---|
| `metadata_cache` | `infohash` | encrypted blob ref, `sha256`, `source` (`engine_save`/`reaadm_cache`/`engine_saved_fallback`/`dht`), `saved_at`, `verified` bool |
| `magnet_attempts` | `reaadm_id` | `infohash`, `magnet_redacted`, `first_seen`, `last_attempt`, `deadline_ts`, `outcome`, `timeout_s`, `follow_mode` |
| `gid_history` | `gid` | `reaadm_id`, `role` (`metadata`/`payload`), `linked_at` |

Exit: store round‑trip tests green; DPAPI round‑trip green; no plaintext magnet in any store.

**R2 — Add path.**
Classify input (magnet with `xt` only, with `tr`, malformed). Compose options. Call `addUri` through the existing RPC client. On accept, write `torrent.added`, identity rows (`gid role=metadata`), `magnet_attempts` row with persisted deadline, start timer. On code 27 or malformed parse, reject immediately without starting a timer.

Exit: add‑composer unit tests green (including `mem` policy and explicit seed options); DP‑73‑07.

**R3 — Resolution detection and cache copy (ordering is the feature).**

Behaviour:
1. Detect resolution by **state truth first**: on‑demand `tellStatus` of the metadata GID; if `followedBy` present → payload GID. If event arrived, same check. If Gannet was closed, startup reconciler finds the payload GID in `tellActive`/`tellWaiting` by matching infohash from the metadata file/attempt row.
2. Read `.torrent` from expected `dir` path; if absent (stale suppression or `mem`), follow `mem` policy §2.4 or engine fallback §2.2.
3. Verify parse + infohash. Only then write encrypted cache row and journal `metadata.resolved{source, sha256, infohash}`.
4. **Only after** cache write commits: transition to `Scanned` (call scanner checkpoint) then request release.
5. If cache write or verification fails: **do not release**; set `Parked{metadata_cache_failed}`; journal `metadata.cache_failed{reason}`; offer gated “Continue without cache” override.

Exit: ordering test with synthetic failure injection proves no unpause before cache commit (DP‑73‑10); DP‑73‑01/03/05/11/12.

**R4 — Release through the Gate.**

Behaviour: scanner checkpoint (`getFiles` on paused payload download; if Scanner feature absent, stub returns `pass` and journals `scan.skipped{reason=F24_forward}`). Release = `Gate.TryAction(unpause)`; on allow → `unpause`, journal `released{gate=allowed, position=deferred_T3}`; on deny → stay paused with refusal reason as hold reason and journal `gate.decision{allowed=false}`. Never claim position restore.

Exit: Gate refusal test green (cooldown / daily cap); DP‑73‑16.

**R5 — Timeout, Parked, retry.**

Behaviour: persisted deadline fires → `Parked{no_metadata_source}`; journal `metadata.timeout{elapsed_s, peer_count_at_timeout, deadline_source=resolver}`; Retry button re‑enters `Accepted` with a fresh deadline **through the Gate** (cooldown applies). No Error state, no auto‑delete.

Exit: DP‑73‑09; restart‑during‑wait preserves deadline (DP‑73‑11 variant).

### Supporting phases (R6–R9)

**R6 — Error mapping for magnet paths.**
Implement: code **2** (owned here per D‑73‑02; surface code → `Parked{no_metadata_source}`, never Error), 12 (duplicate infohash → name existing `reaadm_id`), 13/14 (file exists / rename failed → `NeedsAttention`), 25/26 (corrupt torrent → `Rejected{corrupt_torrent}`), 27 (invalid magnet → `Rejected{invalid_magnet}`), 28 (option rejected → `NeedsAttention{option_rejected}`). Forward 9/15–19 to existing 0.72 casebook entries (no duplication). Unknown → `NeedsAttention{unmapped_code}`.
Exit: all mappings unit‑tested; DP‑73‑06/08.

**R7 — Cache eviction, repair, cleanliness.**
90‑day eviction journaled (`metadata.evicted{infohash, age_days}`); `source=engine_saved_fallback` repairs the cache and journals `metadata.cache_repaired`; `mem` forced‑disk cleanup uses the existing T0.69 metadata‑file component (no new deletion code).
Exit: eviction and repair tests green; DP‑73‑12/15.

**R8 — UI and shell wiring.**
Resolver card on the torrent row: state, source, sample age, evidence (infohash short form, dir path, deadline), buttons Retry / Continue without cache (gated) / Open folder. Timeline rows for every resolver event. All displayed strings pass through `MagnetRedactor`.
Exit: DP‑73‑01/02/16 visual checks.

**R9 — Evidence, soak, report.**
Run full DeskPet matrix, 100‑magnet soak, redaction byte scan; assemble §9 tree; post §10 report.

---

## 4. Core / Shell / UI change list

| Layer | File | Change |
|---|---|---|
| Core | `Resolver/MagnetResolverState.cs`, `MagnetResolver.cs`, `MagnetAddComposer.cs` | New |
| Core | `Resolver/MetadataCacheStore.cs`, `MetadataCacheVerifier.cs`, `ResolverTimeoutTimer.cs`, `MagnetRedactor.cs` | New |
| Core | `Identity/TorrentIdentityMap.cs` | Extend with `role` and `gid_history` |
| Core | `Journal/JournalEvent.cs` kinds | Add `metadata.resolved`, `metadata.timeout`, `metadata.cache_failed`, `metadata.cache_repaired`, `metadata.evicted`, `metadata.file_cleaned`, `released`, `gate.decision`, `position.restore_deferred`, `scan.skipped`, `resolver.capability`, `resolver.task` |
| Core | `Casebook/Aria2ErrorCodeCasebook.cs` | Own code 2 per D‑73‑02; add magnet‑specific evidence fields for 12/13/14/25/26/27/28; no duplicate forward entries |
| Core | `Observer/TorrentObserver.cs` | Consume `followedBy`; expose payload‑GID link; no new polling loop |
| Shell | `ViewModels/ResolverCardViewModel.cs`, `Views/ResolverCard.xaml` | New card + three buttons |
| Shell | `TimelineViewModel` | Render new kinds; mask magnet URIs |
| Tests | `Gannet.Core.Tests/Resolver/*`, `Integration/Resolver/*` | New |

---

## 5. Unit tests (full name list)

```
ResolverState
  Resolver_StartsAccepted_OnMagnetAdd
  Resolver_TransitionsAcceptedToResolving
  Resolver_TransitionsResolvingToCached_OnVerifiedBytes
  Resolver_TransitionsCachedToReleased_OnlyAfterGateAllow
  Resolver_TransitionsToParked_OnDeadlineNotError
  Resolver_RejectsInvalidMagnet_WithoutStartingTimer
  Resolver_RestoresDeadline_AfterRestart

AddComposer
  AddComposer_SetsPauseMetadataTrue
  AddComposer_SetsBtSaveMetadataTrue_WhenCachingRequired
  AddComposer_SetsBtStopTimeoutExplicitly
  AddComposer_WritesSeedRatioExplicitly_NeverImplicitOne
  AddComposer_PinsDirAtAddTime
  AddComposer_HonorsFollowTorrentMem_WhenCacheExistsAndVerifies
  AddComposer_ForcesDiskForMem_WhenNoCache_AndJournalsDeviation
  AddComposer_NeverSetsRemoveControlFile
  AddComposer_RejectsUnknownOption

Detection
  Detector_UsesFollowedBy_ToLinkPayloadGid
  Detector_FindsPayloadGidByInfohash_WhenEventMissed
  Detector_DoesNotEmitTwoTorrents_ForOneReaadmId
  Detector_ToleratesMissingFollowedBy
  Detector_HandlesEngineRestart_MidResolution

Cache
  Cache_CopiesBeforeUnpause_OrderingEnforced
  Cache_VerifiesParseAndInfohash
  Cache_RejectsMismatchedInfohash
  Cache_HandlesStaleTorrentInDir_DoesNotTrustPreexistingFile
  Cache_EncryptsAtRest_DpapiRoundTrip
  Cache_FailureBlocksRelease_AndSetsParked
  Cache_OverrideContinuesWithoutCache_OnlyViaGate
  Cache_RepairsFromEngineSavedFallback
  Cache_EvictsAfter90Days_WithJournalEvent
  Cache_EvictionNeverDeletesPayload

Release
  Release_RequiresGateAllow
  Release_RefusedByCooldown_StaysPaused
  Release_RefusedByDailyCap_StaysPaused
  Release_JournalsPositionDeferred_NotRestored
  Release_ScannerStubJournalsSkippedWhenF24Absent

Timeout
  Timeout_FiresAtPersistedDeadline
  Timeout_MapsSurfaceCode2ToParked
  Timeout_PeerCountCapturedAtTimeout
  Timeout_RetryRespectsGateCooldown

Errors
  Error2_SurfaceCodeMapsToParked_NotError
  Error12_DuplicateInfohash_NamesExistingReaadmId
  Error13_FileExists_NeedsAttention
  Error14_RenameFailed_NeedsAttention
  Error25_26_CorruptTorrent_Rejected
  Error27_InvalidMagnet_Rejected
  Error28_OptionRejected_NeedsAttention
  Error9_15_16_17_18_19_ForwardedToCasebook
  ErrorUnknown_FallsToNeedsAttention

Redaction
  Redactor_StoresInfohashOnly_NotRawMagnet
  Redactor_ReducesTrToSchemeHostPort
  Redactor_EvidenceAndExportByteScanFindsNoPasskey
```

---

## 6. DeskPet live verification matrix (DP‑73‑01 … DP‑73‑18)

Each ID: DeskPet performs the action; you record screenshot, redacted journal slice, and one‑line pass/fail under `docs/evidence/TASK-0.73/deskpet/DP-73-xx/{action.md, expected.md, observed.md, screenshots/}`.

### Type A — Functional acceptance

**DP‑73‑01 — Resolve → cache → checkpoint → release**
DeskPet: paste a small public magnet; open resolver card; wait for release.
Expected: card state sequence `Accepted → Resolving → Cached → Scanned → Released`; Journal order `torrent.added` → `metadata.resolved` → `scan.skipped|scan.finding` → `released`; `metadata.resolved` timestamp strictly earlier than `released`; cache row exists with `verified=true`; payload starts downloading.

**DP‑73‑02 — Cache‑before‑unpause ordering visible to the user**
DeskPet: same as DP‑73‑01, but open Timeline and the cache folder side‑by‑side; screenshot both at the moment of release.
Expected: Timeline shows `metadata.resolved` above `released`; cache file exists at that moment; no `settings.applied`/`library.*` event precedes `metadata.resolved`.

**DP‑73‑03 — Metadata GID → payload GID remap, one Timeline stream**
DeskPet: add magnet; watch Live panel during resolution.
Expected: one row for the torrent throughout; no second row appears; Journal has `gid_history{role=metadata}` then `{role=payload}` on same `reaadm_id`; Timeline has no gap and no duplicate `started`.

**DP‑73‑04 — `pause-metadata` checkpoint sees paths before bytes**
DeskPet: add a multi‑file magnet; before release, open the scanner stub card.
Expected: `getFiles` path list captured while paused; Journal `scan.skipped{reason=F24_forward}` or `scan.finding` occurs before `released`; no payload bytes on disk at that moment (folder size check).

### Type B — Boundary conditions

**DP‑73‑05 — Stale `.torrent` in `dir` does not suppress cache**
DeskPet: place a dummy file named `<infohash>.torrent` in the download directory **before** adding the magnet; add and resolve.
Expected: resolver still produces a `verified` cache row (or, if the stale file cannot be trusted, `metadata.cache_failed` + Parked — never a silent “resolved with no cache”); Journal records pre‑existing file detection. **A cache row missing and release happening is a blocker failure.**

**DP‑73‑06 — Duplicate infohash names the existing torrent**
DeskPet: add the same magnet twice.
Expected: second add maps to `duplicate_infohash`; card names existing `reaadm_id`; no second Timeline stream; no second cache row.

**DP‑73‑07 — Invalid magnet is user error, no retry**
DeskPet: submit a magnet without `xt=urn:btih:`.
Expected: `Rejected{invalid_magnet}`; no timer started; no Retry button; Journal `error(code=27)` mapped once.

**DP‑73‑08 — Corrupt `.torrent` at add** (closes R‑72‑02 subset)
DeskPet: truncate a `.torrent` and add it.
Expected: `Rejected{corrupt_torrent}`; card evidence has `parse_offset` or `markers`; no crash; no partial cache row.

### Type C — Fault injection and recovery

**DP‑73‑09 — Dead infohash → Parked, not Error** (closes R‑72‑02 subset + R‑72‑03)
DeskPet: paste a syntactically valid magnet with a dead infohash; wait past the resolver deadline.
Expected: state `Parked`, hold reason `no_metadata_source`; **no** `error` state; Retry available; Journal `metadata.timeout{elapsed_s, deadline_source=resolver}` then `parked`. Surface code 2 (if emitted) mapped to Parked, not Error.

**DP‑73‑10 — Cache write failure blocks unpause (fail‑safe)** (closes R‑72‑02 subset)
DeskPet: make the cache store read‑only; add a magnet that resolves; observe card; then press “Continue without cache” and confirm the gated override.
Expected: first state `Parked{metadata_cache_failed}`, download still paused, payload size 0; Journal `gate.decision` for the override; after override, release proceeds and journals `metadata.cache_failed_user_override`.

**DP‑73‑11 — Engine restart: Gannet cache source, no DHT re‑query**
DeskPet: resolve a magnet; confirm cache; kill engine (not Gannet); restart and restore session.
Expected: `metadata.resolved{source=reaadm_cache}`; no DHT fetch for that infohash in log‑tap window; same `reaadm_id`; Timeline continuous.

**DP‑73‑12 — Delete Gannet cache → engine fallback repairs it**
DeskPet: resolve; delete `metadata_cache` row via debug action; restart engine with `bt-load-saved-metadata=true`.
Expected: `source=engine_saved_fallback`, then `metadata.cache_repaired`; no DHT fetch; cache row restored with `verified=true`.

### Type D — Performance / budget

**DP‑73‑13 — 100‑magnet 30‑min soak, panel closed** (closes R‑72‑01)
DeskPet: add 100 magnets (mix resolvable and dead); close resolver panel; run 30 min.
Expected: resolver contributes **zero** `getPeers`/bitfield calls; RPC < 200 KB/s; CPU < 4 %; every resolvable magnet has a verified cache row; every dead one is Parked with a deadline (none stuck in `Resolving`); journal ≤ 10 ev/s.

### Type E — Security and regression guards

**DP‑73‑14 — Redaction byte scan, including magnet `tr` passkey**
DeskPet: add a magnet whose `tr=` includes `?passkey=SECRET`; resolve; export redacted journal from Settings; open in DeskPet viewer.
Expected: byte scan finds zero occurrences of `SECRET`, `passkey`, `?`, `&tr=`; only infohash and `scheme://host:port` remain; screenshots stored with magnet field masked.

**DP‑73‑15 — `follow-torrent=mem` policy honored and metadata file cleaned** (records D‑73‑01)
DeskPet: set mode `mem`; resolve a magnet with no pre‑existing cache; check download directory.
Expected: cache row exists and verifies; Journal shows `metadata.file_cleaned{reason=user_mode_mem}`; no `.torrent` left in `dir`; second add of same magnet honors `mem` with `source=reaadm_cache`.

**DP‑73‑16 — Retry respects Gate cooldown**
DeskPet: Park a dead magnet (DP‑73‑09); press Retry twice within 60 s.
Expected: first Retry allowed (`gate.decision{allowed=true}`); second refused with cooldown reason shown on card; no engine call made; Journal `gate.decision{allowed=false, reason=cooldown}`.

### Type F — DeepSeek collaboration

**DP‑73‑17 — Pre‑run test design review**
DeskPet: open DeepSeek chat; send DP‑73‑10 and expected Journal sequence; ask: “Which single assertion fails if the cache write were moved after `unpause`?” Capture the reply.
Expected: DeepSeek names a concrete failing assertion; record whether it was already present or added as a negative case. If it cannot name one, add the assertion before running.

**DP‑73‑18 — Post‑run log gap and failure classification**
DeskPet: open chat; paste redacted DP‑73‑11 journal slice; ask which expected event is missing and what its absence implies. Then trigger DP‑73‑09 and ask DeepSeek to classify timeout as resolver ordering, path‑option side effect (T2), engine‑version limitation, or cache‑store fault.
Expected: every answer cross‑checked against the manual before action; disagreements journaled `deepseek.review{claim, manual_check, decision}`; no “fix” applied for a symptom that is actually a version gate or a T2 restart.

---

## 7. DeepSeek collaboration protocol

- **Before a DeskPet run:** send the test script + expected journal sequence; ask for the one assertion that fails if behavior is wrong; if none, add a negative case.
- **After a run:** send a redacted slice (infohash short form, no `tr`, no passkey); ask which expected event is missing and what its absence implies; verify against the manual.
- **On failure:** classify first (resolver ordering / T2 path side effect / engine version / cache store), then open a fix sub‑task.
- **Access:** read‑only. No writes to journal, cache, overrides, engine. Never send raw magnet URIs, `tr` queries, or peer IPs.
- **Record:** transcript path under `docs/evidence/TASK-0.73/deepseek/` and a `deepseek.review` journal event per exchange.

---

## 8. Evidence paths

```
docs/specs/TASK-0.73-SPEC.md
docs/evidence/TASK-0.73/
  RESULTS.md
  build/                     ← 0/0 log, getVersion/getFeatures, capability probe
  unit-tests/                ← trx + console log, counts
  integration/               ← ordering injection, restart, cache repair logs
  deskpet/DP-73-01/ … DP-73-18/   ← action.md, expected.md, observed.md, screenshots, journal slice
  journal-samples/           ← export + byte-scan proof (no passkey)
  cache/                     ← encryption-at-rest proof, eviction log
  soak/                      ← 100-magnet chart + counters
  deepseek/                  ← transcripts + decisions
MASTER-INDEX.md              ← add TASK 0.72 and TASK 0.73 rows
ROADMAP.md / CHANGELOG.md
```

Evidence rule unchanged: missing `observed.md` means the test did not run.

---

## 9. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.73/RESULTS.md`:

```markdown
# TASK 0.73 — Smart Magnet Resolver (F3) — Completion Report

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2: getVersion=…, getFeatures=…, bt-stop-timeout default=…

## Tests
- Unit: passed/total (new pins: N)
- Integration: passed/total
- DeskPet live: passed/total — IDs DP-73-01 … DP-73-18
- Soak: 100 magnets / 30 min — CPU …%, RPC … KB/s, stuck-in-Resolving count
- Redaction byte scan: pass/fail (files scanned)

## Scope delivered
- [ ] Resolver state machine + persisted deadlines
- [ ] Add composer (pause-metadata, bt-save-metadata, explicit bt-stop-timeout, explicit seed options, mem policy)
- [ ] State-based resolution detection + GID remap
- [ ] Cache copy-before-release + verify + DPAPI at rest
- [ ] Engine-native fallback + cache repair
- [ ] Gate-routed release/retry + deferred position journal
- [ ] Parked/timeout + error mapping (2,12,13,14,25,26,27,28)
- [ ] Resolver card + Timeline + redaction
- [ ] Evidence + master index (0.72 and 0.73 rows) + ROADMAP/CHANGELOG

## Decisions and deviations
- D-73-01 follow-torrent=mem policy (§2.4): shipped — evidence DP-73-15
- D-73-02 code 2 ownership taken from 0.72 placeholder — closes R-72-03
- D-73-03 R-72-01 / R-72-02 folded in — DP-73-13, DP-73-08/09/10
- any others

## Residual risks and forward references
- R-73-01 … owner: F5 (queue position), F6 (bitfields), F24 (scanner rules) …
- Closed: R-72-01; R-72-02; R-72-03

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.73/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.73/RESULTS.md

## Handshake
TASK 0.73 COMPLETE — awaiting user acceptance.
Next requested task: none assigned; do not start a new task number until user confirms.
Loop continues: regression + soak + evidence polish only.
```

Machine‑readable block:

```json
{
  "task": "0.73",
  "status": "complete",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 18}},
  "soak": {"magnets": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0, "stuck_resolving": 0},
  "closed_risks": ["R-72-01", "R-72-02", "R-72-03"],
  "decisions": ["D-73-01 follow-torrent=mem default shipped", "D-73-02 code-2 owned by resolver"],
  "evidence": "docs/evidence/TASK-0.73/RESULTS.md",
  "handshake": "awaiting_user_acceptance"
}
```

**Handshake rule:** after posting, keep running regressions/soak/evidence polish; do **not** start a new task number until the user confirms. If the user says stop, stop.

---

## 10. Definition of done

- [ ] P‑73‑01…05 green, capability pinned in evidence
- [ ] Unit suite green, 0 warnings / 0 errors, all §5 names present
- [ ] DP‑73‑01…18 green with `observed.md` + screenshots
- [ ] DP‑73‑15 records D‑73‑01 shipped `mem` behavior
- [ ] Ordering proof: no release without a committed verified cache (DP‑73‑10)
- [ ] 100‑magnet soak within budget; zero bitfield/`getPeers` from resolver (closes R‑72‑01)
- [ ] Fault subset DP‑73‑08/09/10 green (closes R‑72‑02)
- [ ] Code‑2 mapping exercised and journaled as Parked (closes R‑72‑03)
- [ ] Redaction byte scan: no passkey/`tr`/raw magnet in journal, export, or screenshots
- [ ] 90‑day eviction journaled; cache repair path exercised (DP‑73‑12)
- [ ] MASTER‑INDEX has 0.72 and 0.73 rows; ROADMAP/CHANGELOG updated
- [ ] RESULTS.md + JSON handshake posted

---

**Execute end‑to‑end. Post the report back with `observed.md` evidence for every DP‑73‑xx. Do not start a new task number until the user confirms acceptance.**
