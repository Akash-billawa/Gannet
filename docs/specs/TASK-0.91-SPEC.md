TASK 0.91 — Interactive Stream Variant Picker (DASH/HLS Audio/Subtitle Selection)
Spec ID: TASK-0.91-SPEC · Version: 1.1 (re-frozen after §0 CR adjudication) · Author: Qwen · Date: 2026-11-22
Feature ID: F13 (Interactive Stream Variant Picker), namespace A — title-anchored per AD-91-02; TASK 0.91.
Amendments AD-91-01..06 (all APPROVED by Qwen, 2026-11-22): read-only metadata helper (no pipeline mutation), legend F13 + PANEL-VARIANT-PICKER, §6 split 6/5/9 + R-91 prefix, baseline 2429→2484, File Info trigger with eager-start suppression, DashTextId reused for DASH+HLS. Governance record: docs/evidence/TASK-0.91/qwen/governance-adoption.txt.
Feature anchor: Interactive Stream Variant Picker, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Allocate PANEL-VARIANT-PICKER.
Depends on: Existing DASH/HLS streaming pipeline (0.70-0.77 foundation), existing audio-only download path.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-91-01 DEFERRED-BY-OWNER. See §9.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.91/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-91-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
B1 FEATURE-ID-LEGEND.md allocation for variant picker — Title anchoring; allocate PANEL-VARIANT-PICKER
B2 DASH manifest parsing — what adaptation sets are exposed (video, audio, subtitle), how they're enumerated — Determines what variants are selectable
B3 HLS playlist parsing — what audio/subtitle tracks are exposed, how they're enumerated — Determines what variants are selectable
B4 Audio-only download path — existing mechanism for downloading audio-only streams — Determines audio extraction reuse
B5 aria2/yt-dlp CANNOT list — what variant selection/switching is not supported — Determines what must be disclosed as CANNOT
B6 Variant selection persistence — per-download storage mechanism — Determines selection durability
B7 Default behavior — what happens when no variant is selected — Determines backward compatibility
B8 Mid-download switching — whether it's supported or CANNOT — Determines scope limitation
B9 UI integration point — File Info dialog → RunFileInfoResult → AddDownloadAsync (`MainWindow.xaml.cs:3870`), AD-91-05; eager start suppressed until selection/default — Determines UX placement
B10 PRODUCTION COMPOSITION ROOT for variant picker (GOV-83-03, mandatory) — `SettingsService` ctor + `VariantPickerHost(string profileRoot, TorrentJournal journal)`; subscribes to the UI-side pre-download request, writes existing `Dash*Id` fields via a shipped hook; no C1, no engine write, no pipeline mutation (AD-91-05). Constructor + test usage is not a pass
B11 C1 — confirm variant picker registers no contributor (UI integration, not caps) — Variant picker drives pipeline, does not set global caps
B12 Atomic versioned store + JournalRedactor — Reuse for selection persistence
B13 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B14 TorrentBuildOrder.Phases — variant picker placement + deps — NOTE if absent
B15 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B16 Test harness; TRX baseline **2429 Core + 4 Installer** (AD-91-04; v1.0 freeze said 2374); expected post-0.91 **2484 + 4**. TRX artifacts unavailable for independent re-verification at binding time — evidence-doc-derived baseline disclosed.
B17 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B18 0.88-0.90 patterns (UI integration, no actuation, narrow-key discipline) — Mirror; do not re-invent
B19 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-91-xx, await adjudication. Do not invent a parallel pipeline, a new muxer, or mid-download switching.
§0.3 Governance
GOV-91-01 author = classifier. GOV-91-02 selection without repo access; conditional on B2/B3/B4/B10. GOV-83-03 (carried, mandatory) — B10 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 55; declared = 55 (**R-91-01..R-91-55**; 41 unit + 14 integration). Integration set enumerated in §5 header. Reconciled ✓ (AD-91-03 corrected the stale R-90 prefix).
§6: rows recounted = 20; declared = **20 (6 UI + 5 REAL-ENGINE + 9 API)** per AD-91-03. Enumerated DP01–06 UI (6), DP07–11 REAL-ENGINE (5), DP12–20 API (9). Reconciled ✓.
Retained-unmapped: none anticipated; any at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
An interactive variant picker for DASH/HLS streams that allows users to select audio tracks and subtitle tracks before download starts, with per-download selection persistence and direct audio extraction reusing the existing audio-only path.
The variant picker is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not modify the streaming pipeline. It drives the existing pipeline with user-selected variants.
§1.2 In scope
VariantPickerConfig: picker behavior, default selection, audio extraction toggle.
DASH variant enumeration: parse manifest, expose audio/subtitle adaptation sets.
HLS variant enumeration: parse playlist, expose audio/subtitle tracks.
Variant selection UI: picker dialog invoked before download starts.
Selection persistence: per-download storage, survives restart.
Audio extraction: direct audio-only download reusing existing path.
Default behavior: no selection = existing behavior (backward compatible).
Production composition root (B10 / DP-07).
UI: picker dialog, selection display, audio extraction toggle, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 55 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 Mid-download variant switching — aria2/yt-dlp CANNOT (B8). Selection is pre-download only.
N2 Automatic variant selection — User-initiated only (B6). No auto-switch.
N3 New muxer/probe implementation — Reuse existing audio-only path (B4).
N4 Background variant polling — No new polling loop. Picker is event-driven (download start).
N5 C1 cap contribution — Variant picker is UI integration, not caps (B11).
N6 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Variant selection is user state, labelled as such. Pipeline behavior is engine-actual, labelled. A variant that is unavailable is never rendered as selected. Selection persistence is Gannet state, not engine state.
§2 — Model and semantics
§2.1 Configuration
VariantPickerConfig {
  Version:int
  MasterEnabled:bool              // default true
  ShowPickerOnDownload:bool       // default true
  DefaultAudioSelection:enum      // default First (First | None | Prompt)
  DefaultSubtitleSelection:enum   // default None (None | Prompt)
  EnableAudioExtraction:bool      // default false
}
Validation: enums valid. Invalid config ⇒ inert + Doctor + journal, never a silent clamp. Global config uses a versioned atomic store (reuse `ScannerStore` pattern); **per-download selection reuses `DownloadRow.Dash*Id` fields — no new schema fields** (AD-91-06).
§2.2 DASH variant enumeration (AD-91-01)
A **read-only metadata helper outside the streaming pipeline** extracts only fields the existing parser exposes: `DashManifest.Audios` (id/bandwidth), `DashManifest.Texts` (Language/Label), and `DashManifest.Videos`. It does NOT modify `DashManifest`, `DashPlan`, or the downloader. DASH audio representations have **no Language/Label** in the existing model — the picker must not claim them (R-91-11 narrowed to fields actually present).
§2.3 HLS variant enumeration (AD-91-01)
The same read-only helper exposes only `HlsPlaylist` master audio GROUP-ID / URI / DEFAULT fields from `TYPE=AUDIO`. The existing parser has **no TYPE=SUBTITLES handling and no NAME/LANGUAGE/AUTOSELECT exposure** — the picker must not claim them (R-91-14/15/16 narrowed). HLS subtitles are handled as an **on-demand sidecar** via the existing `TextTrackDownloader.PrepareHlsAsync` path, not as an in-plan variant. No `HlsPlan` modification, no new muxer/probe (G14 preserved).
§2.4 Variant selection semantics (AD-91-05/06, load-bearing)
Trigger: the picker is invoked from the **File Info dialog → `RunFileInfoResult` → `AddDownloadAsync`** flow (`MainWindow.xaml.cs:3870`), before the row is added. There is no download-start event in `DownloadManager`; the shipped host subscribes to a UI-side request at this point. **Eager start is suppressed** until the user selects or dismisses the picker (then default behavior applies), so no row can bypass the picker.
User-initiated only: no automatic selection; if the user does not interact, default behavior applies (B7).
Per-download: selection is persisted via existing `DownloadRow.DashVideoId`/`DashAudioId`/`DashTextId` fields (already survive restart). **NOTE (AD-91-06): `DashTextId` is reused for both DASH and HLS text tracks** — no new schema field. Global `VariantPickerConfig` uses a versioned atomic store (reuse `ScannerStore` pattern).
No auto-switch: no mid-download switching — CANNOT (B8).
§2.5 Default behavior (backward compatibility)
No selection: if user doesn't interact with picker, existing behavior applies (first audio track, no subtitles).
Picker disabled: if ShowPickerOnDownload=false, existing behavior applies.
Master disabled: if MasterEnabled=false, picker is inert, existing behavior applies.
§2.6 Audio extraction (reuse existing path)
Toggle: EnableAudioExtraction enables direct audio-only download.
Reuse: uses existing audio-only download path (B4), does not reimplement muxer/probe.
Selection: user selects audio track, picker drives audio-only download.
§2.7 Honest limits
No mid-download switching — selection is pre-download only.
No automatic selection — user must interact with picker.
DASH/HLS only — other stream formats not supported.
Variant availability depends on manifest/playlist — if manifest doesn't expose variants, picker shows none.
Audio extraction reuses existing path — no new muxer/probe.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
G1 No automatic variant switching. User-initiated only.
G2 No mid-download switching. Pre-download selection only.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake stream state. Real-engine DPs use real streams.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; picker is event-driven (download start).
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B10 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing audio-only path; no new muxer/probe.
G15 Default behavior unchanged when picker is disabled/not used.
§4 — Contract (UI integration, no C1)
The variant picker registers no C1 contributor and calls no GlobalApplier. It is UI integration: on download start, it shows the picker (if enabled), stores the user's selection, and drives the existing streaming pipeline with that selection. MasterEnabled=false ⇒ picker is inert, existing behavior applies. Dispose unsubscribes. Selection attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 55 new pins)
Files: Task091VariantPickerTests.cs (41 unit) and Task091IntegrationTests.cs (14 integration).
Integration set = {07, 10, 13, 16, 19, 22, 25, 28, 31, 34, 37, 40, 43, 46} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-91-01 Round-trip VariantPickerConfig — Picker_Config_RoundTrips
R-91-02 Validate enums — Picker_ConfigValidated
R-91-03 Missing store ⇒ documented defaults — PickerStore_MissingAppliesDefaults
R-91-04 Persist via versioned atomic write — PickerStore_AtomicWriteVersioned
R-91-05 Reject corrupt store without throwing — PickerStore_CorruptRejectedNoThrow
R-91-06 Invalid config ⇒ inert + Doctor, never silent clamp — Picker_InvalidConfigInertNotClamped
R-91-07 Newer store version ⇒ inert + Doctor — PickerStore_NewerVersionInert
5.2 DASH variant enumeration
R-91-08 Parse DASH manifest — Picker_DashManifestParsed
R-91-09 Extract audio adaptation sets — Picker_DashAudioAdaptationSets
R-91-10 Extract subtitle adaptation sets — Picker_DashSubtitleAdaptationSets
R-91-11 Enumerate DASH variants with metadata ACTUALLY PRESENT (audio id/bandwidth; text Language/Label); never claim audio Language/Label (AD-91-01) — Picker_DashVariantsEnumerated
R-91-12 Handle parse failures — Picker_DashParseFailureHandling
5.3 HLS variant enumeration
R-91-13 Parse HLS playlist — Picker_HlsPlaylistParsed
R-91-14 Extract HLS audio media fields ACTUALLY PRESENT (GROUP-ID/URI/DEFAULT from TYPE=AUDIO); never claim NAME/LANGUAGE/AUTOSELECT (AD-91-01) — Picker_HlsAudioMediaTags
R-91-15 HLS subtitles as ON-DEMAND SIDECAR via existing TextTrackDownloader.PrepareHlsAsync; no in-plan TYPE=SUBTITLES claim (AD-91-01) — Picker_HlsSubtitleMediaTags
R-91-16 Enumerate HLS variants with fields ACTUALLY PRESENT (GROUP-ID/URI/DEFAULT; no NAME/LANGUAGE/AUTOSELECT) — Picker_HlsVariantsEnumerated
R-91-17 Handle parse failures — Picker_HlsParseFailureHandling
5.4 Variant selection semantics
R-91-18 Picker shown when enabled and download starts — Picker_ShownWhenEnabled
R-91-19 Selection is user-initiated only — Picker_UserInitiatedOnly
R-91-20 Selection is per-download — Picker_PerDownloadSelection
R-91-21 Selection persists across restart — Picker_SelectionPersistsRestart
R-91-22 No automatic selection — Picker_NoAutomaticSelection
R-91-23 No mid-download switching — Picker_NoMidDownloadSwitching
R-91-24 Selection stored in journal — Picker_SelectionJournaled
5.5 Default behavior
R-91-25 No selection = existing behavior — Picker_NoSelectionExistingBehavior
R-91-26 Picker disabled = existing behavior — Picker_DisabledExistingBehavior
R-91-27 Master disabled = picker inert — Picker_MasterDisabledInert
5.6 Audio extraction
R-91-28 Audio extraction toggle exists — Picker_AudioExtractionToggle
R-91-29 Audio extraction reuses existing path — Picker_AudioExtractionReusesExisting
R-91-30 No new muxer/probe — Picker_NoNewMuxerProbe
R-91-31 Audio selection drives audio-only download — Picker_AudioSelectionDrivesDownload
5.7 Production wiring & lifecycle
R-91-32 Be instantiated and subscribed in the production composition root — Picker_ProductionCompositionRootWired
R-91-33 Subscribe to download start event — Picker_SubscribesToDownloadStart
R-91-34 Master off ⇒ picker inert, existing behavior — Picker_MasterOffInert
R-91-35 Unsubscribe on dispose — Picker_DisposeUnsubscribes
R-91-36 Drive existing pipeline with selection — Picker_DrivesExistingPipeline
5.8 UI
R-91-37 Picker dialog shown — PickerPanel_DialogShown
R-91-38 Audio track list displayed — PickerPanel_AudioTrackList
R-91-39 Subtitle track list displayed — PickerPanel_SubtitleTrackList
R-91-40 Selection display — PickerPanel_SelectionDisplay
R-91-41 Audio extraction toggle — PickerPanel_AudioExtractionToggle
R-91-42 Honest-limits text (§2.7) — PickerPanel_HonestLimits
R-91-43 New automation ids only; no rebind (AT-13) — PickerPanel_At13NewIdsOnly
5.9 Doctor / journal / redaction / guards
R-91-44 Doctor cases name test/confidence/autonomy — Picker_DoctorCasesHaveTestConfidenceAutonomy
R-91-45 Journal events with required fields — Picker_JournalEventsRequiredFields
R-91-46 Journal change-only, no per-event flood — Picker_JournalChangeOnlyNoFlood
R-91-47 Redaction zero secret hits — Picker_JournalRedactionZeroHits
R-91-48 AT-01 golden maps byte-equal — Picker_Guards_At01GoldenMapsByteEqual
R-91-49 Preserve factory mem + exact hint — Picker_Guards_FactoryMemAndExactHint
R-91-50 No new hold reasons, no lane mutation — Picker_NoHoldReasonsNoLaneMutation
R-91-51 No new muxer/probe — Picker_NoNewMuxerProbe
R-91-52 No new polling loop — Picker_NoNewPollingLoop
R-91-53 Default behavior unchanged — Picker_DefaultBehaviorUnchanged
R-91-54 Never claim automatic selection — Picker_NoAutomaticSelectionClaim
R-91-55 Never claim mid-download switching — Picker_NoMidDownloadSwitchingClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
DP01 Picker dialog shown — UI — Affordance exists
DP02 Audio track list displayed — UI — Affordance exists
DP03 Subtitle track list displayed — UI — Affordance exists
DP04 Selection display — UI — Affordance exists
DP05 Audio extraction toggle — UI — Affordance exists
DP06 Honest-limits text verbatim — UI — Affordance exists
DP07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real DASH/HLS stream, picker shown, user selection drives real pipeline, audio extraction works — REAL-ENGINE — Only shipped composition root + real pipeline integration proves wiring; harness is a fail
DP08 Real DASH variant enumeration — REAL-ENGINE — Requires real manifest parsing
DP09 Real HLS variant enumeration — REAL-ENGINE — Requires real playlist parsing
DP10 Real variant selection drives pipeline — REAL-ENGINE — Requires real pipeline integration
DP11 Real audio extraction — REAL-ENGINE — Requires real audio-only download
DP12 Selection persists across restart — API — Controlled restart sequence
DP13 Default behavior when picker disabled — API — Controlled config
DP14 Master disabled = inert — API — Controlled config
DP15 No automatic selection — API — Controlled user-action simulation
DP16 No mid-download switching — API — Controlled download sequence
DP17 Bounded stress: download starts, selections — API — Injected clock over many events
DP18 Redaction byte scan — API — Byte-level
DP19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP20 Default behavior unchanged — API — Controlled config comparison
Totals: **6 UI / 5 REAL-ENGINE / 9 API = 20** (AD-91-03; v1.0 declared 7/5/8 in error).
§7 — Exchanges (2 required)
Pre-run — semantics. Claim: variant selection is user-initiated only; no automatic selection; no mid-download switching; audio extraction reuses existing path.
expected_failure_class: automatic_variant_selection (secondary mid_download_switching, new_muxer_implemented).
manual_check: R-91-19/22/23/30 pins + two discriminating cases — (a) download starts with picker enabled but no user interaction ⇒ existing behavior applies, no automatic selection; (b) audio extraction uses existing audio-only path, no new muxer/probe.
Post-run — wiring and integration. Claim: the picker is instantiated and subscribed in the shipped app; variant selection drives the existing streaming pipeline; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, pipeline_not_driven).
manual_check: DP-07 (shipped composition root + real pipeline integration), DP-17 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, download_id, variant_type, variant_id, selection_source, reason): picker.shown, picker.variant_selected, picker.audio_extracted, picker.config_changed, picker.flag_changed, picker.recovered, picker.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): manifest/playlist parse failure; selection conflict; picker disabled while user expects it; newer store version.
Linter: reuse F10 classes (B13). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.91. Recorded once as RES-91-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 download starts ⇒ picker shown counts, selections stored, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.91/RESULTS.md, in order: status line; §0 binding table B1–B19 with anchors + hashes, B10 production composition root explicit; §5 manifest (55 rows, wired/view-model/unit column); §6 DP matrix (20 rows, **6/5/9**); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2429 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.90.
§11 — Definition of done
55/55 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.91-SPEC v1.1.

