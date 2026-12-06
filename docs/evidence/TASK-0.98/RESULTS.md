# TASK 0.98 — Final System Soak Integration (Concluding Validation) — evidence & report

> **Load-bearing scope:** 0.98 IS the final system soak — **soak posture EXECUTED**, its own obligation satisfied by execution, not deferred again (spec §6/§9, B17). It is **validation integration over the real shipped app and disposable `--test-mode --test-profile` profiles**, aggregating and discharging RES-82-01 through RES-97-01 at the **aggregate final-soak execution level**; RES-97-02 (native OS toast) is **EXPLICITLY EXCLUDED for owner decision**, never a matrix row. Feature ID **F28** (title+namespace+task anchored, free in both namespaces) with `PANEL-SOAK` allocated. **§0 ACCEPTED v1.0, no CR; v1.1 re-frozen per AD-98-01 (SHA `57457958…2B32`).** **§6 split correct:** declared 6 UI / 6 REAL-ENGINE / 8 API = 20 and enumerated 6/6/8 match exactly (CR-93-04 lesson applied). **TRX diff 0.97→v11 is +73 added / 11 removed (net +62) — NOT "+49/0"**: 49 Task098 pins + 24 owner additions (15 UiMode + 9 later owner tests) − 11 UiMode removals. Name-by-name −11→successor mapping in `build/trx-name-diff.md`; +9 late owner tests disclosed below.

> **Reviewer hold → AD-98-01 (2026-11-23):** the blanket "all 16 DISCHARGED" claim was held; `CR-98-01` APPROVED Option 1, v1.1 re-frozen, 16 distinct named feature-exercising segments built and re-run. Re-measured authoritative dispositions: **16 DISCHARGED / 0 PARTIAL**, each row reasoned from its own anchor readback (`build/res-per-obligation-linkage.md`, `integration/v11/res-disposition-matrix-v11.json`). Raw v1.0 witness retained unaltered. RES-97-02 excluded.

## Status line

**IN PROGRESS — §7 / §10 pending reviewer adjudication. No reviewer verdict has been issued; no self-acceptance; owner acceptance pending.** (Status corrected 2026-11-23: an earlier status line pre-attributed COMPLETE / "§7 2/2 CONFIRMED" / "PHASE COMPLETE" to the reviewer; withdrawn because those verdicts were not issued in the authoritative review channel. See `qwen/final-classification.txt` and `qwen/s7-exchanges.txt` placeholders.) Spec **v1.1 re-frozen** (SHA `57457958AD54B73D66CD472C3296EA7432628E7D63A096C6A3BC193B3F052B32`, 21,924 B / 21,489 chars; CR-98-01 APPROVED Option 1 / AD-98-01; v1.0 SHA `00995096…2895` retained). **50 pins / 49 distinct methods** (37 unit-file `Task098SoakIntegrationTests.cs` + 12 integration-file `Task098IntegrationTests.cs`; 50 pins via one disclosed shared method `Soak_NoNewValidationEngine` (`U:758`) covering R-98-18 + R-98-45), frozen split 36 unit / 14 integration, all PASS. Core **2975/2975** = 2913 baseline + 49 Task098 + 24 owner additions (15 UiMode + 9 late owner) − 11 UiMode removals (net +62); Installer **4/4**, Release **0/0**; TRX diff 0.97→v11 **+73 added / 11 removed** (owner churn + late owner tests, NOT Task098 deletions). Stress S1 **200 events → 200 processed, 16-row matrix, all DISCHARGED, RES-97-02 excluded, 0 polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING reviewer adjudication** (submissions filed; no reviewer decision issued). **DP package: 20/20 PASS** — 6 UI per DeskPet foreground UIA + OCR, 6 REAL-ENGINE per `integration/Q98-engine-proofs.json` (overall `PROVEN`, 6/6, qualifier `shipped`, DP-11 **scoped**), 8 API per pins/stress/scan (all packages landed during filing). **Final soak: EXECUTED** — real shipped `Gannet.Shell.exe`, both bounds with readback, 16-row aggregate matrix, production SHA byte-identical. **Per-RES dispositions RE-MEASURED v1.1: 16 DISCHARGED / 0 PARTIAL (each row from its own named anchor readback), RES-97-02 excluded (owner decision, not waived) — `integration/v11/res-disposition-matrix-v11.json`, `build/res-per-obligation-linkage.md`.** Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — zero credential hits. G1–G15: **15/15 PASS** (G2 scoped per DP-11 honest_limit; G13 shipped-runtime PASS per DP-07 PROVEN).

