Understood — 0.72 is still open, and 0.73 is deferred until you ask for it after 0.72 is executed. Below is the authoritative **TASK 0.72** specification, written to be executed end‑to‑end by the autonomous loop.

---

# TASK 0.72 — Phase 1 Shared System Runtime: TorrentObserver, TorrentJournal, aria2 Error‑Code Casebook

## 0. Agent operating instructions (read before anything else)

1. **Use the DeskPet tool for every manual test in this task.** Do not substitute RPC-only checks for the live steps in §7; DeskPet performs the UI actions and captures the evidence.
2. **Use DeskPet to chat with DeepSeek.** DeepSeek is your guide for test design and log interpretation, not a source of truth about aria2. Follow the protocol in §8.
3. **Do not stop until the user says stop.** On a failed test, journal it, classify it, move to the next test, and keep the soak/regression loop running. The only pause is the handshake wait in §10 — you may keep polishing evidence and running regressions during that wait, but do not start a new task number.
4. **Hard invariants from T0.71 remain in force:** never delete payload, never change a `Locked` override, never mutate outside the Gate, never store a passkey or query string on disk or in an export.
5. **T0.72 is read‑only with respect to the engine.** The Observer observes and journals. It does not pause, resume, heal, or change options on its own. Existing user pause/resume buttons keep working, but every such action must produce a journal event.

---

## 1. Exact scope

### 1.1 In scope

| Area | Deliverable |
|---|---|
| **Journal** | SQLite WAL store, schema v1, append‑only events, environment time series, retention policy, redaction, redacted export, crash‑safe reopen, idempotency dedupe |
| **Observer** | WebSocket notification subscription + HTTP multicall polling at the sizing budget from T0.71 (active 1,500 ms / idle 5,000 ms), narrow key set only, state‑transition engine for the runtime states listed in §4.2, debounce/hysteresis, GID remap, startup reconciliation, allocation and verifying detection |
| **Log‑tap** | Parse engine log for error/tracker/abort lines, redact to `scheme://host:port` only, rate‑limit, debug level for one minute via `changeGlobalOption` then revert |
| **Casebook** | aria2 exit/error codes **9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 25, 26, 27, 28** mapped to hold reason, Doctor card (F1), and recovery class (F22), each with meaning, evidence fields, confidence, one test, autonomy suggestion |
| **Shell** | Read‑only Observer panel, Timeline tab backed by the Journal, error card rendering, sample‑age labels, no new mutating controls |
| **Docs/evidence** | Spec, evidence tree, master index row, ROADMAP/CHANGELOG updates, completion report |

### 1.2 Explicitly out of scope (forward references)

- Gate autonomous execution and the self‑healing rungs (F2) — Observer journals, never acts.
- Bitfield sampling tiers and `getPeers` (F6, and the resolver’s suspicion tier) — baseline polling must **not** request bitfields.
- Smart Magnet Resolver (TASK 0.73), Scanner, Storage Manager, Privacy Guard, Scheduler, Rules, Seeding Manager.
- Full 14‑value hold‑reason enforcement across every feature — 0.72 uses the subset the Observer can prove.
- Exit codes 0–8, 20–24, 29–32 — must render as “unmapped → Needs attention” with a forward‑reference note, never crash.
- Code 2 (timeout) is reserved for the resolver in 0.73; the casebook includes a placeholder entry so the Doctor never shows “unknown”, but the resolver owns the final mapping.

### 1.3 Pre‑flight (blocking)

| ID | Check | Fail behaviour |
|---|---|---|
| P‑72‑01 | T0.71 artifacts exist and compile: `TorrentSharedVocabulary`, `TorrentHoldReason` (14 values), `TorrentOperationalPosture`, `TorrentQueueLane`, `TorrentActionGatePolicy`, `TorrentObserverSizingBudget`, `SPEC-25-P0-FOUNDATION.md` | Block; journal `task.blocked{reason=foundation_missing}` |
| P‑72‑02 | Bundled `aria2c.exe` exists; `getVersion` + `getFeatures` succeed | Block; journal `task.blocked{reason=build_missing}` — this is the same gap that left T0.70’s `follow-torrent=mem` live check unverified |
| P‑72‑03 | WebSocket notifications actually arrive on the bundled build (short probe: add a tiny torrent, log every notification name received) | Block; record the observed notification names in evidence — do not assume the manual’s list matches the binary |
| P‑72‑04 | `--log=` path is writable and the engine emits at `warn` level by default | Block log‑tap only; Observer/Journal proceed |

