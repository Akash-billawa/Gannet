TASK 0.93 — Live Stream DVR Recorder (Foundation Slice)
Spec ID: TASK-0.93-SPEC · Version: 1.2 (re-frozen after AD-93-04 §6 arithmetic correction) · Author: Qwen · Date: 2026-11-23
Amendment AD-93-04 (APPROVED by Qwen, 2026-11-23, CR-93-04): declared §6 tier split corrected from 6 UI / 5 REAL-ENGINE / 9 API to **6 UI / 6 REAL-ENGINE / 8 API = 20** to match the enumerated DP rows (DP 07–12 are six REAL-ENGINE, DP 13–20 are eight API). No DP row added, removed, or re-tiered — all six REAL-ENGINE DPs remain load-bearing. §0.5, §6 footer, §10, §11 updated.
Feature ID: F15 (Live Stream DVR Recorder), namespace A — title-anchored per AD-93-01; TASK 0.93.
Amendments AD-93-01..03 (all APPROVED by Qwen, 2026-11-22): legend F15 + PANEL-DVR; HLS-only scope (DASH live MPD is a documented CANNOT — `DashManifest.cs:61-64` rejects `type="dynamic"`); one-shot HLS playlist snapshot capture (NOT a rolling DVR — no ENDLIST handling or re-fetch loop exists; adding one would violate G11/G14). Governance record: docs/evidence/TASK-0.93/qwen/governance-adoption.txt.
Feature anchor: F15 = Live Stream DVR Recorder, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-DVR.
Depends on: 0.91 F13 (variant picker), 0.92 F14 (audio extraction), existing HLS/DASH live-stream handling (HlsPlaylist live/variant support, segment download loop, DashManifest live MPD, TextTrackDownloader).
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-93-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.93/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-93-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F15 row, namespace A — CONFIRMED after AD-93-01: F15 row + PANEL-DVR added on disk; title-anchored; F15 free in namespace A before 0.93.
B2 Existing live-stream handling — CORRECTED by AD-93-02/03: `DashManifest.cs:61-64` REJECTS `type="dynamic"` (live DASH CANNOT); `HlsPlaylist.ParseMedia` parses ONE finite snapshot, no ENDLIST handling / no re-fetch loop; `HlsDownloader.RunAsync` downloads that list once. Reused capability = one-shot HLS segment snapshot download only.
B3 No new muxer/probe — output uses existing pipeline remuxing (`DashMuxer.RemuxToMp4` / existing ffmpeg path); reuse AD-91-01/AD-92-02 precedent.
B4 No mid-recording switching — format/track selection is pre-recording only — Determines scope limitation.
B5 Per-recording state — CONFIRMED: journal attribution + existing Dash*Id/variant fields, no new schema field (B5 confirmed without CR).
B6 Bounded recording window — CORRECTED: recording ends on user Stop or when the finite playlist snapshot segment list is exhausted (NOT an ENDLIST/stream-end signal). No rolling buffer, no playlist refresh, no post-close capture.
B7 Observer narrow keys — confirm 0.93 adds no new polling loop, no background bitfield/getPeers — 0.85-0.92 discipline
B8 No automatic capture — user-initiated only — Determines safety semantics
B9 PRODUCTION COMPOSITION ROOT for 0.93 (GOV-83-03, mandatory) — Where the DVR affordance is wired in the shipped app; what drives the recording state. Constructor + test usage is not a pass
B10 C1 — confirm 0.93 registers no contributor (UI integration, not caps) — 0.93 drives existing path, does not set global caps
B11 Atomic versioned store + JournalRedactor — Reuse for config
B12 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B13 TorrentBuildOrder.Phases — 0.93 placement + deps — NOTE if absent
B14 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B15 Test harness; TRX baseline 2609 Core + 4 Installer — Post-0.92 (2609 = 2519 + 49 Task092 methods + 41 pre-existing owner tests)
B16 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B17 0.91/0.92 patterns (read-only helper outside pipeline, reuse existing path, File Info trigger) — Mirror; do not re-invent
B18 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-93-xx, await adjudication. Do not invent a new muxer, a new probe, or a true infinite DVR capability.
§0.3 Governance
GOV-93-01 author = classifier. GOV-93-02 selection without repo access; conditional on B2/B3/B9. GOV-83-03 (carried, mandatory) — B9 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓.
§6: rows recounted = 20; declared = 20 (6 UI + 6 REAL-ENGINE + 8 API — AD-93-04 corrected the prior 6/5/9 typographical error; enumeration DP 01–06 UI, DP 07–12 REAL-ENGINE, DP 13–20 API is authoritative). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A UI affordance to capture ONCE the current HLS live playlist segment snapshot, reusing the existing finite HLS segment download path. Output is the shipped HLS assembly (.ts or remuxed .mp4 via existing pipeline). NOT a rolling DVR and NOT live DASH (AD-93-02/03).
0.93 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, does not reimplement the muxer/probe, and adds NO polling/refresh loop and NO new download path. It drives the existing pipeline with a one-shot "record" intent.
§1.2 In scope
DvrRecorderConfig: master enable, default behavior.
Quick-action UI affordance: Record/Stop button for live streams.
Pre-recording setup: track/variant selection (reusing 0.91 picker) before recording starts.
State persistence: reuse existing fields (no new schema).
Bounded recording window: recording ends when user stops it or the live stream ends.
Production composition root (B9 / DP-07).
UI: Record/Stop button, status display, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 True infinite DVR / rolling DVR buffer — NOT SUPPORTED: one-shot HLS playlist snapshot capture only; no refresh loop (AD-93-03).
N1b Live DASH recording — NOT SUPPORTED: `DashManifest.cs:61-64` rejects `type="dynamic"` (AD-93-02).
N2 Mid-recording switching — Pre-recording selection only (B4).
N3 New muxer/probe — Reuse existing pipeline remuxing (B3).
N4 Automatic capture — User-initiated only (B8).
N5 Background polling — No new polling loop (B7).
N6 C1 cap contribution — 0.93 is UI integration, not caps (B10).
N7 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Recording state is user state, labelled as such. Segment download is engine-actual, labelled. A stream that is not live is never rendered as recordable. 0.93 never claims to record what the existing pipeline cannot handle.
§2 — Model and semantics
§2.1 Configuration
DvrRecorderConfig {
  Version:int
  MasterEnabled:bool              // default true
  DefaultRecordState:enum         // default Off (Off | On)
}
Validation: enums valid. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Recorder semantics (load-bearing, AD-93-02/03 re-scope)
User-initiated only: Record button invokes a ONE-SHOT capture of the current HLS playlist snapshot.
Pre-recording: variant selection must be made before capture starts (reusing 0.91 picker).
No mid-capture switching: once started, format/track cannot be changed.
Bounded window: capture covers the finite segment list in the playlist at invocation; it ends when that list is exhausted or the user stops it. There is NO ENDLIST signal, NO stream-end detection, NO rolling refresh.
§2.3 Integration with existing path
Reuse: drives the existing HlsDownloader finite segment download path ONCE for the snapshot playlist. No new download path.
Output: the shipped HLS assembly (.ts or .mp4 via existing `DashMuxer.RemuxToMp4` path). No new muxer/probe.
State: one-shot intent recorded in journal + existing Dash*Id/variant fields; no persistent "recording" loop flag (none exists in the shipped path).
§2.4 State persistence
Journal attribution + existing Dash*Id/variant fields, no new schema field (B5 confirmed without CR).
§2.5 Honest limits
NO true/rolling DVR: this is a one-shot HLS playlist snapshot capture — no rolling buffer, no playlist refresh/re-fetch loop, no EXT-X-ENDLIST handling in the shipped parser.
Live DASH CANNOT: `DashManifest.cs:61-64` rejects `type="dynamic"`; no new parser path, no bypass.
No new muxer/probe — reuses existing pipeline assembly/remuxing.
Bounded by Gannet run — if Gannet closes, no post-close capture (settled OQ7).
Bounded by the finite segment snapshot — capture ends when that list is exhausted (NOT a stream-end signal).
No mid-capture switching — pre-capture selection only.
No automatic capture — user must explicitly invoke.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
G1 No new muxer/probe. Reuse existing pipeline remuxing.
G2 No mid-recording switching. Pre-recording selection only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake stream state. Real-engine DPs use real live streams.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; recorder is event-driven (user invocation).
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B9 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing finite HLS segment path ONCE; no new download path, no refresh/polling loop (AD-93-02/03).
G15 Default behavior unchanged when recorder is not invoked.
§4 — Contract (UI integration, no C1)
0.93 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on user invocation, it sets the recording state and drives the existing live segment loop. MasterEnabled=false ⇒ recorder is inert, existing behavior applies. Dispose unsubscribes. State attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task093DvrRecorderTests.cs (36 unit) and Task093IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-93-01 Round-trip DvrRecorderConfig — Dvr_Config_RoundTrips
R-93-02 Validate enums — Dvr_ConfigValidated
R-93-03 Missing store ⇒ documented defaults — DvrStore_MissingAppliesDefaults
R-93-04 Persist via versioned atomic write — DvrStore_AtomicWriteVersioned
R-93-05 Reject corrupt store without throwing — DvrStore_CorruptRejectedNoThrow
R-93-06 Invalid config ⇒ inert + Doctor, never silent clamp — Dvr_InvalidConfigInertNotClamped
R-93-07 Newer store version ⇒ inert + Doctor — DvrStore_NewerVersionInert
5.2 Recorder semantics
R-93-08 Record/Stop button exists — Dvr_RecordStopButtonExists
R-93-09 Recording is user-initiated only — Dvr_UserInitiatedOnly
R-93-10 No automatic capture — Dvr_NoAutomaticCapture
R-93-11 Pre-recording variant selection required — Dvr_PreRecordingSelectionRequired
R-93-12 No mid-recording switching — Dvr_NoMidRecordingSwitching
R-93-13 Recording stops when user stops it — Dvr_StopsOnUserStop
R-93-14 Capture ends on finite snapshot exhaustion (NOT an ENDLIST/stream-end signal) — Dvr_StopsOnStreamEnd
5.3 Integration with existing path
R-93-15 Reuse HlsDownloader live segment loop — Dvr_ReusesHlsDownloader
R-93-16 CANNOT assertion: live DASH unsupported (`DashManifest.cs:61-64` rejects type=dynamic); no parser path added, no bypass — Dvr_ReusesDashDownloader
R-93-17 Output remuxed via existing pipeline — Dvr_OutputRemuxedExisting
R-93-18 No new muxer/probe — Dvr_NoNewMuxerProbe
R-93-19 No new download path — Dvr_NoNewDownloadPath
R-93-20 State persisted via existing fields — Dvr_StatePersistedExistingFields
5.4 Production wiring & lifecycle
R-93-21 Be instantiated and subscribed in the production composition root — Dvr_ProductionCompositionRootWired
R-93-22 Subscribe to user invocation event — Dvr_SubscribesToUserInvocation
R-93-23 Master off ⇒ recorder inert, existing behavior — Dvr_MasterOffInert
R-93-24 Unsubscribe on dispose — Dvr_DisposeUnsubscribes
R-93-25 Drive existing pipeline with recording state — Dvr_DrivesExistingPipeline
5.5 UI
R-93-26 Record/Stop button displayed — DvrPanel_RecordStopButton
R-93-27 Status display (Recording / Stopped) — DvrPanel_StatusDisplay
R-93-28 Honest-limits text (§2.5) — DvrPanel_HonestLimits
R-93-29 Master enable/disable toggle — DvrPanel_MasterToggle
R-93-30 Pre-recording variant picker integration — DvrPanel_VariantPickerIntegration
R-93-31 New automation ids only; no rebind (AT-13) — DvrPanel_At13NewIdsOnly
5.6 Doctor / journal / redaction / guards
R-93-32 Doctor cases name test/confidence/autonomy — Dvr_DoctorCasesHaveTestConfidenceAutonomy
R-93-33 Journal events with required fields — Dvr_JournalEventsRequiredFields
R-93-34 Journal change-only, no per-event flood — Dvr_JournalChangeOnlyNoFlood
R-93-35 Redaction zero secret hits — Dvr_JournalRedactionZeroHits
R-93-36 AT-01 golden maps byte-equal — Dvr_Guards_At01GoldenMapsByteEqual
R-93-37 Preserve factory mem + exact hint — Dvr_Guards_FactoryMemAndExactHint
R-93-38 No new hold reasons, no lane mutation — Dvr_NoHoldReasonsNoLaneMutation
R-93-39 No new muxer/probe — Dvr_NoNewMuxerProbe
R-93-40 No new polling loop — Dvr_NoNewPollingLoop
R-93-41 Default behavior unchanged — Dvr_DefaultBehaviorUnchanged
R-93-42 Never claim true infinite DVR — Dvr_NoInfiniteDvrClaim
R-93-43 Never claim mid-recording switching — Dvr_NoMidRecordingSwitchingClaim
R-93-44 Never claim automatic capture — Dvr_NoAutomaticCaptureClaim
R-93-45 Never claim new download path — Dvr_NoNewDownloadPathClaim
R-93-46 Never claim C1 contribution — Dvr_NoC1ContributionClaim
R-93-47 Never claim new schema fields — Dvr_NoNewSchemaFieldsClaim
R-93-48 Never claim bypass of existing pipeline — Dvr_NoPipelineBypassClaim
R-93-49 Never claim recording non-live streams — Dvr_NoNonLiveRecordingClaim
R-93-50 Never claim recording after Gannet closes — Dvr_NoPostCloseRecordingClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Record/Stop button displayed — UI — Affordance exists
DP 02 Status display — UI — Affordance exists
DP 03 Honest-limits text verbatim — UI — Affordance exists
DP 04 Master enable/disable toggle — UI — Affordance exists
DP 05 Pre-recording variant picker integration — UI — Affordance exists
DP 06 Context-menu entry (if applicable) — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real live DASH/HLS stream, recorder invoked, real segment download via existing path, output remuxed — REAL-ENGINE — Only shipped composition root + real pipeline integration proves wiring; harness is a fail
DP 08 HLS-only one-shot snapshot segment download; DASH live is a documented CANNOT (AD-93-02) — REAL-ENGINE — Requires real live HLS snapshot; no parser path added
DP 09 Real live segment download (HLS) — REAL-ENGINE — Requires real live stream
DP 10 Real output remuxing — REAL-ENGINE — Requires real remuxing
DP 11 Recording stops on user Stop — REAL-ENGINE — Requires real user action
DP 12 Capture ends on finite playlist-snapshot exhaustion (NOT ENDLIST/stream-end signal) — REAL-ENGINE — Requires real snapshot exhaustion; no fabricated ENDLIST event
DP 13 State persists across restart — API — Controlled restart sequence
DP 14 Default behavior when recorder not invoked — API — Controlled config
DP 15 Master disabled = inert — API — Controlled config
DP 16 No automatic capture — API — Controlled user-action simulation
DP 17 No mid-recording switching — API — Controlled recording sequence
DP 18 Bounded stress: invocations, recordings — API — Injected clock over many events
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20 (AD-93-04).
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: one-shot HLS snapshot capture is user-initiated only; no automatic capture; no mid-capture switching; no new muxer/probe; no rolling DVR / live DASH claimed (AD-93-02/03).
expected_failure_class: automatic_capture (secondary mid_recording_switching, new_muxer_implemented).
manual_check: R-93-09/10/12/18 pins + two discriminating cases — (a) live stream available but no user invocation ⇒ existing behavior applies, no automatic capture; (b) output is remuxed via existing pipeline, no new muxer/probe.
Post-run — wiring and integration. Claim: the recorder is instantiated and subscribed in the shipped app; recording drives the existing live segment path; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, pipeline_not_driven).
manual_check: DP-07 (shipped composition root + real pipeline integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, download_id, stream_type, action, reason): dvr.recording_started, dvr.recording_stopped, dvr.snapshot_exhausted (AD-93-03; NOT dvr.stream_ended — no ENDLIST/stream-end signal exists), dvr.config_changed, dvr.flag_changed, dvr.recovered, dvr.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): live stream ended unexpectedly; remuxing failed; recorder disabled while user expects it; newer store version.
Linter: reuse F10 classes (B12). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.93. Recorded once as RES-93-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 invocations ⇒ recorder shown counts, recordings stored, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.93/RESULTS.md, in order: status line; §0 binding table B1–B18 with anchors + hashes, B9 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2609 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.92.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B9 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.93-SPEC v1.2.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing live-stream handling exposes — if it lacks true live MPD/playlist support, raise CR-93-01. (2) 0.93 is UI integration, not actuation: the moment any path reimplements the muxer or adds a new download path, it violates G1/G14 — raise a CR. (3) Build R-93-09/10 (user-initiated only, no auto-capture) and R-93-18/39 (reuse existing path, no new muxer/probe) first — they are the honesty cores.
