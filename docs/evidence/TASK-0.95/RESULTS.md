# TASK 0.95 — Adaptive Responsive Toolbar (Foundation Slice) — evidence & report

> **§6 split correct this task:** declared 6 UI / 6 REAL-ENGINE / 8 API = 20 and enumerated 6/6/8 match exactly (CR-93-04 lesson applied; no split discrepancy, no CR required). Feature ID **F17** — title+namespace+task anchored (namespace A free; namespace B F17 = "Peer / tracker inspector, 0.58" is a different feature — NOTE recorded, **no CR**). CR-95-01 raised at §0 before code → **APPROVED Option 1 → AD-95-01**: size-based responsive toolbar density was found already shipped; 0.95 re-scoped to additive UI integration + proof.

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — no self-acceptance; owner acceptance pending. Spec **v1.1 ACCEPTED at §0** (CR-95-01 before code → AD-95-01 already-shipped re-scope; SHAs v1.0 `BCB56A4D…3282`, v1.1 `CC3205DD…F355` retained in `spec-freeze.txt`). **50 pins / 49 distinct methods** (35 unit `Task095ResponsiveToolbarTests.cs` + 14 integration `Task095IntegrationTests.cs`; 50 pins via one disclosed shared method `Toolbar_NoNewLayoutEngine` covering R-95-19 + R-95-44), frozen split 36 unit / 14 integration, all PASS. Core **2815/2815** = 2766 baseline + 49 Task095 methods (spec projection 2816 = 2766 + 50; the −1 is the disclosed shared method), Installer **4/4**, Release **0/0**; TRX occurrence diff 0.94→0.95 **+49 added (ALL Task095) / 0 removed** — zero non-Task095 additions. Stress S1 **200 SizeChanged + 200 DpiChanged events / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI / 6 REAL-ENGINE (`Q95-engine-proofs.json` overall PASS, 6/6) / 8 API. **Soak: DEFERRED** (RES-95-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — zero credential hits. G1–G15: **15/15 PASS** (G13 shipped-runtime PASS).

## Freeze

- Spec **v1.1 (authoritative, ACCEPTED at §0)**: SHA256 `CC3205DDC167FC6E9FE11E505B3939E8086676DFE1BCD270545D48B28938F355`, 21,356 B / 20,917 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `BCB56A4DD83ABC40C12CE20E1025219EB01BFA8033191E540E81BC7282093282` (19,518 B / 19,102 chars) **retained, not overwritten**; v1.1 re-frozen 2026-11-23 after AD-95-01's already-shipped re-scope. End marker "End of TASK-0.95-SPEC v1.1." present.
- Amendment AD-95-01 (APPROVED by Qwen, 2026-11-23, CR-95-01): §1.1/§2.2/§2.3/§2.5 re-scoped to additive UI integration + proof over the shipped responsive toolbar; R-95-09 and DP-10 reframed as additive `DpiChanged` subscription driving the existing path; §2.5 honest limit added; spec re-frozen v1.1. Governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (recorded as line 34 in the v1.0 freeze; line 36 in v1.1 on disk after AD-95-01's two-line insertion), 0 substantive hits. B18 PASS.
- F17 legend maintenance: the F17 row + `PANEL-TOOLBAR` allocation were added to `docs/engineering/FEATURE-ID-LEGEND.md` **by the parent** after the pins agent found them missing (§0 B1 obligation) — disclosed as normal binding fulfillment, not a test weakening. Pre-code legend SHA in `build/binding-hashes.txt` (`CC46FA40…D8A20`); current SHA `7F1825ACE74C7F5D74915D31BCCA676EDD25DA27E6361485A3615B1F2A32B82A`.
- Model note: no model-switch event recorded for 0.95 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B18)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (pre-code capture). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F17 row + `PANEL-TOOLBAR` / namespace A | PASS (title-anchored) — F17 free in A; occupied in B (Peer / tracker inspector, 0.58, legend `:41`) as a different feature; NOTE recorded, **no CR**. Row + allocation added by parent per B1 (disclosed above) |
| B2 | Existing toolbar infrastructure | PASS (reuse) — ALREADY SHIPPED `SizeChanged → UpdateHeaderResponsiveLayout → ToolbarDensityTier(Full/Compact/IconOnly) → ApplyToolbar` (`MainWindow.xaml.cs:215,1597-1648,2230-2254`); `OnToggleCompactDensity` (`:2106`); `OnCustomizeToolbar` (`:2416`); `CompactDensityMenuItem` + `customize-toolbar` menu. Reused, not reimplemented (AD-95-01) |
| B3 | DPI / monitor topology | PASS after AD-95-01 — SizeChanged shipped; `Window.DpiChanged` available in WPF but not wired; 0.95 adds ONLY an additive subscription calling the existing path — no new layout logic/polling |
| B4 | No new layout engine | PASS — existing WPF layout reused; no `LayoutEngine`/`ToolbarEngine` in new Core sources |
| B5 | No MainWindow.xaml structural rewrite | PASS — additive `PANEL-TOOLBAR-MENU` entry only; existing ids untouched |
| B6 | No new polling loop | PASS — event-driven (`SizeChanged`/`DpiChanged`); no `Timer`/`DispatcherTimer` in F17 sources; stress S1 `background_polling=0` |
| B7 | No rebind of existing AutomationIds (AT-13) | PASS — new ids only; `MainWindow.xaml:472,474` unchanged (pins R-95-22/24/36) |
| B8 | User-initiated density toggle | PASS — `IsUserInitiated` + `RequestDensity` reject `system`/`auto`/blank and master-off/invalid (`ToolbarResponsiveService.cs:41-44,69-84`); no automatic inference |
| **B9** | **PRODUCTION COMPOSITION ROOT (GOV-83-03, mandatory)** | **PASS at source; DP-07 runtime pending** — `SettingsService.cs:195` ctor host instantiation + property `:357` + dispose `:449`; `MainWindow.xaml.cs:215,219` WPF subscriptions + `:2653`/`:9463` density edge + shipped `UpdateHeaderResponsiveLayout/ApplyToolbar`. Constructor/test usage alone NOT a pass |
| B10 | C1 no contributor | PASS — UI integration only; no `ICapContributorProvider`/`GlobalApplier` |
| B11 | Atomic versioned store + JournalRedactor | PASS — `ToolbarStore.cs:47-81` mirrors shipped peers; `JournalRedactor.cs` unchanged |
| B12 | Linter classes F10 | PASS — F10 present; no new class |
| B13 | TorrentBuildOrder.Phases | PASS (NOTE: no new phase) |
| B14 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim (pins R-95-36/41/42) |
| B15 | Test harness / baseline | PASS — baseline Core 2766 + Installer 4 (2766 = 2717 + 49 Task094 methods; diff +49/0, zero new owner tests — carried as pre-existing non-Task095). Post-0.95 expected 2766 + 49 Task095 methods = 2815 |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral, wiring mandate, self-audit held |
| B17 | 0.91–0.94 patterns | PASS — mirrored: additive event integration, proof over shipped path, versioned store, new UI affordance |
| B18 | Encoding integrity | CLEAN — 7 hits on definition line only |

Conflict rule honored: one contradiction at binding (responsive toolbar already shipped; DpiChanged unwired) → one CR before code → APPROVED amendment; no new layout engine, MainWindow rewrite, theme engine, polling loop, AT-13 rebind or C1 contributor.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task095ResponsiveToolbarTests.cs` (35 unit-file methods), **I** = `Task095IntegrationTests.cs` (14 integration-file methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}` (14). **50/50 pins PASS; 49 distinct methods**; frozen shared method `Toolbar_NoNewLayoutEngine` (`U:326`) covers R-95-19 + R-95-44 — ONE method, disclosed, not deleted (0.91/0.92/0.93/0.94 precedent). 0 missing, 0 duplicate ID. Safety cores built first: R-95-10/11 (user-initiated density, no automatic mutation) and R-95-19/44 (reuse existing WPF layout, no new layout engine).

## §6 DP matrix (20 rows)

Full tiers/reasons/verdicts in `build/dp-matrix.md`. Tally: **6 UI PASS** (DeskPet foreground UIA + OCR) · **6 REAL-ENGINE PASS** (`Q95-engine-proofs.json` overall PASS, 6/6: DP-07 shipped runtime with subscriber counts 1/1 and journal size=2/dpi=1; DP-08 density persisted; DP-09 AT-13 no rebind; DP-10 DPI additive path; DP-11 tier Full@1400/Compact@1100/IconOnly@900 + real DeskPet resize; DP-12 no polling unchanged across 3s idle) · **8 API PASS** = 20 (6/6/8). No verdict self-accepted.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified in spec §7 but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (PENDING).** Claim: responsive behavior is event-driven only; no automatic density mutation; no new layout engine; no rewrite of MainWindow.xaml; AT-13 compliance preserved. `expected_failure_class: automatic_density_mutation` (secondary `new_layout_engine`, `mainwindow_rewrite`). `manual_check`: R-95-10/11/19/20/22 pins + two discriminating cases — (a) window resize occurs but no user density toggle ⇒ existing layout adapts via WPF events, no automatic density mutation; (b) existing AutomationIds are preserved, no rebind.
- **Post-run — wiring and integration (PENDING).** Claim: the responsive toolbar logic is instantiated and subscribed in the shipped app; layout adaptation drives existing WPF events; no new polling loop. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `ui_not_driven`). `manual_check`: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).