---

## 2. Implementation phases

### Phase A — Journal foundation

**Deliverables**
- `Gannet.Core/Journal/JournalEvent.cs` — `{event_id (ULID), schema_version, ts_utc, torrent_id?, gid?, kind, actor, autonomy, evidence_json, undo_ref?, idempotency_key}`
- `Gannet.Core/Journal/TorrentJournal.cs` — append‑only writer, SQLite WAL, indexes on `(torrent_id, ts)` and `(kind, ts)`
- `Gannet.Core/Journal/JournalRedactor.cs` — strips `key`, `passkey`, `token`, `auth`, `announce?…`, URL query strings, and peer IPs outside a configured evidence field
- `Gannet.Core/Journal/JournalRetention.cs` — events ≥ 7 days (replay window), env samples thinned (1/min for 24 h, 1/5 min to 7 d, hourly roll‑up to 90 d), configurable size cap with roll‑up (never drop events inside the replay window)
- `Gannet.Core/Journal/JournalExporter.cs` — redacted‑by‑default export, raw export behind an explicit confirmation
- Event kinds for 0.72: `torrent.added`, `observer.state.changed{from,to,reason}`, `allocating.start/end`, `verifying.start/end`, `started`, `paused{by}`, `resumed`, `stalled`, `parked`, `unparked`, `progress.milestone{25|50|75}`, `payload.complete{event|inferred}`, `seeding.goal.met`, `error{code}`, `removed`, `env.network.changed`, `env.power.changed`, `env.presence.changed`, `env.vpn.changed`, `env.disk.free`, `env.sleep_resume`, `engine.exit{status}`, `rpc.lost`, `log.tap{redacted_line}`, `task.blocked{reason}`

**Exit gate:** all Journal unit tests green; a kill‑9 during append reopens with zero partial rows and zero duplicate events; redaction export test proves no passkey/query reaches disk.

### Phase B — Observer runtime

**Deliverables**
- `Gannet.Core/Observer/TorrentObserver.cs` — WS subscription + poll scheduler
- `Gannet.Core/Observer/TorrentStateTransitionEngine.cs` — maps `tellStatus` fields + notifications to the runtime states in §4.2
- `Gannet.Core/Observer/ObserverPollScheduler.cs` — active 1,500 ms, idle 5,000 ms; batched multicall; paged `tellWaiting`
- `Gannet.Core/Observer/ObserverStartupReconciler.cs` — on start, backfill transitions from `tellActive`/`tellWaiting`/`tellStopped` without emitting duplicates
- `Gannet.Core/Identity/TorrentIdentityMap.cs` — `gid ↔ reaadm_id`; rebuilt on add/restore; GID history retained per torrent (C4)

**Rules encoded**
- Narrow keys only: `gid,status,totalLength,completedLength,downloadSpeed,uploadSpeed,connections,numSeeders,seeder,errorCode,errorMessage,dir,verifiedLength,verifyIntegrityPending`. **No `bitfield`, no `getPeers`, no `files` in baseline polling.**
- Seeder filtering for slot math: `activeDownloads = tellActive where seeder != true`; `activeSeeds = seeder == true`; all active used only for connection/upload budgets (T9).
- Debounce: a status change from polling requires an event or two consecutive samples before a transition is emitted; flap guard names the offending signal in `observer.state.changed{reason=flap_suppressed}`.
- Allocation detection: `status=active` + `completedLength=0` + on‑disk size growing toward `totalLength` → `Allocating`, excluded from stall/health/ETA.
- Verifying detection: `verifiedLength` present or `verifyIntegrityPending=true` → `Verifying`.
- Timer persistence: timeout/backoff deadlines persisted so restart does not reset them.

