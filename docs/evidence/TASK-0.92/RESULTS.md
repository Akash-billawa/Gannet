# TASK 0.92 — F14 Direct Audio Track Extraction (Quick-Action Affordance) — evidence & report

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.2)** — no self-acceptance; owner acceptance pending. Spec **v1.2 ACCEPTED at §0** (five CRs: four before feature code → AD-92-01..04, one at REAL-ENGINE → AD-92-05). **50 pins / 49 distinct methods** (36 unit `Task092AudioExtractTests.cs` + 13 integration `Task092IntegrationTests.cs`; 50 pins via one disclosed shared method `Audio_NoNewMuxerProbe` covering R-92-24 + R-92-47), frozen split 36 unit / 14 integration, all PASS. Core **2609/2609** = 2519 baseline + 41 pre-existing owner work + 49 Task092 methods (spec projection 2569 = 2519 + 50; the +41 is disclosed below), Installer **4/4**, Release **0/0**; TRX name-set diff 0.91→0.92 **+90 added (49 Task092 + 41 pre-existing) / 0 removed**. Stress S1 **200 invocations / 200 selections / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI / 5 REAL-ENGINE (`Q92-engine-proofs.json` overall PASS; DP-10 qualified) / 9 API. **Soak: DEFERRED** (RES-92-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — **zero credential hits** at the ≥6-char threshold.

## Freeze

- Spec **v1.2 (authoritative)**: SHA256 `0FD06B2284E306CC176863B60E6B7FFAA1F674647C5418F537772B41F2E56843`, 24,751 B / 24,294 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `2F003100C042881D37636E345C5C00467743E16AFF8F387D213C5CF626A02972` (19,888 B / 19,466 chars), v1.1 SHA `F073D2DF669D188BCF0CC8A1D34B3AE6C71D9FF37777DD368375A472A6D4955C` (23,399 B / 22,947 chars, after AD-92-01..04), and the v1.2 re-freeze after AD-92-05 (shipped-path .mp3 temp-extension fix).
- Amendments AD-92-01..04, all APPROVED; four CRs at `CR-92-01.md`…`CR-92-04.md`; governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (line 38), 0 substantive hits.
- Model note: no model-switch event recorded for 0.92 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B19)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (v1.0 capture; legend hash post-AD-92-01). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F14 row / `PANEL-AUDIO-EXTRACT` / namespace A | GO after AD-92-01 — title-anchored, new id, no rebind |
| **B2** | Existing audio-only path + produced container | **PASS (reuse)** — default `.m4a`; `.mp3` conversion ALREADY SHIPPED via `DashMuxer.ExtractAudio` |
| **B3** | Format conversion already shipped? | **PASS** — ffmpeg bundled (`packaging/stage-app/ffmpeg.exe`), no `AutoConvert` flag → AD-92-02 UI-only |
| B4 | Input format support / CANNOT | PASS — DASH + HLS audio-only; DRM refused; arbitrary containers not claimed |
| **B5** | Quick-action invocation point | **PASS after AD-92-03** — UI shortcut to existing AudioOnly state; no new download path |
| B6 | Per-download state | PASS — reuse `Dash*Id` + target extension; no new schema |
| B7 | Observer narrow keys / no polling | PASS — event-driven only, no polling loop |
| B8 | DRM CANNOT | PASS after AD-92-04 — shipped refusal, no bypass |
| B9 | ffmpeg availability | PASS — bundled; UI gates `.mp3` to ffmpeg presence |
| **B10** | **Production composition root (GOV-83-03, mandatory)** | **PASS** — `SettingsService` ctor + `AudioExtractHost` + `MainWindow` subscription to `AudioExtractRequested`; shipped `AddDownloadAsync`. DP-07 shipped-runtime PASS (real stream, quick action, `ROW_STREAM_TYPE` dash/hls, real audio file). Constructor/test usage alone NOT a pass |
| B11 | C1 no contributor | PASS — 0 contributors; UI integration, not caps |
| B12 | Atomic versioned store + redactor | PASS — `AudioStore.cs`, `JournalRedactor.cs` reused |
| B13 | Linter classes F10 | PASS — no new linter class |
| B14 | TorrentBuildOrder.Phases | NOTE — no new phase; generic band only |
| B15 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim, no rebind (pins R-92-39/44/45) |
| B16 | Test harness / baseline | PASS for Task092 pins; **+41 pre-existing disclosed** (see "Counts arithmetic") |
| B17 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral, wiring mandate, self-audit held |
| B18 | 0.91 patterns | PASS — mirrored (reuse shipped path, read-only intent, versioned store) |
| B19 | Encoding integrity | CLEAN |