## §9 bounded stress

- **S1** (`integration/Q95-stress-S1.json`, 200 WPF SizeChanged + 200 DpiChanged events, event-driven, no polling): `size_events=200, dpi_events=200, size_count=200, dpi_count=200, journal_size=200, journal_dpi=200, background_polling=0` → **PASS**.
- **S2** (`integration/Q95-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, debounce_ms=250, settle_events=1, journal_config_changed=1` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-95-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F17 guards — user-initiated density only, no automatic mutation, no new layout engine, no MainWindow rewrite, no theme engine, no polling, no AT-13 rebind, existing customize/toggle/store reuse, default behavior unchanged, F17 title-anchored (namespace-B NOTE, no CR). All PASS at the evidenced source/pin/stress/scan/runtime level. Production composition root / dispose PASS at source and shipped-runtime level (DP-07 PASS). Test-mode `--smoke-toolbar-report` / `--smoke-toolbar-width` / `--smoke-toolbar-density` switches disclosed (`App.xaml.cs:479-483`, gate `:563-570`; `ToolbarResponsiveSmoke.cs`) — event-injection sources, never tiers; inert on normal launches. Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte-level scan over `docs/evidence/TASK-0.95/`, excluding the two scan artifacts, using `JournalRedactor` (`JournalRedactor.cs:13-16,19-25`) secret-key families plus transport-credential and magnet-with-passkey shapes (P1…P6, ≥6-char value, terminated at whitespace/quote/comma/`}`/`&`/`;`). Result: **zero credential hits**. Pinned by `Toolbar_JournalRedactionZeroHits` R-95-40 (`U:542`). The `+49` arithmetic is a test count, not a credential, and is deliberately present.


> **Errata (2026-11-23):** the scan coverage metadata in this bundle was previously quoted as 40 files / 4,525,691 B (TASK-0.93 counts from a mistakenly reused scanner). Correct authoritative coverage: **36 files / 4,827,637 B, 0 credential hits** — re-scanned 2026-11-23 with the same exclusions and pattern families. Substantive verdict unchanged. See docs/evidence/REDACTION-COUNT-ERRATA.md.
## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2766 (0.94) | +49 Task095 methods (50 pins via 1 shared method) | **2815** | 2815 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Arithmetic note:** spec §0/B15 projected post-0.95 Core **2816 = 2766 + 50**. Actual Core = **2815 = 2766 + 49 Task095 methods** (35 U + 14 I; 50 pins via the one disclosed shared method `Toolbar_NoNewLayoutEngine`). TRX occurrence name-set diff 0.94→0.95 = **+49 added (ALL Task095) / 0 removed**, with **0 non-Task095 additions**. Zero baseline tests lost. Recorded identically in `binding-table.md` B15, `build/pin-manifest.md`, `build/ledger.md`.

TRX counters: Core `<Counters total="2815" executed="2815" passed="2815" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Task095 `testName` count 49 = 35 U + 14 I, all Passed. Sources: `build/TASK-095-core.trx` (SHA256 `045F97CB735EE997CDD407DF7B382A069A3265FBC95AF4EC04E9EE188076B574`), `build/TASK-095-installer.trx` (SHA256 `0512BBE6A75D12187D36A3328B915F67BB0A3FBB9F25FE3B617F5CAE09F8D2FA`), baseline `docs/evidence/TASK-0.94/build/TASK-094-core.trx` (SHA256 `EA7E7BD10AD8E84EB75CD2CE4A8B370F3BD99195F7D08F64D8E48B27AD695071`).

## Environment

Windows; TRX counters as above; bundled ffmpeg / aria2 / yt-dlp unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation landed from the parent (`deskpet/UI-DP-OBSERVATIONS.md`, alternate build output `%TEMP%\opencode\r95ui-build` to avoid file locks held by the parallel engine build, disclosed there); the REAL-ENGINE DP package is still being produced by the engine agent — referenced, not fabricated; no runtime DP verdict is self-accepted here. No Git operations; production code unchanged by this evidence bundle (the F17 legend maintenance was performed by the parent as §0 B1 binding fulfillment, disclosed above).

## Ledger

`build/ledger.md`: RES-95-01 DEFERRED-BY-OWNER; CR-95-01 APPROVED → AD-95-01 (already-shipped re-scope); GOV-95-01/02 NOTE; GOV-83-03/85-03 held; carried RES-94-01/93-01/92-01/91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.94 owner-acceptance-pending; F17/PANEL-TOOLBAR allocation (added by parent, B1); arithmetic diff +49/0; shared pin name disclosed; F17 namespace-B NOTE (no CR); AD-95-01 already-shipped re-scope.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS** — G13 shipped-runtime PASS: real Size/DPI events via shipped handlers, subscriber counts 1/1, journal size=2/dpi=1, density unchanged at entry, existing layout path only; DP-11 independent zero-injection physical resize; DP-12 no polling. No gate self-accepted.

## Records

- `binding-table.md` — B1–B18 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +49 diff/no-pre-existing disclosure; shared pin name.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-95-01.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `integration/Q95-stress-S1.json`, `Q95-stress-S2.json`, `build/TASK-095-core.trx`, `TASK-095-installer.trx`.
- DeskPet UI observation `deskpet/UI-DP-OBSERVATIONS.md` (UI DP-01..06 PASS) + `deskpet/DP-95-01..06/panel.png`; engine package — pending from parent/engine agent; referenced, not fabricated.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