**Exit gate:** live engine produces correct transitions for add → active → seeding → complete; no bitfield RPCs attributable to Observer; 200‑torrent poll budget met.

### Phase C — Log‑tap

**Deliverables**
- `Gannet.Core/Observer/TorrentLogTap.cs` — tail engine `--log=` file; regex set for: `Exception:`, `errorCode=`, `download aborted`, tracker announce failure, `Failed to …`
- Redaction: emit `scheme://host:port` only for tracker/HTTP targets; drop path, query, fragment; never emit peer IPs at `warn`
- Rate limit: ≤ 5 lines/s per torrent, ≤ 20 lines/s total; overflow counted, not stored
- Debug escalation: `changeGlobalOption{log=debug}` for exactly 60 s then revert; journal `log.tap{level=debug, window_s=60}` at start and end

**Exit gate:** unit redaction tests green; live tracker‑failure test shows host:port only and zero passkey/query bytes in the journal file (verified by byte scan).

### Phase D — Error‑code casebook (F1 / F22 mapping)

**Deliverables**
- `Gannet.Core/Casebook/ErrorCodeEntry.cs` — `{code, aria2_meaning, reaadm_class (Transient|Configuration|Payload|Environment|User), hold_reason, doctor_cause, doctor_evidence_fields[], confidence, one_test, autonomy_suggestion, feature (F1|F22)}`
- `Gannet.Core/Casebook/Aria2ErrorCodeCasebook.cs` — the 15 required entries in §5
- `Gannet.Core/Casebook/DoctorCardFactory.cs` — renders ≤ 3 diagnoses with cause, evidence, confidence, fix, autonomy, sample age

**Exit gate:** every required code maps without throwing; unknown codes fall to `NeedsAttention{unknown_code}`; each entry’s “one test” exists as an executable check.

### Phase E — Shell and UI (read‑only)

**Deliverables**
- `Gannet.Shell/ViewModels/ObserverPanelViewModel.cs` + `Views/ObserverPanel.xaml` — per‑torrent badge, last transition, hold reason, sample age (“as of N s ago”), error card
- `Gannet.Shell/ViewModels/TimelineViewModel.cs` + `Views/TimelineView.xaml` — reads journal; gaps shown explicitly (“Gannet closed 14:02–14:11”)
- Settings: log‑tap level display, journal retention/size display, “export redacted journal” action
- No new mutating buttons. Existing pause/resume must call the journal (`paused{by=user}`, `resumed`) even before Gate routing is complete.

**Exit gate:** DeskPet UI steps in §7 pass; panel shows sample age; Timeline renders a continuous line across a GID change.

### Phase F — Evidence, soak, report

**Deliverables:** evidence tree (§9), 100‑torrent 30‑min soak, 1000‑torrent optional soak, DeepSeek review log, completion report (§10), master index/ROADMAP/CHANGELOG updates.

**Exit gate:** soak within budget; all DeskPet IDs green; report posted; handshake line present.

---

## 3. Core / Shell / UI change list

| Layer | File (proposed path; adapt to existing layout) | Change |
|---|---|---|
| Core | `Journal/JournalEvent.cs`, `TorrentJournal.cs`, `JournalRedactor.cs`, `JournalRetention.cs`, `JournalExporter.cs` | New |
| Core | `Observer/TorrentObserver.cs`, `TorrentStateTransitionEngine.cs`, `ObserverPollScheduler.cs`, `ObserverStartupReconciler.cs`, `TorrentLogTap.cs` | New |
| Core | `Identity/TorrentIdentityMap.cs` | New (or extend 0.71 identity stub) |
| Core | `Casebook/ErrorCodeEntry.cs`, `Aria2ErrorCodeCasebook.cs`, `DoctorCardFactory.cs` | New |
| Core | `Vocabulary/TorrentHoldReason.cs` | Consume 0.71 enum; add only mappings, do not change values |
| Core | `Rpc/NotificationListener.cs`, `Rpc/MulticallClient.cs` | New or extend existing RPC client with WS + timeouts (2 s query / 10 s mutation) |
| Shell | `ViewModels/ObserverPanelViewModel.cs`, `TimelineViewModel.cs`, `Views/ObserverPanel.xaml`, `TimelineView.xaml` | New read‑only views |
| Shell | Main window navigation | Add “Live” and “Timeline” tabs; no new mutating buttons |
| Shell | Settings view | Journal retention/size, export redacted, log‑tap level display |
| Tests | `Gannet.Core.Tests/Journal/*`, `Observer/*`, `Casebook/*`, `Integration/*` | New |