## Freeze

- Spec **v1.1 (authoritative, re-frozen per AD-98-01 / CR-98-01 APPROVED Option 1)**: SHA256 `57457958AD54B73D66CD472C3296EA7432628E7D63A096C6A3BC193B3F052B32`, 21,924 B / 21,489 chars. v1.0 initial freeze SHA `00995096…2895` (19,774 B / 19,359 chars) retained in `spec-freeze.txt`. Amendment A-98-01 applied: §2.4 clarified so DISCHARGED requires a distinct named feature-exercising evidence anchor per obligation; a shared generic loop is PARTIAL (`aggregate_soak_only`); `BuildMatrix` writes per-RES reasons from each row's own segment. Restates frozen §1.1 intent, not a scope change. Self-audit unchanged: §5 = 50 pins, §6 = 20 DPs (6/6/8 declared == enumerated). Encoding CLEAN. CR-98-01 APPROVED record: `build/cr-98-01-adjudication.md`. End marker "End of TASK-0.98-SPEC v1.1." present.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (line 35), 0 substantive hits; 0 control bytes. B19 PASS.
- F28 legend maintenance: the F28 row + `PANEL-SOAK` allocation were added to `docs/engineering/FEATURE-ID-LEGEND.md` (`:29`, `:74`) per B1 after the binding pass. F28 free in both legend namespaces (F27 last allocated; F16/F18 occupied both, F17 namespace B); no collision.
- Model note: no model-switch event recorded for 0.98 in this bundle.

## §0 binding pass (B1–B19)

Full table with file+line, confirmed shape and verdict: `binding-table.md`; key source SHA256: `build/binding-hashes.txt`. Spec SHA v1.0 `00995096…2895`. No contradictions → no CR. Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F28 row + `PANEL-SOAK` / namespace A | PASS — F28 free in both namespaces; row (`:29`) + `PANEL-SOAK` (`:74`) added; title-anchored |
| B2 | Accumulated deferred-soak obligations RES-82-01…RES-97-01 | PASS — 16 obligations confirmed in task specs §9 and ledgers; real scope, not invented |
| B3 | Soak/harness infrastructure | PASS (generic reference disclosed) — no literal `TestHarness` class; actual harness = 11 shipped `*Smoke.cs` hooks + disposable `--test-mode --test-profile` tooling + real shipped app entry points; reused, no new engine |
| B4 | Bounded soak semantics | PASS — `MaxDurationMinutes` (default 30) + workload completion; no unbounded 24h runs |
| B5 | No new polling in production code | PASS — event-driven/harness-controlled; no Timer added; static scan 0 hits |
| B6 | Real shipped app + disposable profiles only | PASS — real `Gannet.Shell.exe`; production profile SHA byte-identical (before/after) |
| B7 | No fabricated engine/stream/torrent state | PASS — real components; `INJECTED_SOURCE` is a source label, never a tier |
| B8 | Aggregate soak matrix (DISCHARGED/PARTIAL/DEFERRED + reason) | PASS — v1.1 §2.4 clarified; **16 DISCHARGED / 0 PARTIAL** from 16 named per-RES anchors (`integration/v11/res-disposition-matrix-v11.json`); no blanket reason; no per-RES self-acceptance |
| B9 | RES-97-02 excluded | PASS — native OS toast deferred for owner decision; noted only, never a matrix row |
| B10 | PRODUCTION COMPOSITION ROOT (GOV-83-03, mandatory) | PASS — shipped root proven at runtime by DP-07 (`integration/Q98-engine-proofs.json`, overall `PROVEN`, qualifier `shipped`, `HOST_WIRED=true`, anchor `DONE=true`, real shipped `Gannet.Shell.exe` + real soak execution + 16-RES matrix); harness-only is a fail |
| B11 | C1 no contributor | PASS — validation harness; no `ICapContributor`/`GlobalApplier`/caps |
| B12 | Atomic versioned store + JournalRedactor | PASS — `SoakStore` mirrors prior stores; `JournalRedactor` unchanged |
| B13 | Linter classes F10 | PASS — F10 present; no new class |
| B14 | TorrentBuildOrder.Phases | PASS (NOTE — no new phase) |
| B15 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim (pins R-98-37/42/43); new ids only |
| B16 | Test harness / baseline | PASS — baseline Core 2913/2913 + Installer 4/4; v1.1 actual 2975 (diff +73/−11, net +62: 49 Task098 + 24 owner added − 11 owner removed; +9 late owner tests disclosed) |
| B17 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak EXECUTED mandate (0.98 IS the final soak); wiring mandate, self-audit held |
| B18 | 0.82–0.97 patterns | PASS — reused shipped smoke hooks, bounded workloads, new reporting affordance; no new engine |
| B19 | Encoding integrity | CLEAN — 7 hits on definition line 35 only |

