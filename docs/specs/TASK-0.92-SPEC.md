TASK 0.92 — Direct Audio Track Extraction (Quick-Action Affordance)
Spec ID: TASK-0.92-SPEC · Version: 1.2 (re-frozen after AD-92-05, REAL-ENGINE defect fix) · Author: Qwen · Date: 2026-11-22
Feature ID: F14 (Direct Audio Track Extraction), namespace A — title-anchored per AD-92-01; TASK 0.92.
Amendment AD-92-05 (APPROVED by Qwen 2026-11-22, CR-92-05): REAL-ENGINE DP-10 exposed a PRE-EXISTING shipped defect — the audio-only temp name did not carry the final target extension, so DashMuxer.ExtractAudio never selected libmp3lame (DASH moved M4A bytes to a .mp3 target; HLS failed with ffmpeg exit -22 on a ".mp3.part" output). Minimal fix to the SHIPPED path only: DashDownloader.cs audio-only temp uses the final extension; HlsDownloader.cs converter temp uses a real .mp3 name. No new muxer/probe/API/flag; 0.92 remains UI-only.
Amendments AD-92-01..04 (all APPROVED by Qwen, 2026-11-22): legend F14 + PANEL-AUDIO-EXTRACT; re-scope to UI-only (conversion already shipped via DashMuxer.ExtractAudio + bundled ffmpeg — no new converter/flag); quick-action is a UI shortcut to existing AudioOnly state; DP-11 uses shipped --smoke-*-drm path with an INJECTED_SOURCE locally-served manifest. Governance record: docs/evidence/TASK-0.92/qwen/governance-adoption.txt.
Feature anchor: F14 = Direct Audio Track Extraction, namespace A per docs/engineering/FEATURE-ID-LEGEND.md. Anchor by title. Allocate PANEL-AUDIO-EXTRACT.
Depends on: 0.91 F13 (variant picker), existing DashDownloader.PrepareAsync(audioOnly:...), DashMuxer.ExtractAudio, HlsDownloader audio-only, FileInfoDialog AudioOnly toggle, TextTrackDownloader.
Platform scope: Windows only (upstream R5).
Soak posture: DEFERRED to final integrated validation per AD-82-02. Recorded once as RES-92-01 DEFERRED-BY-OWNER. See §9.
Critical honest framing up front: 0.91 already confirmed that the audio-only download path is shipped. 0.92 is not re-implementing audio extraction. Its substance is: (1) a quick-action UI affordance that invokes the existing path, (2) format selection (.m4a / .mp3), and (3) automatic conversion if the existing path does not already produce the user-selected container. The binding pass will determine which of these is new work vs. already shipped.
§0 — Freeze, binding, governance (MANDATORY FIRST STEP)
§0.1 Freeze
Record in docs/evidence/TASK-0.92/spec-freeze.txt: full 64-hex SHA256, char count, byte count. §5 IDs frozen. Deviations require CR-92-xx raised before code, adjudicated, appended as a dated amendment. Reduce scope by CR, never defer evidence for claimed scope.
§0.2 Binding pass (deliverable §0 of RESULTS.md)
Table: contract → file + line → confirmed shape → full 64-hex SHA256 of that source file.
B1 FEATURE-ID-LEGEND.md F14 row, namespace A — CONFIRMED after AD-92-01: F14 row + PANEL-AUDIO-EXTRACT added on disk. F14 free in both namespaces before 0.92; title-anchored (the F14 keyboard-shortcut label at MainWindow.xaml:439 is unrelated to the F-ID namespace).
B2 Existing audio-only path — CONFIRMED SHIPPED: DashDownloader.PrepareAsync(audioOnly:...) (DownloadManager.cs:1498-1505), DashMuxer.ExtractAudio (DashMuxer.cs:139-141), HlsDownloader audio-only (:1525-1532), FileInfoDialog AudioOnly (FileInfoDialog.xaml.cs:2445-2553). Default container `.m4a` (DashDownloader.cs:34); `.mp3` conversion already in shipped path (DashDownloader.cs:145-152, HlsDownloader.cs:179-181). — Conversion is NOT new work (AD-92-02).
B3 Format conversion — REVISED by AD-92-05: bundled ffmpeg (`packaging/stage-app/ffmpeg.exe`, ResolveFfmpegDir DownloadManager.cs:2639-2646) and `DashMuxer.ExtractAudio` are shipped, BUT the .mp3 branch was BROKEN in the shipped path (audio-only temp name lacked the final extension → libmp3lame never selected). Fixed via AD-92-05 minimal temp-name correction in the shipped path; no new converter. — 0.92 remains UI-only.
B4 Input format support — which stream types can be audio-extracted (DASH, HLS, plain video)? What is a CANNOT (DRM, arbitrary containers)? — Determines scope
B5 Quick-action invocation point — FileInfoDialog AudioOnly already produces audio-only downloads (FileInfoDialog.xaml.cs:2445-2553 → MainWindow.xaml.cs:3874-3877 → AddDownloadAsync → DownloadManager.cs:1493-1505). Quick-action is a NEW UI AFFORDANCE (new AutomationId, AT-13) that pre-fills the existing state; no new download path (AD-92-03). — Determines UI scope
B6 Per-download state — reuse existing Dash*Id fields (0.91 AD-91-06 precedent) — No new schema
B7 Observer narrow keys — confirm 0.92 adds no new polling loop, no background bitfield/getPeers — 0.85-0.91 discipline
B8 DRM CANNOT — CONFIRMED SHIPPED refusal: DownloadManager.cs:1555 "DRM-protected stream (not supported)", :2780/:2997 Widevine refusal; App.xaml.cs:379,391 --smoke-dash-drm/--smoke-hls-drm; MainWindow.xaml.cs:4244-4257,4444-4457. No bypass. — Documented CANNOT (AD-92-04).
B9 ffmpeg availability — CONFIRMED BUNDLED (`packaging/stage-app/ffmpeg.exe`, ResolveFfmpegDir DownloadManager.cs:2639-2646). Conversion mechanism is the shipped DashMuxer.ExtractAudio; no new tool (AD-92-02). The .mp3 temp-extension defect found at REAL-ENGINE was fixed via AD-92-05; with ffmpeg present .mp3 now genuinely encodes via the shipped libmp3lame branch. — Determines conversion mechanism
B10 PRODUCTION COMPOSITION ROOT for 0.92 (GOV-83-03, mandatory) — Where the quick-action affordance is wired in the shipped app; what drives the audio-only invocation. Constructor + test usage is not a pass
B11 C1 — confirm 0.92 registers no contributor (UI integration, not caps) — 0.92 drives existing path, does not set global caps
B12 Atomic versioned store + JournalRedactor — Reuse for format config
B13 Linter classes — F10 (LinterDomain/LinterRegistry/LinterRules), not F7/F9 — Reuse; new class ⇒ CR
B14 TorrentBuildOrder.Phases — 0.92 placement + deps — NOTE if absent
B15 AT-01 golden-map + exact-hint; AT-13 automation-id — Verbatim
B16 Test harness; TRX baseline 2519 Core + 4 Installer — Post-0.91
B17 AD-82-02, GOV-83-03, GOV-85-03 verbatim — Soak deferral; wiring mandate; self-audit
B18 0.91 patterns (read-only helper outside pipeline, reuse existing path, File Info trigger) — Mirror; do not re-invent
B19 Encoding integrity of the saved spec — §0.4
Conflict rule: any contradiction ⇒ STOP, raise CR-92-xx, await adjudication. Do not invent a new muxer, a new probe, or a DRM bypass.
§0.3 Governance
GOV-92-01 author = classifier. GOV-92-02 selection without repo access; conditional on B2/B3/B5/B10. GOV-83-03 (carried, mandatory) — B10 + wired-production DP DP-07. GOV-85-03 (carried, standing) — pre-post self-audit, §0.5.
§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts (ΓÇö, ┬º, â€, \u00, \x1a, <system-reminder>, [Tool result]). Zero hits outside the fenced pattern definition. Archive output.
§0.5 Self-audit (GOV-85-03, standing)
§5: rows recounted = 50; declared = 50 (36 unit + 14 integration). Integration set enumerated in §5 header ({06,09,12,15,18,21,24,27,30,33,36,39,42,45} = 14). Reconciled ✓. Frozen duplicate name `Audio_NoNewMuxerProbe` at R-92-24 and R-92-47 — ONE method covers both (0.91 precedent; disclosed, not deleted).
§6: rows recounted = 20; declared = 20 (6 UI + 5 REAL-ENGINE + 9 API). Reconciled ✓.
Retained-unmapped: none. Baseline confirmed from TRX: Core 2519 + Installer 4. Any retained-unmapped at classification must be listed and reconciled.
§1 — Scope
§1.1 Ships-first-as slice
A quick-action UI affordance that invokes the existing audio-only download path, with format selection (.m4a / .mp3) that GATES the already-shipped conversion. Reuses the shipped DashDownloader.PrepareAsync(audioOnly:...), DashMuxer.ExtractAudio, and HlsDownloader audio-only paths. AD-92-02: conversion is NOT new work — 0.92 is UI-only.
0.92 is UI integration, not actuation. It registers no C1 contributor, takes no Gate actions, and does not reimplement the muxer/probe. It drives the existing pipeline with user-selected format.
§1.2 In scope
AudioExtractConfig: default format, auto-convert toggle.
Quick-action UI affordance: button / context-menu entry that invokes audio-only download.
Format selection: .m4a (default) or .mp3.
Format gating: if the user selects `.mp3` and ffmpeg is bundled (it is), the shipped path converts via DashMuxer.ExtractAudio; if unavailable, the selector offers only `.m4a` and discloses CANNOT. NO new converter and NO `AutoConvert` engine flag (AD-92-02).
Per-download state: reuse existing Dash*Id fields (0.91 AD-91-06).
Default behavior: no selection = existing behavior (backward compatible).
Production composition root (B10 / DP-07).
UI: quick-action button, format selector, status display, honest-limits text.
Doctor cases, journal, redaction, guards.
Evidence: 50 pins, 20 DPs, 2 §7 exchanges, bounded stress, TRX arithmetic.
§1.3 Non-goals
N1 New muxer/probe implementation — Reuse existing audio-only path (B2).
N2 DRM bypass — DRM-protected streams cannot be audio-extracted (B8).
N3 Mid-download switching — Pre-download selection only.
N4 Automatic extraction — User-initiated only.
N5 Background polling — No new polling loop.
N6 C1 cap contribution — 0.92 is UI integration, not caps (B11).
N7 Changes to AT-01 maps, factory follow-torrent=mem, exact hint — Standing invariants.
§1.4 Measurement discipline
Format selection is user state, labelled as such. Conversion status is engine-actual, labelled. A format that is unavailable is never rendered as selected. 0.92 never claims to extract audio it has not — if DRM or format is unsupported, it says so.
§2 — Model and semantics
§2.1 Configuration
AudioExtractConfig {
  Version:int
  MasterEnabled:bool              // default true
  DefaultFormat:enum              // default M4A (M4A | MP3)
}
// AD-92-02: no AutoConvert engine flag — conversion is the shipped path's
// behavior, gated only by the selected target extension. A UI-only "prefer
// m4a when ffmpeg absent" hint may live in config, but never suppresses
// shipped conversion.
Validation: enums valid. Invalid config ⇒ inert + Doctor + journal, never a silent clamp.
§2.2 Quick-action semantics (load-bearing)
User-initiated only: quick-action button / context-menu entry invokes audio-only download.
Pre-download: selection must be made before download starts.
No auto-extract: if user doesn't invoke, existing behavior applies.
Per-download: format selection is stored per-download, survives restart (reuse Dash*Id).
§2.3 Format selection and conversion (AD-92-02 re-scope: UI-only)
Supported formats: .m4a (default), .mp3 — selected by the UI via the target extension / existing Dash*Id fields.
Conversion is ALREADY SHIPPED: `DashDownloader.cs:145-152` / `HlsDownloader.cs:179-181` call `DashMuxer.ExtractAudio` when the target ends `.mp3` and `DashMuxer.CanExtractAudio()` (bundled ffmpeg). The selector merely gates which target extension is used; it adds no converter.
If ffmpeg unavailable, the selector offers only `.m4a` and discloses CANNOT. There is NO `AutoConvert` engine flag — the former `AutoConvert=false` pin is re-scoped to a UI hint (selector offers only `.m4a`); no shipped behavior is suppressed.
AD-92-05 correction: with bundled ffmpeg present, `.mp3` now genuinely encodes via the shipped `DashMuxer.ExtractAudio` libmp3lame branch (the pre-existing temp-name defect is fixed in the shipped path). When ffmpeg is UNAVAILABLE the shipped path still writes m4a bytes to a `.mp3`-named target — the UI must not offer `.mp3` in that state and §2.5 discloses it.
§2.4 Default behavior (backward compatibility)
No selection: if user doesn't invoke quick-action, existing behavior applies.
Master disabled: if MasterEnabled=false, quick-action is inert, existing behavior applies.
§2.5 Honest limits
No new muxer/probe — reuses existing audio-only path (AD-92-02).
DRM-protected streams cannot be extracted — disclosed, not bypassed (AD-92-04).
Format conversion is ALREADY SHIPPED via bundled ffmpeg — the selector only gates the target extension; no new converter, no AutoConvert engine flag (AD-92-02).
With bundled ffmpeg present `.mp3` genuinely encodes via the shipped `DashMuxer.ExtractAudio` libmp3lame branch (AD-92-05 fixed a pre-existing temp-name defect in the shipped path — no new converter). Known shipped limitation retained: if ffmpeg is UNAVAILABLE the existing path writes m4a bytes to a `.mp3`-named target — the UI discloses this and never offers `.mp3` in that state.
No mid-download switching — pre-download selection only.
No automatic extraction — user must invoke.
Runs only while Gannet runs (settled OQ7); torrent-slot-only (inherited).
§3 — Gates and invariants
G1 No new muxer/probe. Reuse existing audio-only path.
G2 No DRM bypass. DRM-protected streams cannot be extracted.
G3 No Git operations.
G4 Production profile untouched; disposable --test-mode --test-profile only.
G5 No fixture seeding, no fake stream state. Real-engine DPs use real streams.
G6 AT-01 golden maps byte-identical; factory follow-torrent=mem; exact hint verbatim.
G7 DeskPet for every manual/UI test; per-DP tier + reason.
G8 Redaction: no passkeys, RPC secrets, magnet URIs, tracker tokens.
G9 No self-acceptance language.
G10 Release 0/0; full suite green; zero baseline tests missing (TRX diff).
G11 No new polling loop; quick-action is event-driven (user invocation).
G12 Frozen §5 IDs; deviations only via CR.
G13 Production composition root proven (B10 + DP-07). Harness-only wiring is a fail.
G14 Reuse existing audio-only path; no new muxer/probe.
G15 Default behavior unchanged when quick-action is not invoked.
§4 — Contract (UI integration, no C1)
0.92 registers no C1 contributor and calls no GlobalApplier. It is UI integration: on user invocation, it drives the existing audio-only path with the user-selected format. MasterEnabled=false ⇒ quick-action is inert, existing behavior applies. Dispose unsubscribes. Format attribution travels in the journal and the UI, not a new cause value.
§5 — Requirement list (FROZEN IDs, one pin each, 50 new pins)
Files: Task092AudioExtractTests.cs (36 unit) and Task092IntegrationTests.cs (14 integration).
Integration set = {06, 09, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45} (14). Every pin states what break makes it fail and carries a wired-production / view-model-only / unit column.
5.1 Config & store
R-92-01 Round-trip AudioExtractConfig — Audio_Config_RoundTrips
R-92-02 Validate enums — Audio_ConfigValidated
R-92-03 Missing store ⇒ documented defaults — AudioStore_MissingAppliesDefaults
R-92-04 Persist via versioned atomic write — AudioStore_AtomicWriteVersioned
R-92-05 Reject corrupt store without throwing — AudioStore_CorruptRejectedNoThrow
R-92-06 Invalid config ⇒ inert + Doctor, never silent clamp — Audio_InvalidConfigInertNotClamped
R-92-07 Newer store version ⇒ inert + Doctor — AudioStore_NewerVersionInert
5.2 Quick-action UI affordance
R-92-08 Quick-action button exists (UI shortcut setting existing AudioOnly state; new AutomationId, AT-13) — Audio_QuickActionButtonExists
R-92-09 Context-menu entry exists (UI shortcut, same state population) — Audio_ContextMenuEntryExists
R-92-10 Button invokes the SHIPPED AddDownloadAsync path with DashVideoId="audio"/music (no new download path) — Audio_ButtonInvokesAudioOnly
R-92-11 Format selector exists — Audio_FormatSelectorExists
R-92-12 Format selection is user-initiated — Audio_FormatUserInitiated
R-92-13 No automatic extraction — Audio_NoAutomaticExtraction
R-92-14 Selection stored in journal — Audio_SelectionJournaled
5.3 Format selection and conversion
R-92-15 Supported formats: .m4a, .mp3 — Audio_SupportedFormats
R-92-16 Default format = .m4a — Audio_DefaultFormatM4A
R-92-17 REUSE assertion: shipped path uses bundled ffmpeg via DashMuxer.ExtractAudio; no new converter — Audio_ConversionUsesFfmpeg
R-92-18 UI gating: ffmpeg unavailable ⇒ selector offers only .m4a + discloses CANNOT; with ffmpeg present .mp3 encodes correctly via the AD-92-05 fixed shipped path (no new engine branch) — Audio_NoConversionIfFfmpegUnavailable
R-92-19 UI hint only (no engine AutoConvert flag): hint=true ⇒ selector offers only .m4a; shipped conversion never suppressed — Audio_NoConversionIfDisabled
R-92-20 REUSE assertion: quality preserved by the shipped DashMuxer.ExtractAudio; no new quality logic — Audio_ConversionPreservesQuality
5.4 Integration with existing path
R-92-21 Reuse DashDownloader.PrepareAsync(audioOnly:...) — Audio_ReusesDashDownloader
R-92-22 Reuse DashMuxer.ExtractAudio — Audio_ReusesDashMuxer
R-92-23 Reuse HlsDownloader audio-only — Audio_ReusesHlsDownloader
R-92-24 No new muxer/probe — Audio_NoNewMuxerProbe
R-92-25 Per-download state via Dash*Id — Audio_PerDownloadState
5.5 DRM and unsupported formats
R-92-26 DRM-protected streams cannot be extracted — Audio_DRMCannotExtract
R-92-27 Unsupported formats disclosed — Audio_UnsupportedFormatsDisclosed
R-92-28 No DRM bypass — Audio_NoDRMBypass
5.6 Production wiring & lifecycle
R-92-29 Be instantiated and subscribed in the production composition root — Audio_ProductionCompositionRootWired
R-92-30 Subscribe to user invocation event — Audio_SubscribesToUserInvocation
R-92-31 Master off ⇒ quick-action inert, existing behavior — Audio_MasterOffInert
R-92-32 Unsubscribe on dispose — Audio_DisposeUnsubscribes
R-92-33 Drive shipped AddDownloadAsync with format via target extension / Dash*Id (no new pipeline) — Audio_DrivesExistingPipeline
5.7 UI
R-92-34 Quick-action button displayed (new AutomationId, AT-13) — AudioPanel_QuickActionButton
R-92-35 Format selector displayed — AudioPanel_FormatSelector
R-92-36 Status display — AudioPanel_StatusDisplay
R-92-37 Honest-limits text (§2.5) — AudioPanel_HonestLimits
R-92-38 Master enable/disable toggle — AudioPanel_MasterToggle
R-92-39 New automation ids only; no rebind (AT-13) — AudioPanel_At13NewIdsOnly
5.8 Doctor / journal / redaction / guards
R-92-40 Doctor cases name test/confidence/autonomy — Audio_DoctorCasesHaveTestConfidenceAutonomy
R-92-41 Journal events with required fields — Audio_JournalEventsRequiredFields
R-92-42 Journal change-only, no per-event flood — Audio_JournalChangeOnlyNoFlood
R-92-43 Redaction zero secret hits — Audio_JournalRedactionZeroHits
R-92-44 AT-01 golden maps byte-equal — Audio_Guards_At01GoldenMapsByteEqual
R-92-45 Preserve factory mem + exact hint — Audio_Guards_FactoryMemAndExactHint
R-92-46 No new hold reasons, no lane mutation — Audio_NoHoldReasonsNoLaneMutation
R-92-47 No new muxer/probe — Audio_NoNewMuxerProbe
R-92-48 No new polling loop — Audio_NoNewPollingLoop
R-92-49 Default behavior unchanged — Audio_DefaultBehaviorUnchanged
R-92-50 Never claim DRM bypass — Audio_NoDRMBypassClaim
§6 — DeskPet DP matrix (20 DPs, per-DP tier + reason)
UI where an affordance exists; API or REAL-ENGINE otherwise with a specific reason. "INJECTED" is a source, never a tier.
DP 01 Quick-action button displayed — UI — Affordance exists
DP 02 Format selector displayed — UI — Affordance exists
DP 03 Status display — UI — Affordance exists
DP 04 Honest-limits text verbatim — UI — Affordance exists
DP 05 Master enable/disable toggle — UI — Affordance exists
DP 06 Context-menu entry — UI — Affordance exists
DP 07 WIRED-PRODUCTION PROOF (GOV-83-03/G14): shipped app, real stream, quick-action invoked, real audio-only download via existing path, format conversion (if needed) — REAL-ENGINE — Only shipped composition root + real pipeline integration proves wiring; harness is a fail
DP 08 Real audio extraction (DASH) — REAL-ENGINE — Requires real stream
DP 09 Real audio extraction (HLS) — REAL-ENGINE — Requires real stream
DP 10 Real format conversion VIA EXISTING SHIPPED PATH (no new converter) — REAL-ENGINE — Requires real conversion
DP 11 DRM-protected stream cannot be extracted — REAL-ENGINE — shipped --smoke-*-drm path, locally-served DRM-tagged manifest labelled INJECTED_SOURCE (never a tier): real Error, never-partial, no bypass (AD-92-04)
DP 12 Selection persists across restart — API — Controlled restart sequence
DP 13 Default behavior when quick-action not invoked — API — Controlled config
DP 14 Master disabled = inert — API — Controlled config
DP 15 No automatic extraction — API — Controlled user-action simulation
DP 16 No new muxer/probe — API — Code inspection
DP 17 Bounded stress: invocations, extractions — API — Injected clock over many events
DP 18 Redaction byte scan — API — Byte-level
DP 19 Guards: AT-01 / factory mem / hint / AT-13 — API — Byte/string equality
DP 20 Default behavior unchanged — API — Controlled config comparison
Totals: 6 UI / 5 REAL-ENGINE / 9 API = 20.
§7 — Exchanges (2 required)
Format: claim / manual_check / decision / expected_failure_class / transcript / journal. Oracle independence required.
Pre-run — semantics. Claim: audio extraction is user-initiated only; no automatic extraction; no new muxer/probe; DRM cannot be bypassed.
expected_failure_class: automatic_audio_extraction (secondary new_muxer_implemented, drm_bypass).
manual_check: R-92-12/13/24/28 pins + two discriminating cases — (a) download starts with quick-action available but no user invocation ⇒ existing behavior applies, no automatic extraction; (b) DRM-protected stream ⇒ extraction refused, no bypass.
Post-run — wiring and integration. Claim: the quick-action is instantiated and subscribed in the shipped app; audio extraction drives the existing streaming pipeline; no new polling loop occurs.
expected_failure_class: unwired_production_entry_point (secondary new_polling_loop, pipeline_not_driven).
manual_check: DP-07 (shipped composition root + real pipeline integration), DP-17 (0 background polling). A harness-only trace does not satisfy this exchange (G13).
§8 — Journal, Doctor, linter
Events (fields: ts, event, download_id, format, conversion_applied, reason): audio.extraction_invoked, audio.format_selected, audio.conversion_completed, audio.drm_refused, audio.config_changed, audio.flag_changed, audio.recovered, audio.invalid_store. Change-only; no per-event flood.
Doctor cases (test, confidence basis, autonomy default; never auto-fix payload): ffmpeg unavailable; DRM-protected stream; conversion failed; quick-action disabled while user expects it; newer store version.
Linter: reuse F10 classes (B13). New class ⇒ CR.
§9 — Soaks
DEFERRED to final integrated validation per AD-82-02 (owner directive, 2026-11-20). No per-task soak gate applies to 0.92. Recorded once as RES-92-01 (DEFERRED-BY-OWNER), rolled into the final system soak. Not waived. The deferral covers soaks only — not §6 functional DPs or UI observation.
Bounded stress required now (ordinary pins/integration, raw counts): 200 invocations ⇒ quick-action shown counts, extractions stored, 0 background polling; 200 config edits ⇒ debounce holds, ≤1 publish per settled value, trailing settle once.
§10 — Evidence and report format
docs/evidence/TASK-0.92/RESULTS.md, in order: status line; §0 binding table B1–B19 with anchors + hashes, B10 production composition root explicit; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/5/9); §7 exchanges; §9 bounded stress; guards; redaction (explicit pattern list, counts, archived output); counts arithmetic vs 2519 Core + 4 Installer; environment; ledger; G1–G15 attestation; records. Layout mirrors 0.91.
§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons, including DP-07 wired-production · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in the shipped app · §0.4 encoding clean · CRs resolved or logged · ledger updated · no self-acceptance. Soak deferred per AD-82-02, recorded not waived. Then: posted to reviewer; owner acceptance pending.
End of TASK-0.92-SPEC v1.2.
Implementer notes: (1) Run §0 before feature code; B2/B3 confirm what the existing audio-only path produces and whether conversion is new work — if the existing path already produces .m4a/.mp3, then 0.92 is UI-only. B9 confirms ffmpeg availability for conversion. (2) 0.92 is UI integration, not actuation: the moment any path reimplements the muxer or bypasses DRM, it violates G1/G2 — raise a CR. (3) Build R-92-12/13 (user-initiated only, no auto-extract) and R-92-24/28 (reuse existing path, no DRM bypass) first — they are the honesty cores.