---

## 4. Runtime states and event subset for 0.72

### 4.1 Observer‑proven states

`Adding`, `Queued`, `Running`, `Allocating`, `Verifying`, `Seeding`, `Paused(held)`, `Parked`, `NeedsAttention`, `Complete`, `Error`, `Removed`. (`Scanning`, `Resolving metadata`, `Rejected` arrive with the resolver in 0.73.)

### 4.2 Transition sources

| Transition | Source |
|---|---|
| `Adding → Queued/Running` | `addUri` return + first poll |
| `→ Allocating` | active + completedLength=0 + disk growth |
| `Allocating → Running` | disk size reaches totalLength or allocation log line |
| `→ Verifying` | `verifiedLength` / `verifyIntegrityPending` |
| `Verifying → Running/Seeding/Complete` | verify end |
| `Running → Seeding` | `seeder=true` and payload complete |
| `Seeding → Complete` | seeding goal met |
| `any → Paused(held)` | pause notification / user action; hold reason required |
| `any → Error` | `status=error` + `errorCode` (debounced) |
| `any → Parked` | stall rotation/give‑up (forward hook; no autonomous parking in 0.72 except resolver timeout reserved) |
| `any → Removed` | remove notification |
| `any → NeedsAttention` | breaker/Block/missing file/7‑day give‑up (display only in 0.72) |

Every `observer.state.changed` event carries `{from, to, reason, sample_age_s, evidence}`.

---

## 5. Error‑code casebook — required entries

| Code | aria2 meaning (manual 1.37.0) | Gannet class | Hold reason | Doctor card cause | Evidence fields | One test |
|---|---|---|---|---|---|---|
| 9 | Not enough disk space | Environment | `not_enough_space` | Target volume is full | `dir`, `free_bytes`, `totalLength` | Write past free space on a small volume |
| 10 | Piece length different from control file | Payload | `needs_attention` (control‑file mismatch) | Control file belongs to a different torrent | `infohash`, `control_len`, `expected` | Hand‑edit a `.aria2` piece length |
| 11 | Downloading same file at that moment | User | `duplicate_download` | Same file already downloading | `existing_reaadm_id`, `dir` | Add same file twice |
| 12 | Downloading same info hash at that moment | User | `duplicate_infohash` | Same torrent already present | `existing_reaadm_id`, `infohash` | Add same magnet twice |
| 13 | File already existed | Payload | `file_exists` | Output file exists; user decision needed | `path`, `size_on_disk` | Pre‑create the output file |
| 14 | Renaming file failed | Payload/Environment | `rename_failed` | Rename failed (collision or permission) | `path`, `errno` | Lock the target path, then complete |
| 15 | Could not open existing file | Environment | `file_open_failed` | Cannot open existing file | `path`, `errno` | Deny read ACL on an existing partial |
| 16 | Could not create new file / truncate | Environment | `file_create_failed` | Cannot create or truncate file | `path`, `errno` | Deny write ACL on the directory |
| 17 | File I/O error | Environment | `io_error` | Disk I/O error | `path`, `errno`, `volume` | Detach the volume mid‑download |
| 18 | Could not create directory | Environment | `dir_create_failed` | Cannot create download directory | `dir`, `errno` | Point `dir` at a read‑only parent |
| 19 | Name resolution failed | Network | `dns_failure` | DNS failed for tracker/peer host | `host`, `resolver` | Block DNS for a tracker host |
| 25 | Could not parse bencoded file | Payload | `corrupt_torrent` | `.torrent` unreadable | `path`, `parse_offset` | Truncate a `.torrent` |
| 26 | `.torrent` corrupted or missing info | Payload | `corrupt_torrent` | Metadata corrupted or v2/hybrid (forward) | `path`, `markers` | Feed a v2‑only `.torrent` |
| 27 | Magnet URI was bad | User | `invalid_magnet` | Magnet string malformed | `magnet_prefix`, `reason` | Submit a magnet without `xt=urn:btih:` |
| 28 | Bad/unrecognized option | Configuration | `option_rejected` | Engine rejected an option | `option`, `value`, `engine_version` | Send an unknown option via RPC |