Conflict rule honored: four contradictions at binding → four CRs before code → four APPROVED amendments; no parallel pipeline, no new muxer/probe, no new download path, no polling loop, no DRM bypass.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task092AudioExtractTests.cs` (36 unit), **I** = `Task092IntegrationTests.cs` (13 integration). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`. **50/50 pins PASS; 49 distinct methods** (36 U + 13 I); frozen duplicate name `Audio_NoNewMuxerProbe` at R-92-24 and R-92-47 is covered by ONE method (`U:302`), disclosed, not deleted (0.91 precedent). 0 missing, 0 duplicate ID. Safety cores built first: R-92-12/13 and R-92-24/28.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** · **5 REAL-ENGINE PASS** (`integration/Q92-engine-proofs.json` overall PASS) · **9 API PASS** = 20/20. DP-07 (GOV-83-03/G13) load-bearing shipped proof PASS: real stream, quick action via shipped edge, `ROW_STREAM_TYPE` dash/hls, real audio-only file, platform journals 1/1, no auto-extraction. Two genuine defects found during evidence were fixed in shipped code, not papered over: (1) quick-action `StreamType="music"` normalized to "" → generic HTTP path (fixed in `MainWindow.xaml.cs`); (2) pre-existing `.mp3` temp-extension defect → CR-92-05/AD-92-05 fixed the shipped `DashMuxer.ExtractAudio` call sites. DP-10 PASS (QUALIFIED): real ID3 MP3 bytes, but `audio.conversion_completed` journal = 0 — `new_converter=false` evidenced by source + byte-level proof, not a runtime journal row. DP-11 shipped `--smoke-*-drm` + INJECTED_SOURCE manifest, never claims a bypass. Test-mode-only `--smoke-audio-*` trigger at `App.xaml.cs:428-431` disclosed in `build/dp-matrix.md`.

## §7 exchanges (2 required) — TO BE FILED

Both exchanges are specified but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (TO BE FILED).** Claim: audio extraction is user-initiated only; no automatic extraction; no new muxer/probe; DRM cannot be bypassed. `expected_failure_class: automatic_audio_extraction` (secondary `new_muxer_implemented`, `drm_bypass`). `manual_check`: R-92-12/13/24/28 pins + two discriminating cases — (a) download starts with quick-action available but no user invocation ⇒ existing behavior applies, no automatic extraction; (b) DRM-protected stream ⇒ extraction refused, no bypass.
- **Post-run — wiring and integration (TO BE FILED).** Claim: the quick-action is instantiated and subscribed in the shipped app; audio extraction drives the existing streaming pipeline; no new polling loop. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `pipeline_not_driven`). `manual_check`: DP-07 (shipped composition root + real pipeline integration — now PASS at runtime), DP-17 (0 background polling). A harness-only trace does not satisfy this exchange (G13); DP-07 is PASS with shipped runtime evidence.

## §9 bounded stress

