# TASK 0.91 — F13 Interactive Stream Variant Picker — evidence & report

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — no self-acceptance; owner acceptance pending. Spec **v1.1 ACCEPTED** at §0 (six CRs raised before feature code, all APPROVED → AD-91-01..06). **55/55 pins** (41 unit + 14 integration), all PASS. Core **2519 = 2429 baseline + 35 pre-existing owner work + 55 Task091** (spec projection 2484 = 2429 + 55; the +35 is disclosed below), Installer **4/4**, Release **0/0**; TRX name-set diff 0.90→0.91 **+90 added (55 Task091 + 35 pre-existing) / 0 removed**. Stress S1 **200 starts / 200 picker shown / 200 selections** (background polling 0) and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI / 5 REAL-ENGINE / 9 API; `integration/Q91-engine-proofs.json` overall PASS with DP-07 shipped-root PASS after four verification iterations (DP-11 qualified). **Soak: DEFERRED** (RES-91-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — **zero credential hits** at the ≥6-char threshold.

## Freeze

- Spec **v1.1 (authoritative)**: SHA256 `2742EC76862AA6B424F0460BA9C266D5628B2B2A49DBB8C7829CA5819430385E`, 23,995 B / 23,525 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` (SHA256 `2F4344FDCC5BAE12A39327F65FAB66615A01421762FB3CFA27A14C18FBC202E0`), which records v1.0 SHA `D480C9A55AB65F63C8CEE669D7BFBF60C519D30376BA62BDC5E5F4957E55BBCC` (20,002 B / 19,579 chars) and all six amendments.
- Amendments AD-91-01..06, all APPROVED Option 1; six CRs at `CR-91-01.md`…`CR-91-06.md`; governance record `qwen/governance-adoption.txt` (SHA256 `FBE9E34CD144EFB2696850C65CB1BE36645736B35652C2755B30E0D46B53C12D`).
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the pattern-definition line, 0 substantive hits. Header still says "TASK 0.90" (stale wording, disclosed in `spec-freeze.txt:19`).
- Model note: no model-switch event recorded for 0.91 in `qwen/governance-adoption.txt`; the 0.88 model disclosure is carried precedent only (see `build/ledger.md`).

## §0 binding pass (B1–B19)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`. Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F13 row / `PANEL-VARIANT-PICKER` / namespace A | GO after AD-91-02 — title-anchored, new id, no rebind |
| **B2** | **DASH manifest parsing** | **GAP → AD-91-01**: audio reps have no Language/Label (`DashManifest.cs:151-160`); read-only `VariantMetadataHelper.cs:13-23` maps only present fields; no `DashPlan` change |
| **B3** | **HLS playlist parsing** | **GAP → AD-91-01**: TYPE=AUDIO GROUP-ID/URI/DEFAULT only (`HlsPlaylist.cs:33-53,55-81`); no TYPE=SUBTITLES/NAME/LANGUAGE/AUTOSELECT; HLS subtitles are an on-demand sidecar |
| B4 | Audio-only download path | GO — existing `PrepareAsync(audioOnly:true, audioId:row.DashAudioId)` reused (`DownloadManager.cs:1489-1490,1515-1516`); no new muxer/probe |
| B5 | aria2/yt-dlp CANNOT list | GO — no mid-download switching / auto-selection disclosed verbatim (`VariantPickerModel.cs:60-69`) |
| B6 | Selection persistence | GO after AD-91-06 — existing `DownloadRow.Dash*Id` reused; `DashTextId` reused for DASH+HLS text; no new schema |
| B7 | Default behavior | GO — no interaction / disabled / master-off ⇒ existing behavior (`PickerService.cs:56-71,104-113`) |
| B8 | Mid-download switching | GO — CANNOT, scope limitation |
| **B9** | **UI integration point (File Info trigger)** | **PASS** — File Info publisher + `Held: pickerPending` + unconditional hold release; DP-07 shipped runtime proof (row Paused/IsHeld before selection, started after). |
| **B10** | **Production composition root (GOV-83-03, mandatory)** | **Source-level PASS** — `SettingsService.cs:167,324` + `VariantPickerHost.cs:21,23-29,52-58` + `DownloadManager.cs:114,116-118,140,4021-4030`; constructor/test usage alone NOT a pass; runtime DP-07 PASS (shipped root + real stream + held row + persisted selection + hold released) |
| B11 | C1 | GO — 0 contributors (`VariantPickerHost.cs:8-12`, `PickerService.cs:14-16`) |
| B12 | Atomic versioned store + redactor | GO — `PickerStore.cs:12,29-89` for global config; `Dash*Id` for per-download; `JournalRedactor.cs` unchanged |
| B13 | Linter classes | GO — F10, no new class |
| B14 | TorrentBuildOrder.Phases | NOTE — no F13-specific phase row; generic Phase 4 band F12-F17 |
| B15 | AT-01 / exact hint / AT-13 | GO — verbatim, no rebind |
| **B16** | **Test harness; TRX baseline** | GO for Task091 pins; **+35 pre-existing disclosed** (see "Counts arithmetic") |
| B17 | Governance verbatim | GO — AD-82-02 / GOV-83-03 / GOV-85-03 carried |
| B18 | 0.88-0.90 patterns | GO — mirrored |
| B19 | Encoding integrity | CLEAN |

Conflict rule honored: six contradictions at binding → six CRs before code → six APPROVED amendments; no parallel pipeline, no new muxer/probe, no mid-download switching, no new polling loop.

## §5 pins (55 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task091VariantPickerTests.cs` (41 unit), **I** = `Task091IntegrationTests.cs` (14 integration). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{07,10,13,16,19,22,25,28,31,34,37,40,43,46}`. Duplicate frozen pin name `Picker_NoNewMuxerProbe` at R-91-30 and R-91-51 is covered by one method (`U:279`); the R-91-28 method name exists in both files (`U:263`, `I:139`, counted integration per frozen set). 55/55 PASS; 41/14 split; 0 missing; 0 duplicate ID. Source-comment drift at `U:327` (says R-91-37, method is R-91-38) disclosed, source not edited.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** · **5 REAL-ENGINE PASS** (DP-07..11, `integration/Q91-engine-proofs.json` overall PASS) · **9 API PASS**. Totals 6/5/9 = 20. DP-07 (GOV-83-03/G13) load-bearing shipped proof: File Info publisher, real DASH+HLS streams, row Paused/IsHeld before selection, persisted Dash*Id, hold released + row started after selection. Earlier gaps closed across four verification iterations. DP-11 is **PASS (QUALIFIED)** (existing audio-only path reused; F13 extraction toggle inert). Test-mode-only `--smoke-picker-*` trigger disclosed in `build/dp-matrix.md`.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (PENDING).** Claim: variant selection is user-initiated only; no automatic selection; no mid-download switching; audio extraction reuses the existing path. `expected_failure_class: automatic_variant_selection` (secondary `mid_download_switching`, `new_muxer_implemented`). `manual_check`: R-91-19/22/23/30 pins + two discriminating cases — (a) picker enabled with no user interaction ⇒ existing behavior, no automatic selection; (b) audio extraction uses the existing audio-only path, no new muxer/probe.
- **Post-run — wiring and integration (TO BE FILED).** Claim: the picker is instantiated and subscribed in the shipped app; variant selection drives the existing streaming pipeline; no new polling loop. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `pipeline_not_driven`). `manual_check`: DP-07 (shipped composition root + real pipeline integration), DP-17 (0 background polling). A harness-only trace does not satisfy this exchange (G13); DP-07 is now PASS with shipped runtime evidence.