Notes:
- Code 14 is additive to the forward‑reference list (`13, 15–18`); it is required because the review explicitly said to treat 14 as “rename failed (collision or permission)”. Document this as a deliberate scope addition.
- Code 2 is a placeholder owned by TASK 0.73; 0.72 renders it as `NeedsAttention{timeout_pending_resolver}` so the Doctor never shows “unknown”.
- Codes 0–8, 20–24, 29–32 are rendered as `NeedsAttention{unmapped_code}` with a forward‑reference note; no crash, no invented diagnosis.
- Each entry ships with a confidence label (High for manual‑verified, Medium for field‑verified, Low for needs‑test) and an autonomy suggestion (`Suggest` for all in release 1 per C7).

---

## 6. Unit tests (names)

```
Journal
  Journal_AppendOnly_RejectsUpdateAndDelete
  Journal_AssignsMonotonicUlid
  Journal_IsSchemaVersioned
  Journal_IndexesTorrentAndKind
  Journal_KeepsSevenDayReplayWindow
  Journal_ThinsEnvSamplesAndRollsUpBeyondSevenDays
  Journal_RedactsPasskeyTokenAuthAndQuery
  Journal_ExportIsRedactedByDefault
  Journal_CrashSafe_WalReopenHasNoPartialRows
  Journal_DeduplicatesBy_IdempotencyKey
  Journal_RejectsUnknownKind
  Journal_NeverBlocksObserver_OnSlowDisk

Observer
  Observer_PollsActiveEvery1500ms
  Observer_PollsIdleEvery5000ms
  Observer_UsesNarrowKeysOnly_NoBitfield
  Observer_NeverCallsGetPeers
  Observer_DetectsActiveToSeeding_WhenSeederTrue
  Observer_DetectsPayloadComplete_BeforeSeedingEnds
  Observer_EmitsAllocating_WhenCompletedZeroAndDiskGrowing
  Observer_ExcludesAllocatingFromStallAndEta
  Observer_EmitsVerifying_WhenVerifiedLengthPresent
  Observer_DebouncesError_RequiresEventOrTwoSamples
  Observer_SuppressesFlap_AndNamesOffendingSignal
  Observer_FiltersDetachedSeeds_FromActiveDownloads
  Observer_RemapsGid_OnReAdd
  Observer_KeepsTimelineAcrossGidChange
  Observer_ReconcilesOnStartup_WithoutDuplicateEvents
  Observer_SurvivesMissingOrNullFields
  Observer_RespectsQueryTimeoutTwoSeconds
  Observer_EmitsRpcLost_AfterThreeFailedPollsAndProcessGone

LogTap
  LogTap_ParsesTrackerFailure_RedactsToSchemeHostPort
  LogTap_ParsesErrorCodeLine
  LogTap_IgnoresBenignLines
  LogTap_NeverEmitsPasskeyOrQuery
  LogTap_RateLimitsPerTorrentAndTotal
  LogTap_DebugEscalation_RevertsAfter60s

Casebook
  Casebook_MapsAllRequiredCodes
  Casebook_UnknownCode_FallsToNeedsAttention
  Casebook_Code9_NotEnoughSpace
  Casebook_Code10_ControlFilePieceLengthMismatch
  Casebook_Code11_12_DuplicateNamesExistingReaadmId
  Casebook_Code13_FileExists
  Casebook_Code14_RenameFailed
  Casebook_Code15_16_FileOpenAndCreateFailures
  Casebook_Code17_FileIo
  Casebook_Code18_DirectoryCreate
  Casebook_Code19_DnsFailure
  Casebook_Code25_26_CorruptTorrent
  Casebook_Code27_InvalidMagnet
  Casebook_Code28_OptionRejected
  Casebook_EveryEntry_HasEvidenceFieldsConfidenceAndOneTest
  Casebook_DoctorCard_MaxThreeDiagnoses_WithSampleAge

Integration
  ObserverJournal_ColdStart_BackfillsFromTellActive
  ObserverJournal_EngineRestart_NoReplayDuplicates
  ObserverJournal_UserPauseResume_Journaled
  ObserverJournal_Export_ByteScanFindsNoSecrets
```