Conflict rule honored: no contradiction at binding; no CR; no unbounded run, production profile mutation, fabricated state, C1/hold, lane change, AT-13 rebind or new validation engine.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `src/Gannet.Core.Tests/SoakHarness/Task098SoakIntegrationTests.cs` (37 physical `[Fact]` methods), **I** = `src/Gannet.Core.Tests/SoakHarness/Task098IntegrationTests.cs` (12 physical `[Fact]` methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}` (14). **50/50 pins PASS; 49 distinct methods**; frozen shared method `Soak_NoNewValidationEngine` (`U:758`) covers R-98-18 + R-98-45 — ONE method, disclosed (0.91–0.97 precedent), not deleted. 0 missing, 0 duplicate ID. Tier assigned by frozen §5 set (36 unit / 14 integration), not physical file. Safety cores built first: R-98-08/10/12/18/45/21 — all PASS.

## §6 DP matrix (20 rows)

Full tiers/reasons/verdicts in `build/dp-matrix.md`. Tally: **6 UI PASS** per DeskPet foreground UIA + OCR (`deskpet/UI-DP-OBSERVATIONS.md` + `deskpet/DP-98-01..06/panel.png`) · **6 REAL-ENGINE PASS** per `integration/Q98-engine-proofs.json` (overall `PROVEN`, 6 proven / 0 not-proven, qualifier `shipped`; DP-07 shipped root + real soak execution + 16-RES matrix; **DP-11 PASS is SCOPED** — literal global "production untouched" not claimed, concurrent non-agent journal writes disclosed, hashed files byte-identical and no soak state in production) · **8 API PASS** per pins/stress/scan. Declared 6/6/8 == enumerated 6/6/8. `INJECTED_SOURCE` is a source label, never a tier. **20/20 PASS; no verdict self-accepted — reviewer classification, owner acceptance pending.**

## §7 exchanges (2 required) — PENDING reviewer adjudication

Agent-authored submissions filed at `s7-exchange-submissions.md` (claim / expected_failure_class / manual_check / transcript / journal). No reviewer decision has been issued — `qwen/s7-exchanges.txt` is a PENDING placeholder. Not self-accepted.

- **Exchange 1 — pre-run semantics: SUBMITTED (decision PENDING).** Claim: soak execution is bounded and event-driven; no unbounded runs; no production profile mutation; no new polling in production code; RES-97-02 excluded. `expected_failure_class: unbounded_soak_run` (secondary `production_profile_mutation`, `new_polling_in_production`). `manual_check`: R-98-08/10/12/18/21 pins + two discriminating cases — (a) real shipped exe in disposable profile, both bounds WITH READBACK (A `workload_completed` 200/200; B forced-predicate `duration_reached`, workload NOT reached, elapsed 0.01016 min ≥ 0.01 bound); (b) all soak state confined to disposable profile, 3 hashed production files byte-identical, no soak state in production — with DP-11 scoped disclosure that concurrent non-agent processes wrote the pre-existing production journal (literal global "production untouched" NOT claimed). Full transcript/journal in `s7-exchange-submissions.md`. Reviewer decision: PENDING.
- **Exchange 2 — post-run wiring and integration: SUBMITTED (decision PENDING).** Claim: the soak harness is instantiated and subscribed in the shipped app; soak execution drives existing reporting from real components; aggregate matrix includes all RES-82-01…RES-97-01 with explicit dispositions. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `matrix_incomplete`). `manual_check`: DP-07 (shipped root, `HOST_WIRED=true`, subscriber 1, anchor `DONE=true`, real 16-row matrix — NO harness-only substitution, G13 satisfied), DP-17 (0 background polling, no new validation engine, existing smoke reporting reused). Full transcript/journal in `s7-exchange-submissions.md`. Reviewer decision: PENDING.

## §9 bounded stress — EXECUTED final soak

- **S1** (`integration/Q98-stress-S1.json`, 200 bounded soak events + aggregate 16-RES matrix): `events=200, processed=200, stop_reason=workload_completed, matrix_rows=16, all_discharged=true, res9702_excluded=true, journal_matrix=1, background_polling=0` → **PASS**.
- **S2** (`integration/Q98-stress-S2.json`, 200 rapid config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, debounce_ms=250, settle_events=1, journal_config_changed=1` → **PASS**.
- **Final soak execution** (`integration/shell-soak-smoke-report.json`): real shipped Release `Gannet.Shell.exe`, disposable profile `%TEMP%\Gannet-TestRuns\2733bc5f…`, workload 200 / duration 0.05 min. Run A `workload_completed` 200/200; Run B forced-predicate `duration_reached` 10 events (workload NOT reached) — `BOUNDS_ENFORCED_WITH_READBACK=true`. 16 matrix rows with per-row reasons from 16 named segment anchors (`SEGMENT_COUNT=16`, `SEGMENT_PASSED_COUNT=16`, `MATRIX_DISPOSITION_COUNTS={discharged:16,partial:0,deferred:0}`, `no_blanket_reason=true`); `MATRIX_EXCLUDED_ID=RES-97-02` never a row. `PROD_BYTE_IDENTICAL=true`, `PROD_SENTINEL_PRESENT=false`, `NEW_TIMER_FIELD_COUNT=0`, `SOAK_DELEGATE_SUBSCRIBER_COUNT=1`, shipped SpeedGraph anchor `DONE=true`, `HOST_WIRED=true`.
- **Posture:** 0.98 IS the final soak — obligation **EXECUTED** by this task, not deferred again (spec §6/§9). All 16 obligations discharged via distinct named anchors including a real toast-preference gating segment for RES-97-01; RES-97-02 excluded (owner decision, not waived). No per-RES self-acceptance.