## §9 bounded stress

- **S1** (`integration/Q91-stress-S1.json`, 200 download starts with picker enabled + user selections): `starts=200, picker_shown=200, selections=200, journal_shown=200, background_polling=0` → **PASS**.
- **S2** (`integration/Q91-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, settle_events=1, journal_config_changed=1, debounce_ms=250` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-91-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F13 guards — user-initiated only, no automatic selection, no mid-download switching, metadata-only read-only helper, no new muxer/probe, no polling, `DashTextId` reuse, default behavior unchanged, 0 C1, production root/dispose. All PASS at the evidenced level. **Disclosed gaps (previously open, now closed except two):** the AD-91-05 eager-start gap was closed by `Held: pickerPending` + unconditional hold release (DP-07 PASS); the File Info publisher is now proven at runtime. Remaining disclosed limits: F13 extraction toggle inert; HLS subtitles sidecar-only; DASH audio language/label not claimed (AD-91-01). No gap silently accepted.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive **byte-level** scan over `docs/evidence/TASK-0.91/`, excluding the two scan artifacts themselves, using `JournalRedactor` (`JournalRedactor.cs:13-25,27-61`) secret-key families plus transport-credential shapes (P1…P6, ≥6-char value). Result: **zero credential hits**; per-pattern P1=0 P2=0 P3=0 P4=0 P5=0 P6=0; no literal secret values reproduced. Exact file/byte counts and pattern list are archived in the two artifacts. Pinned by R-91-47 (`U:382`).

## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2429 (0.90) | +35 pre-existing owner work + 55 Task091 (41 U + 14 I) | **2519** | 2519 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Critical arithmetic note:** spec AD-91-04 projected post-0.91 Core **2484 = 2429 + 55**. Actual Core = **2519 = 2429 + 35 pre-existing + 55 Task091**. The +35 are non-Task091 CloudStorage/Ipfs tests introduced by owner work between 0.90 and 0.91 (`CloudStorageResolverTests.cs` mtime 16:44:26: 10 `[Fact]` + 2 `[Theory]` → 24 distinct names; `IpfsGatewayResolverTests.cs` mtime 17:07:46: 2 `[Fact]` + 2 `[Theory]` → 11 distinct names). TRX name-set diff = **+90 added (55 Task091 + 35 pre-existing) / 0 removed**; zero baseline tests lost. The +35 are **pre-existing owner work and are not to be deleted** — the same benign class as 0.86's +5. Recorded identically in `binding-table.md` B16 and `build/pin-manifest.md`.

TRX counters: Core `<Counters total="2519" executed="2519" passed="2519" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; VariantPicker `testName` count 55 = 41 U + 14 I, all Passed. Sources: `build/TASK-091-core.trx` (SHA256 `E56C158D801813627382A690047D68BDD90B3AE331EB13210563304C09703B07`), `build/TASK-091-installer.trx` (SHA256 `D67FA8DB3D4B03269DADA5F083925CABFAF12FE10E42C8956A809596CEBF1E5D`), baseline `docs/evidence/TASK-0.90/build/TASK-090-core.trx`.

## Environment

Windows; TRX counters as above; bundled aria2/yt-dlp unchanged. Disposable test profiles only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation in a disposable profile from an alternate build output to avoid engine-run file locks (disclosed in `deskpet/UI-DP-OBSERVATIONS.md:3`). Engine smoke runs use a Release build of repository source compiled to a temp `-o` output (`%TEMP%\opencode\q91-shipped\Gannet.Shell.exe`) because user-owned processes held in-place file locks; no process not started by the harness was stopped. Real locally-served DASH MPD / HLS playlist over loopback HTTP (SHAs in `Q91-engine-proofs.json`); media segment bytes synthetic (disclosed). No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-91-01 DEFERRED-BY-OWNER; CR-91-01..06 APPROVED → AD-91-01..06; GOV-91-01/02 NOTE; GOV-83-03/85-03 held; carried RES-90-01 / 89-01 / 88-01 / 87-01 / 86-01 / 85-01 / 84-01 / 84-05 / 84-06 and R records; 0.82–0.90 owner-acceptance-pending; F13/PANEL-VARIANT-PICKER legend allocation; arithmetic residual; AD-91-05 implementation-gap residual; duplicate pin name + source-comment drift disclosed.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G13 (production composition root via DP-07) is PASS with shipped runtime evidence — real streams, File Info publisher, held row before selection, persisted selection, hold released + row started after. DP-11 qualified. No gate self-accepted.

## Records

- `binding-table.md` — B1–B19 with file+line, shape, full SHA256; load-bearing capability verdicts; §0.5 self-audit; critical arithmetic note.
- `build/pin-manifest.md` — 55 rows with method + file:line; count verification; +35 disclosure.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan.
- `CR-91-01.md`…`CR-91-06.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `deskpet/DP-91-01..11/`, `integration/Q91-stress-S1.json`, `Q91-stress-S2.json`, `Q91-engine-proofs.json`, `build/TASK-091-core.trx`, `TASK-091-installer.trx`, `build/encoding-scan.txt`.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