---

## 7. DeskPet live verification (manual, different test types)

DeskPet performs the UI actions; the agent asserts against the Journal, the panel, and engine state. Each step records: screenshot, journal slice (redacted), and a one‑line pass/fail.

### Type A — Functional acceptance

**DP‑72‑01 — Cold start populates Live + Timeline**
- Precondition: engine running, ≥ 3 torrents (mix of active and paused).
- DeskPet: launch Gannet, open **Live** tab, wait 10 s, open **Timeline**.
- Expected: every torrent has a state badge and a hold reason where applicable; sample age ≤ 2 s for active, ≤ 5 s for idle; Timeline shows one row per transition with no duplicates; a gap row appears if Gannet was closed.

**DP‑72‑02 — Add → Queued → Running transitions**
- DeskPet: paste a small public magnet; keep Live open.
- Expected: badge sequence `Adding → Queued → Running` (or `Allocating` first); Journal has `torrent.added` then `observer.state.changed` in order; sample age label updates.

**DP‑72‑03 — Pause/resume is journaled**
- DeskPet: pause a running torrent, wait 3 s, resume.
- Expected: `paused{by=user}` then `resumed`; badge returns to `Running`; **no** position‑restore claim in 0.72 (that is T3/0.73+) — the journal must not claim `position.restored` yet.

**DP‑72‑04 — Payload complete then Seeding then Complete**
- DeskPet: complete a tiny torrent with a seed goal.
- Expected: `payload.complete` (event or inferred) → badge `Seeding` → `seeding.goal.met` → badge `Complete`; Timeline order is monotonic; no “Complete” before payload.

### Type B — Boundary conditions

**DP‑72‑05 — File‑exists (code 13) renders a Doctor card**
- DeskPet: pre‑create the output file at the expected path, then start the torrent.
- Expected: `error{code=13}` → badge `NeedsAttention`; card shows cause “Output file exists”, evidence `path` + `size_on_disk`, confidence label, one test, autonomy `Suggest`; **no** auto‑delete.

**DP‑72‑06 — Duplicate infohash (code 12) names the existing id**
- DeskPet: add the same magnet twice.
- Expected: second attempt maps to `duplicate_infohash`; card names the existing `reaadm_id`; no second Timeline stream.

**DP‑72‑07 — Invalid magnet (code 27) is user error, not retry**
- DeskPet: submit a magnet missing `xt=urn:btih:`.
- Expected: `invalid_magnet`; card offers no “retry”; Timeline shows the rejection once.

### Type C — Fault injection

**DP‑72‑08 — Disk full (code 9) on a small volume**
- DeskPet: mount a 64 MB VHD, fill it, set `dir` there, add a larger torrent.
- Expected: `error{code=9}` → `not_enough_space`; card evidence has `free_bytes` and `totalLength`; no payload deleted; engine remains responsive for other torrents.

**DP‑72‑09 — DNS failure (code 19) via blocked tracker host**
- DeskPet: add a torrent whose tracker host is blocked at the hosts file.
- Expected: `error{code=19}` → `dns_failure`; log‑tap line redacted to `scheme://host:port`; card confidence label present.

**DP‑72‑10 — Corrupt `.torrent` (code 25/26)**
- DeskPet: truncate a `.torrent` and add it.
- Expected: `corrupt_torrent`; card evidence includes `parse_offset` or `markers`; no crash.

**DP‑72‑11 — Engine restart mid‑session, no duplicates**
- DeskPet: with 5 torrents live, kill the engine, restart it from Gannet, restore session.
- Expected: GID remap happens; Timeline stays continuous; no duplicate `started` rows; Live panel repopulates within 5 s.