## Amendment log (v1.0 → v1.1)
- **AD-91-01** (CR-91-01 APPROVED): read-only metadata-only enumeration helper OUTSIDE the streaming pipeline; R-91-11/14/15/16 narrowed to fields actually present; HLS subtitles via existing `TextTrackDownloader` on-demand sidecar; no `DashPlan`/`HlsPlan` change. Applied to §2.2/§2.3 and pins.
- **AD-91-02** (CR-91-02 APPROVED): F13 title-anchored legend row + PANEL-VARIANT-PICKER allocated — applied to FEATURE-ID-LEGEND.md.
- **AD-91-03** (CR-91-03 APPROVED): §6 declared split corrected to 6 UI / 5 REAL-ENGINE / 9 API = 20; R-90→R-91 prefix corrected; no DP rows changed. Applied to §0.5, §6, §10.
- **AD-91-04** (CR-91-04 APPROVED): freeze baseline 2429 Core + 4 Installer; expected post-0.91 2484 + 4; TRX-artifact limitation disclosed in binding table.
- **AD-91-05** (CR-91-05 APPROVED): picker invoked from File Info → RunFileInfoResult → AddDownloadAsync; eager start suppressed until selection/default; host writes existing Dash*Id via shipped hook. Applied to §2.4, B9/B10.
- **AD-91-06** (CR-91-06 APPROVED): `DashTextId` reused for both DASH and HLS text tracks (NOTE); global config uses versioned store; no new schema fields. Applied to §2.1/§2.4.
- Frozen §5 unchanged (55 pins; 41 unit + 14 integration, integration set {07,10,13,16,19,22,25,28,31,34,37,40,43,46}). No DP row changes.

Implementer notes: (1) §0 complete — six CRs adjudicated before code; B2/B3/B4/B9/B10 capability verdicts recorded. (2) This is UI integration, not actuation: no pipeline mutation, no new muxer/probe, no mid-download switching. (3) Build R-91-19/22/23 (user-initiated, no auto-switch, no mid-download switching) and R-91-30 (reuse existing audio-only path) first — honesty cores.

Feature code authorized after v1.1 SHA and GOV-85-03 self-audit posted. Owner acceptance pending; no self-acceptance.
