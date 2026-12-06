# TASK 0.93 — F15 Live Stream DVR Recorder (Foundation Slice) — evidence & report

> **§6 split discrepancy — RESOLVED by AD-93-04:** v1.0/v1.1 declared 6 UI / 5 REAL-ENGINE / 9 API but enumerated 6/6/8. CR-93-04 raised before classification, APPROVED Option 1; declared split corrected to **6 UI / 6 REAL-ENGINE / 8 API = 20** in v1.2 (SHA `CA1395C9…5139`). No DP row added/removed/re-tiered; six REAL-ENGINE DPs 07–12 remain load-bearing.

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.2)** — no self-acceptance; owner acceptance pending. Spec **v1.2 ACCEPTED at §0** (CR-93-01..03 before code → AD-93-01..03; CR-93-04 at bundle → AD-93-04; SHAs v1.0 `114BD14A…44ACD`, v1.1 `7B9CAE45…DAC53BD41F3`, v1.2 `CA1395C9…5139` retained in spec-freeze.txt). **50 pins / 49 distinct methods** (37 unit `Task093DvrRecorderTests.cs` + 12 integration `Task093IntegrationTests.cs`; 50 pins via one disclosed shared method `Dvr_NoNewMuxerProbe` covering R-93-18 + R-93-39), frozen split 36 unit / 14 integration, all PASS. Core **2717/2717** = 2609 baseline + 59 pre-existing owner work + 49 Task093 methods (spec projection 2659 = 2609 + 50; the +59 is disclosed below), Installer **4/4**, Release **0/0**; TRX occurrence diff 0.92→0.93 **+108 added (49 Task093 + 59 pre-existing) / 0 removed**. Stress S1 **200 started / 200 stopped / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI / 6 REAL-ENGINE (`Q93-engine-proofs.json` overall PASS, 6/6) / 8 API (split 6/6/8 per AD-93-04). **Soak: DEFERRED** (RES-93-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — **zero credential hits** at the ≥6-char threshold. G1–G15: 15/15 PASS (G13 shipped-runtime PASS).

## Freeze

- Spec **v1.1 (authoritative)**: SHA256 `7B9CAE4587B858DA3CFA6D1A66C601FCEF3E40273A6A44F912CB6BAC53BD41F3`, 20,708 B / 20,289 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `114BD14A59E52AC93E538E52CC7436937CEBC942AEA75365844790B0DAE44ACD` (18,470 B / 18,056 chars) **retained, not overwritten**; v1.1 re-frozen 2026-11-23 after AD-93-01..03. End marker "End of TASK-0.93-SPEC v1.1." present.
- Amendments AD-93-01..03, all APPROVED (Qwen, 2026-11-23); three CRs at `CR-93-01.md`…`CR-93-03.md`; governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (recorded as line 34 in v1.0 freeze; line 36 in v1.1 on disk after AD insertions), 0 substantive hits.
- Model note: no model-switch event recorded for 0.93 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B18)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (v1.0 capture; legend hash post-AD-93-01). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F15 row / `PANEL-DVR` / namespace A | PASS after AD-93-01 — title-anchored, new id, no rebind; F15 free in namespace A |
| **B2** | Existing live-stream handling | PASS after AD-93-02/03 — live DASH CANNOT (`DashManifest.cs:61-64` rejects `type="dynamic"`); HLS parses ONE finite snapshot, no ENDLIST/re-fetch loop; reuse = one-shot HLS segment snapshot only |
| B3 | No new muxer/probe; existing remux | PASS — shipped `DashMuxer.RemuxToMp4` / ffmpeg path reused |
| B4 | No mid-recording switching | PASS — one-shot `StartCapture`→`StopCapture`, no switch API |
| B5 | Per-capture state / no new schema | PASS — journal attribution + existing `Dash*Id`/variant fields, confirmed without CR |
| B6 | Bounded window / lifecycle | PASS after AD-93-03 — finite snapshot-list exhaustion (NOT ENDLIST/stream-end) or user Stop; no rolling buffer/refresh/post-close capture |
| B7 | No polling loop | PASS — event-driven, no `Timer`/`DispatcherTimer`; stress S1 polling 0 |
| B8 | No automatic capture | PASS — `StartCapture` requires user source + master + valid config + live HLS |
| **B9** | **Production composition root (GOV-83-03, mandatory)** | **PASS at source; DP-07 runtime pending** — `SettingsService` ctor + `DvrHost`; `MainWindow` subscription + `PANEL-DVR-MENU`; shipped `AddDownloadAsync`. Constructor/test usage alone NOT a pass |
| B10 | C1 no contributor | PASS — UI integration only; no `ICapContributor`/`GlobalApplier` |
| B11 | Atomic versioned store + JournalRedactor | PASS — `DvrStore.cs` mirrors `AudioStore.cs`; redactor reused |
| B12 | Linter classes F10 | PASS — no new class |
| B13 | TorrentBuildOrder.Phases | NOTE — no new phase |
| B14 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim, no rebind (pins R-93-31/36/37) |
| B15 | Test harness / baseline | PASS for Task093 pins; **+59 pre-existing disclosed** (see "Counts arithmetic") |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral, wiring mandate, self-audit held (§6 split discrepancy reported) |
| B17 | 0.91/0.92 patterns | PASS — mirrored (read-only `DvrLiveProbe`, intent recording, versioned store, new UI affordance) |
| B18 | Encoding integrity | CLEAN |