## Guards

`build/guards.md`: AT-01 byte-equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F28 guards — bounded runs (no unbounded 24h), production profile untouched (real before/after SHA-256 readback), no new polling (static scan + smoke counters), no fabricated state (`INJECTED_SOURCE` source label only), RES-97-02 excluded, 16-RES aggregate matrix, existing soak reporting reused (no new validation engine; `TestHarness` generic reference disclosed), default unchanged, F28 title-anchored. All PASS at evidenced source/pin/stress/scan level; production composition root PROVEN at runtime by DP-07 (`integration/Q98-engine-proofs.json`, qualifier `shipped`, real shipped exe + real soak execution + 16-RES matrix). Test-mode `--smoke-soak-report` / `--smoke-soak-workload` (default 200, 1..5000) / `--smoke-soak-duration-min` (default 0.05, 0.01..5.0) switches (`App.xaml.cs:511/512/514`) disclosed, gated on `--test-mode` AND `ProfileRoot.TestModeEnabled` AND `--smoke-soak-report`, inert on normal launches. Production files touched by implementation listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte-level scan over `docs/evidence/TASK-0.98/`, excluding the two scan artifacts themselves (which contain the pattern definitions). Patterns mirror the `JournalRedactor` (`JournalRedactor.cs:13-16,19-25`) secret-key families plus transport-credential and magnet-with-passkey shapes (P1…P6, ≥6-char value, terminated at whitespace/quote/comma/`}`/`&`/`;`). Final scan: **42 files / 4,448,288 B**, **0 credential hits (strict)**, P1=0…P6=0. A loose diagnostic pass produced 24 benign fixture hits, all in the pre-existing `TASK-098-core.trx` baseline test names (22 synthetic 30-hex magnet infohash fixtures + 2 single-digit query-parameter fixture URLs) — classified non-secret in `build/redaction.md`. Pinned by `Soak_JournalRedactionZeroHits` R-98-41 (`U:633`). The `+73/-11` arithmetic and the RES deferrals are test-count/deferral strings, not secrets. **Final v1.1 re-scan:** the 42-file figure was the original §10 bundle scan; after the reviewer hold, v1.1 re-filing and the 16-segment evidence, the final scan covers **54 files / 8,414,147 B — still 0 credential hits**. The verdict is unchanged; the counts reflect the added v1.1 evidence.