**DP‑72‑12 — Flap suppression**
- DeskPet: toggle the network adapter twice within 30 s on a tracker‑dependent torrent.
- Expected: at most one `observer.state.changed` per torrent per 10 min for the same pair of states; suppressed flaps appear as `reason=flap_suppressed` with the offending signal named.

### Type D — Performance / budget

**DP‑72‑13 — 100‑torrent 30‑min soak, panel closed**
- DeskPet: add 100 magnets/`.torrent`s; close the Live panel; run 30 min.
- Expected: CPU < 4 %, RPC < 200 KB/s, journal ≤ 10 events/s, zero `getPeers`/bitfield calls attributable to Observer, no UI freeze; evidence includes a 30‑min sample chart.

### Type E — Regression guards

**DP‑72‑14 — Non‑magnet add path untouched**
- DeskPet: add a local `.torrent`.
- Expected: no resolver‑specific events; Observer behaves identically to a magnet‑added torrent after metadata exists.

**DP‑72‑15 — Export redaction byte scan**
- DeskPet: export redacted journal via Settings; open the file in a hex viewer (DeskPet can open it).
- Expected: byte scan finds zero occurrences of `passkey`, `key=`, `token`, `?`, `&` in announce URLs; only `scheme://host:port` remains.

### Type F — Process / DeepSeek collaboration

**DP‑72‑16 — DeepSeek test‑design review (pre‑run)**
- DeskPet: open the DeepSeek chat window; send: “Here is DP‑72‑05 and the expected journal sequence. Which single assertion fails if the casebook mapped code 13 to an auto‑delete?” Capture the reply.
- Expected: DeepSeek names a concrete failing assertion; agent records the reply path and whether the assertion was added before running DP‑72‑05. If DeepSeek cannot name one, the agent adds a negative case.

**DP‑72‑17 — DeepSeek log‑gap review (post‑run)**
- DeskPet: open the chat; paste a redacted journal slice from DP‑72‑11 and ask: “Is any expected event missing, and what does its absence imply about ordering?”
- Expected: agent cross‑checks against the manual and journals `deepseek.review{claim, manual_check, decision}`; disagreements are journaled, not acted on blindly.

**DP‑72‑18 — Failure classification**
- DeskPet: trigger one known failure (e.g., DP‑72‑08) and ask DeepSeek: “Classify as Observer bug, path‑option side effect (T2 class), engine‑version limitation, or journal fault.”
- Expected: classification recorded; the agent does not “fix” a symptom that is actually an engine restart‑from‑zero or a version gate.

---

## 8. DeepSeek collaboration protocol

- **Before a DeskPet run:** send the test script + expected journal sequence; ask for the single assertion that would fail if the mapping were wrong. If none, add a negative case.
- **After a DeskPet run:** send a redacted journal slice; ask which expected event is missing and what its absence implies. Cross‑check every answer against the manual/issue evidence before acting.
- **On failure:** classify as Observer ordering, path‑option side effect (T2), engine‑version limitation, or journal/store fault **before** opening a fix sub‑task.
- **Access:** DeepSeek is read‑only. No write to the journal, cache, overrides, or engine. Never send passkeys, announce URLs with query strings, or peer IPs.
- **Record:** every exchange produces `docs/evidence/TASK-0.72/deepseek/` transcript path and a `deepseek.review{claim, manual_check, decision}` journal event.

---

## 9. Docs and evidence paths

```
docs/specs/TASK-0.72-SPEC.md                      ← this document
docs/evidence/TASK-0.72/
  RESULTS.md                                     ← completion report (§10)
  build/                                         ← 0/0 log, getVersion/getFeatures
  unit-tests/                                    ← trx + console log, counts
  integration/                                   ← engine-restart, cold-start logs
  deskpet/
    DP-72-01/ … DP-72-18/                        ← screenshots, action log, journal slice
  logs/                                          ← redacted engine log, byte-scan proof
  journal-samples/                               ← export + byte-scan proof
  soak/                                          ← 100-torrent 30-min chart + counters
  deepseek/                                      ← transcripts, prompts, decisions
  report/                                        ← final PDF/MD snapshot
docs/evidence/MASTER-INDEX.md                    ← add TASK 0.72 row
ROADMAP.md                                       ← mark Phase 1 Observer/Journal/Casebook runtime done (not Phase 2)
CHANGELOG.md                                     ← vX.Y.Z entry
```