Conflict rule honored: three contradictions at binding → three CRs before code → three APPROVED amendments; no parallel pipeline, no new muxer/probe/parser/download path, no polling loop, no live-DASH bypass, no rolling DVR.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task093DvrRecorderTests.cs` (37 unit-file methods), **I** = `Task093IntegrationTests.cs` (12 integration-file methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`. **50/50 pins PASS; 49 distinct methods**; frozen duplicate name `Dvr_NoNewMuxerProbe` (`U:279`) covers R-93-18 + R-93-39 — ONE method, disclosed, not deleted (0.91/0.92 precedent). 0 missing, 0 duplicate ID. Safety cores built first: R-93-09/10 and R-93-16/18/39.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** · **6 REAL-ENGINE PASS** (`Q93-engine-proofs.json` overall PASS, 6/6) · **8 API PASS** = 20 (6/6/8 per AD-93-04). DP-07 (GOV-83-03/G13) load-bearing shipped proof PASS: shipped root + real live HLS + recorder via shipped edge + `dvr.recording_started` journal + one-shot segment download via existing path, no auto-capture/refresh. DP-12 proves no re-fetch (GET count 4→4 after 3 s idle) and no fabricated ENDLIST/stream-end event.

## §7 exchanges (2 required) — TO BE FILED

Both exchanges are specified but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (TO BE FILED).** Claim: one-shot HLS snapshot capture is user-initiated only; no automatic capture; no mid-capture switching; no new muxer/probe; no rolling DVR / live DASH claimed (AD-93-02/03). `expected_failure_class: automatic_capture` (secondary `mid_recording_switching`, `new_muxer_implemented`). `manual_check`: R-93-09/10/12/18 pins + two discriminating cases — (a) live stream available but no user invocation ⇒ existing behavior applies, no automatic capture; (b) output is remuxed via existing pipeline, no new muxer/probe.
- **Post-run — wiring and integration (TO BE FILED).** Claim: the recorder is instantiated and subscribed in the shipped app; recording drives the existing live segment path; no new polling loop. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `pipeline_not_driven`). `manual_check`: DP-07 (shipped composition root + real pipeline integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).

## §9 bounded stress