## Counts arithmetic

| Suite | Base | Change | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2913 (0.97) | +49 Task098 +24 owner added (15 UiMode +9 late) −11 UiMode removed (net +62) | **2975** | 2975 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Arithmetic note (honest, not "+49/0"):** spec §0/B16 projected baseline 2913 Core + 4 Installer. v1.1 actual Core = **2975**. TRX occurrence name-set diff 0.97→v11 = **+73 added / 11 removed**:

```
+73 added = 49 Task098 methods + 15 UiMode owner additions + 9 late owner additions (7 `TorrentSelectionSummaryHelperTests` + 2 UiMode catalog keys, added to the workspace concurrently at 08:58–09:15 on 2026-11-23, before the 0.98 v1.1 segment file at 09:27 — owner work, not Task098)
-11 removed = 11 UiMode owner-work removals
net +62 ; 2913 + 62 = 2975
```

The **49 Task098 methods** = 37 U-file + 12 I-file; 50 pins via 1 shared method (`Soak_NoNewValidationEngine`, `U:758`). The **15 UiMode additions** = 7 reparameterized `UiModePolicyTests.Parse_…FallsBackToNormal(...)` cases + 8 new `TorrentToolCatalogTests` cases; the **11 UiMode removals** = old `Parse_MissingOrUnknownValue_FallsBackToAll(...)` ×6, `IsSurfaceVisible_TruthTable(... mode: All ...)` ×3, `Serialize_RoundTripsEveryMode(mode: All)` ×1, `AllMode_NeverHidesAnyRegisteredSurface` ×1. All are **non-Task098 owner reparameterization/new tests — NOT Task098 deletions**; net owner churn +4. Zero Task098 pins removed, zero baseline tests lost. Recorded identically in `binding-table.md` B16, `build/pin-manifest.md`, `build/ledger.md`, `build/g1-g15-attestation.md` G10.