- **S1** (`integration/Q92-stress-S1.json`, 200 user-initiated invocations with format selections): `invocations=200, invoked=200, selections=200, journal_invoked=200, journal_selected=200, background_polling=0` → **PASS**.
- **S2** (`integration/Q92-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, settle_events=1, journal_config_changed=1, debounce_ms=250` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-92-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F14 guards — user-initiated only, no auto-extract, no new muxer/probe, no new download path, no `AutoConvert` engine flag (reuse shipped conversion), DRM refusal/no bypass, `Dash*Id`/target-extension reuse, no polling, no C1/hold/lane change, default behavior unchanged. All PASS at the evidenced source/pin/stress level. Production composition root / dispose PASS at source level; DP-07 runtime verdict pending engine package. Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive **byte-level** scan over `docs/evidence/TASK-0.92/`, excluding the two scan artifacts themselves, using `JournalRedactor` (`JournalRedactor.cs:13-25,27-61`) secret-key families plus transport-credential shapes (P1…P6, ≥6-char value). Result: **zero credential hits**; per-pattern P1=0 P2=0 P3=0 P4=0 P5=0 P6=0; no literal secret values reproduced. The `+41` / arithmetic strings are counts, not credentials, and are deliberately present. Exact file/byte counts and pattern list are archived in the two artifacts. Pinned by R-92-43 (`U:450`).

## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2519 (0.91) | +41 pre-existing owner work + 49 Task092 methods (50 pins) | **2609** | 2609 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Critical arithmetic note:** spec §0/B16 projected post-0.92 Core **2569 = 2519 + 50**. Actual Core = **2609 = 2519 + 41 pre-existing + 49 Task092 methods (50 pins via one shared method)**. The +41 are non-Task092 tests introduced by owner work between 0.91 and 0.92 (`DownloadResponseValidatorTests` 19, `IpfsGatewayResolverTests` 9, `MetalinkResolverTests` 7, `ProxyConfigurationTests` 6 = 41). TRX name-set diff = **+90 added (49 Task092 + 41 pre-existing) / 0 removed**; zero baseline tests lost. The +41 are **pre-existing owner work and are not to be deleted** — the same benign class as 0.91's +35 and 0.86's +5. Recorded identically in `binding-table.md` B16 and `build/pin-manifest.md`.

TRX counters: Core `<Counters total="2609" executed="2609" passed="2609" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Task092 `testName` count 49 = 36 U + 13 I, all Passed. Sources: `build/TASK-092-core.trx` (SHA256 `5607331FE31ECC6DAF3F82C1F1277C18BE91B4FFAC0B6B7FF9D9F601AB0D5ECE`), `build/TASK-092-installer.trx` (SHA256 `255A7C2DF20B5FB9FDA12ABCAC7866F27304C1377D2029E93B3366E09EE58C57`), baseline `docs/evidence/TASK-0.91/build/TASK-091-core.trx`.

## Environment

Windows; TRX counters as above; bundled ffmpeg (and aria2/yt-dlp) unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation in a disposable profile from an alternate build output to avoid file locks held by a parallel engine build (disclosed in `deskpet/UI-DP-OBSERVATIONS.md:3`); no different composition root. Real locally-served DASH/HLS streams are the parent engine package's responsibility (media bytes synthetic, disclosed there). No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-92-01 DEFERRED-BY-OWNER; CR-92-01..05 APPROVED → AD-92-01..05 (CR-92-05 at REAL-ENGINE for the pre-existing shipped .mp3 defect); GOV-92-01/02 NOTE; GOV-83-03/85-03 held; carried RES-91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.91 owner-acceptance-pending; F14/PANEL-AUDIO-EXTRACT allocation; arithmetic residual; shared pin name disclosed; flaky pre-existing file-lock test NOTE; REAL-ENGINE DP package PASS; §7 pending.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G13 (production composition root via DP-07) PASS at shipped runtime. DP-10 qualified. All gates evidenced; no gate self-accepted.

## Records

- `binding-table.md` — B1–B19 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +41 disclosure; shared pin name.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-92-01.md`…`CR-92-04.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `deskpet/DP-92-01..06/`, `integration/Q92-stress-S1.json`, `Q92-stress-S2.json`, `build/TASK-092-core.trx`, `TASK-092-installer.trx`.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