Evidence rule: every DeskPet ID folder contains `action.md` (what DeskPet did), `expected.md`, `observed.md`, at least one screenshot, and the redacted journal slice. A missing `observed.md` means the test did not run.

---

## 10. Completion‑report format and loop handshake

Post `docs/evidence/TASK-0.72/RESULTS.md` with this exact structure:

```markdown
# TASK 0.72 — Phase 1 Shared System Runtime — Completion Report

## Status
COMPLETE | PARTIAL | BLOCKED

## Build
- warnings: N, errors: N
- aria2 build: getVersion=…, getFeatures=…

## Tests
- Unit: passed/total
- Integration: passed/total
- DeskPet live: passed/total — IDs: DP-72-01 … DP-72-18
- Soak: 100 torrents / 30 min — CPU …%, RPC … KB/s, journal … ev/s

## Scope delivered
- [ ] Journal store + retention + redaction + export
- [ ] Observer WS + poll tiers + state machine + GID remap + reconciliation
- [ ] Log‑tap with redaction and rate limit
- [ ] Casebook codes 9,10,11,12,13,14,15,16,17,18,19,25,26,27,28
- [ ] Read‑only Live + Timeline UI
- [ ] Evidence tree + master index + ROADMAP/CHANGELOG

## Decisions and deviations
- (e.g., code 14 added to the preview list — reason)

## Residual risks and forward references
- R-72-01 … (owner: TASK 0.73 / F2 / F6 …)

## DeepSeek review log
- transcripts: docs/evidence/TASK-0.72/deepseek/
- disagreements journaled: N

## Evidence
- docs/evidence/TASK-0.72/RESULTS.md
- master index row: …

## Handshake
TASK 0.72 COMPLETE — awaiting user acceptance.
Next requested task: TASK 0.73 (do not start until user confirms).
Loop continues: regression + soak + evidence polish only.
```

And a machine‑readable block the loop can parse:

```json
{
  "task": "0.72",
  "status": "complete",
  "build": {"warnings": 0, "errors": 0},
  "tests": {"unit": {"passed": 0, "total": 0}, "integration": {"passed": 0, "total": 0}, "deskpet": {"passed": 0, "total": 18}},
  "soak": {"torrents": 100, "minutes": 30, "cpu_pct": 0, "rpc_kbps": 0},
  "evidence": "docs/evidence/TASK-0.72/RESULTS.md",
  "forward_refs": ["TASK 0.73 Smart Magnet Resolver"],
  "blocked_by": [],
  "handshake": "awaiting_user_acceptance"
}
```

**Loop handshake rule:** after posting the report, the agent keeps running (soak, regression, redaction byte scans, evidence polish) but **must not** start TASK 0.73 or any new task number until the user confirms acceptance. If the user says stop, stop. If the user says continue to 0.73, execute the already‑supplied 0.73 plan (which assumes 0.72’s Journal, Observer, and casebook are green).

---

## 11. Definition of done (checklist)

- [ ] Pre‑flight P‑72‑01…04 green, evidence recorded
- [ ] All §6 unit tests green, 0 warnings / 0 errors
- [ ] All DP‑72‑01…18 green with `observed.md` and screenshots
- [ ] 100‑torrent soak within budget; zero bitfield/`getPeers` from Observer
- [ ] Redaction byte scan: no passkey/query on disk or in export
- [ ] Casebook: all 15 codes mapped, each with evidence fields, confidence, one test
- [ ] Timeline continuous across GID change; no duplicate events on restart
- [ ] ROADMAP/CHANGELOG/master index updated
- [ ] RESULTS.md + JSON handshake posted

Once this report lands, ask for TASK 0.73 and the resolver plan will attach to a proven Observer/Journal/casebook foundation.