TRX counters: Core `<Counters total="2975" executed="2975" passed="2975" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Release 0/0. Sources: `build/TASK-098-core-v11.trx` (SHA `40BF11AB546AEB5034C40E19BDF214C97D3E7BE6C810C763F50A2E5C7349E4B9`), `build/TASK-098-installer-v11.trx` (SHA `0A4963F0A9566D1F53F8B2010F3AF7B6CFC7E5F7FE0DB730811F019DCA8CDC67`), baseline `docs/evidence/TASK-0.97/build/TASK-097-core.trx` (2,913).

## Environment

Windows; TRX counters as above; bundled ffmpeg / aria2 / yt-dlp unchanged. Disposable test profiles only (`--test-mode --test-profile`); production profile's 3 hashed files byte-identical before/after (in-process and externally), no soak state in production (DP-11 scoped disclosure: concurrent non-agent processes wrote the pre-existing production journal inside the window). DeskPet UI observation (`deskpet/UI-DP-OBSERVATIONS.md`, UI DP-01..06 PASS) and REAL-ENGINE engine package (`integration/Q98-engine-proofs.json`, DP-07..12 PASS, qualifier shipped) both landed from the parent / engine agents during filing and are folded into `build/dp-matrix.md` / `build/g1-g15-attestation.md`. No runtime verdict is self-accepted here. No Git operations; no production code changed by this evidence bundle.

## Ledger

`build/ledger.md`: re-measured dispositions **16 DISCHARGED / 0 PARTIAL** per `build/res-per-obligation-linkage.md`; RES-97-02 EXPLICITLY EXCLUDED (owner decision, not waived); **CR-98-01 APPROVED Option 1 / AD-98-01 APPLIED** (16 named segments, v1.1 re-freeze); GOV-98-01/02 NOTE; GOV-83-03/85-03 held; carried R records; tasks 0.82–0.97 owner-acceptance-pending (discharge ≠ self-acceptance); F28/`PANEL-SOAK` allocation; arithmetic +73/−11 with name-by-name −11→successor mapping (`build/trx-name-diff.md`) and +9 late owner tests disclosed; redaction errata cross-referenced; shared pin `Soak_NoNewValidationEngine` disclosed; `TestHarness` generic-reference disclosure.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G2 **PASS (scoped)** per DP-11 honest_limit; G13 **PASS (shipped runtime)** per DP-07 PROVEN — shipped root + real soak execution + 16-RES matrix (real exe build SHA `8068AE07…FA606`, `HOST_WIRED=true`, anchor `DONE=true`). No gate self-accepted.

## Records

- `binding-table.md` — B1–B19 with file+line, shape, verdict; §0.5 self-audit.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +73/−11 diff; shared pin disclosed.
- `build/trx-name-diff.md` — name-by-name −11→successor mapping (6 exact renames + 5 retired-`All`-mode tests → behavioral successors), exact-string TRX extraction, coverage claim stated precisely.
- `build/res-per-obligation-linkage.md` — 16-row per-RES linkage with named anchor + readback; re-measured 16 DISCHARGED / 0 PARTIAL / RES-97-02 excluded; `integration/v11/res-disposition-matrix-v11.json` + `shell-soak-smoke-report.json`.
- `build/cr-98-01.md` + `build/cr-98-01-adjudication.md` — CR-98-01 APPROVED Option 1 / AD-98-01 APPLIED; 16 named segments implemented, re-run and re-measured; no reviewer verdict self-accepted.
- `s7-exchange-submissions.md` — two §7 exchanges (claim / expected_failure_class / manual_check / transcript / journal); decisions PENDING. `qwen/s7-exchanges.txt` + `qwen/final-classification.txt` are PENDING placeholders (pre-attributed verdicts withdrawn).
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan (post-classification re-scan 44 files / 4,457,983 B / 0 hits); `build/encoding-scan.txt` — §0.4 archive; cross-referenced to `docs/evidence/REDACTION-COUNT-ERRATA.md` (see `build/ledger.md`).
- `spec-freeze.txt`, `integration/Q98-stress-S1.json`, `Q98-stress-S2.json`, `integration/shell-integration-disclosure.md`, `integration/shell-soak-smoke-report.json`, `build/TASK-098-core-v11.trx`, `TASK-098-installer.trx`.
- DeskPet UI observation `deskpet/UI-DP-OBSERVATIONS.md` + `deskpet/DP-98-01..06/panel.png` (UI DP-01..06 PASS) + REAL-ENGINE engine package `integration/Q98-engine-proofs.json` + `deskpet/DP-98-07..12/observed.md` + `deskpet/raw/*` (DP-07..12 PASS, qualifier shipped; DP-11 scoped) — all landed from parent / engine agents during filing, folded in, not fabricated; no runtime verdict self-accepted here.

**IN PROGRESS — §7 / §10 pending reviewer adjudication. No reviewer verdict issued; no self-acceptance; owner acceptance pending.**