- **S1** (`integration/Q93-stress-S1.json`, 200 user-initiated one-shot HLS snapshot captures + finite-list exhaustion): `invocations=200, started=200, stopped=200, journal_started=200, journal_exhausted=200, background_polling=0` → **PASS**.
- **S2** (`integration/Q93-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, settle_events=1, journal_config_changed=1, debounce_ms=250` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-93-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F15 guards — user-initiated only, no auto-capture, one-shot snapshot only, no rolling DVR/refresh/polling, no new muxer/probe/download path, no new parser path, DASH-live CANNOT, no mid-capture switching, no post-close capture, no new schema field, default behavior unchanged. All PASS at the evidenced source/pin/stress/runtime level. Production composition root / dispose PASS at source and shipped-runtime level (DP-07 PASS). Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive **byte-level** scan over `docs/evidence/TASK-0.93/`, excluding the two scan artifacts themselves, using `JournalRedactor` (`JournalRedactor.cs:13-16,19-25,27-61`) secret-key families plus transport-credential shapes (P1…P6, ≥6-char value). Result: **zero credential hits**; per-pattern P1=0 P2=0 P3=0 P4=0 P5=0 P6=0; no literal secret values reproduced. The `+59` / `+108` arithmetic strings are counts, not credentials, and are deliberately present. Exact file/byte counts and pattern list are archived in the two artifacts. Pinned by `Dvr_JournalRedactionZeroHits` R-93-35 (`U:433`).

## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2609 (0.92) | +49 Task093 methods + 59 pre-existing owner tests | **2717** | 2717 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Critical arithmetic note:** spec §0/B15 projected post-0.93 Core **2659 = 2609 + 50**. Actual Core = **2717 = 2609 + 49 Task093 methods (50 pins via one shared method) + 59 pre-existing owner tests** (`UiModePolicyTests` 55 in `src/Gannet.Core.Tests/UiMode/` + `TorrentPublicTrackersTests` 4 — files that appeared between 0.92 and 0.93 outside the agents' `DvrRecorder/` folder). TRX occurrence name-set diff 0.92→0.93 = **+108 added (49 Task093 + 59 pre-existing) / 0 removed**; zero baseline tests lost. The +59 are pre-existing owner work and are **not to be deleted** — the same benign class as 0.91's +35 and 0.92's +41. Recorded identically in `binding-table.md` B15, `build/pin-manifest.md` and `build/ledger.md`.

TRX counters: Core `<Counters total="2717" executed="2717" passed="2717" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Task093 `testName` count 49 = 37 U + 12 I, all Passed. Sources: `build/TASK-093-core.trx` (SHA256 `37D7BDDAE717F9FE26C494E33A7502DB62A86325A8EAE25FA9C5E51FDC74A1F0`), `build/TASK-093-installer.trx` (SHA256 `F49F4373A9CB1CCFB291F05C68C7C316FCB12EB8793CB78C2CE376783F64DFE0`), baseline `docs/evidence/TASK-0.92/build/TASK-092-core.trx`.

## Environment

Windows; TRX counters as above; bundled ffmpeg (and aria2/yt-dlp) unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation in a disposable profile from an alternate build output to avoid file locks held by a parallel engine build (disclosed in `deskpet/UI-DP-OBSERVATIONS.md:3`); no different composition root. Real locally-served HLS live streams are the parent engine package's responsibility (media bytes synthetic, disclosed there). No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-93-01 DEFERRED-BY-OWNER; CR-93-01..04 APPROVED → AD-93-01..04 (CR-93-04 corrected §6 split to 6/6/8); GOV-93-01/02 NOTE; GOV-83-03/85-03 held; carried RES-92-01/91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.92 owner-acceptance-pending; F15/PANEL-DVR allocation; arithmetic residual (+59); shared pin name disclosed; REAL-ENGINE DP package pending; §7 pending.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G13 shipped-runtime PASS: real live HLS, quick action via shipped edge, `dvr.recording_started` journal, one-shot segment download via existing path, no auto-capture/refresh. G2/G14 include DASH-live CANNOT and one-shot-only constraints. No gate self-accepted.

## Records

- `binding-table.md` — B1–B18 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +59/+108 disclosure; shared pin name.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-93-01.md`…`CR-93-03.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `deskpet/DP-93-01..06/panel.png`, `integration/Q93-stress-S1.json`, `Q93-stress-S2.json`, `build/TASK-093-core.trx`, `TASK-093-installer.trx`.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
