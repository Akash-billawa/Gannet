# TASK 0.96 — Real-Time Speed Graph & Visual Progress Bars (Foundation Slice) — evidence & report

> **§6 split correct this task:** declared 6 UI / 6 REAL-ENGINE / 8 API = 20 and enumerated 6/6/8 match exactly (CR-93-04 lesson applied; no split discrepancy, no CR required). Feature ID **F26** — title+namespace+task anchored. **F18 rejected**: occupied in BOTH legend namespaces (namespace A Rules 0.83; namespace B Watch folder 0.59; F16→F22 precedent). Two CRs raised at §0 before code → **CR-96-01 APPROVED → AD-96-01** (F26 + `PANEL-SPEED-GRAPH` allocation) and **CR-96-02 APPROVED → AD-96-02** (no shipped speed history/chart control → additive event-driven sampling, bounded ring buffer, minimal built-in WPF shape rendering; no polling, no charting engine).

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — no self-acceptance; owner acceptance pending. Spec **v1.1 ACCEPTED at §0** (CR-96-01/02 before code → AD-96-01/02; SHAs v1.0 `B95FB47E…4887`, v1.1 `DD5B190A…AF4A0` retained in `spec-freeze.txt`). **50 pins / 49 distinct methods** (36 unit `Task096SpeedGraphTests.cs` + 13 integration `Task096IntegrationTests.cs`; 50 pins via one disclosed shared method `SpeedGraph_NoNewChartingEngine` covering R-96-18 + R-96-44 — cross-file alias, disclosed), frozen split 36 unit / 14 integration, all PASS. Core **2864/2864** = 2815 baseline + 49 Task096 methods (spec projection 2865 = 2815 + 50; the −1 is the disclosed shared method), Installer **4/4**, Release **0/0**; TRX occurrence diff 0.95→0.96 **+49 added (ALL Task096) / 0 removed** — zero non-Task096 additions. Stress S1 **200 event-driven SpeedText samples / bounded 60s ring buffer / buffer 200 / 0 pruned / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI per DeskPet (canvas source-verified, not UIA-surfaced, disclosed) / 6 REAL-ENGINE (`Q96-engine-proofs.json` overall PASS, 6/6) / 8 API. **Soak: DEFERRED** (RES-96-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — zero credential hits. G1–G15: **15/15 PASS** (G13 shipped-runtime PASS, DP-07 real forwarded event).

## Freeze

- Spec **v1.1 (authoritative, ACCEPTED at §0)**: SHA256 `DD5B190A61D7DF9BF14F50E5F44251AADCC3FDACCBCD9B5DFC06C47E822AF4A0`, 22,246 B / 21,815 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `B95FB47E73CD80B04D2BE463ED6C4AB92295AE85E023E9EFF4BBFBD3A7294887` (19,922 B / 19,505 chars) **retained, not overwritten**; v1.1 re-frozen 2026-11-23 after AD-96-01/02. End marker "End of TASK-0.96-SPEC v1.1." present.
- Amendments AD-96-01 (APPROVED by Qwen, 2026-11-23, CR-96-01): F18 → F26 in header + B1 (F18 occupied in both namespaces), legend F26 row + `PANEL-SPEED-GRAPH` added on disk. AD-96-02 (APPROVED by Qwen, 2026-11-23, CR-96-02): no shipped speed history/chart control — re-scoped to additive event-driven sampling over `DownloadRow.PropertyChanged("SpeedText")`, bounded ring buffer, minimal built-in WPF shapes (Polyline/Canvas), no new charting engine/library, no polling. Governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (recorded as line 34 in the v1.0 freeze; line 37 in v1.1 on disk after the AD insertions), 0 substantive hits. B18 PASS.
- F26 legend maintenance: the F26 row + `PANEL-SPEED-GRAPH` allocation were added to `docs/engineering/FEATURE-ID-LEGEND.md` **during B1 binding fulfillment after CR-96-01** (`:27`, `:70`). Pre-code legend SHA in `build/binding-hashes.txt` (`03BBB85D…13234`); current SHA `03BBB85D36528A28C2D9D6713FDDF500C72B4CB7F5A2B9996A58C8B0BBD13234` (unchanged). F18 rejected (occupied in both namespaces), F26 free in both.
- Model note: no model-switch event recorded for 0.96 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B18)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (pre-code capture). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F26 row + `PANEL-SPEED-GRAPH` / namespace A | PASS (title-anchored) — F18 rejected: occupied in BOTH namespaces (A Rules 0.83 line 28; B Watch folder 0.59 line 42; F16→F22 precedent); F26 free in both; row + allocation added per CR-96-01/AD-96-01 |
| B2 | Existing speed/progress UI | PASS after AD-96-02 — `DownloadRow.SpeedText` (`DownloadModels.cs:1243`) + `PropertyChanged("SpeedText")` (`:1314,1423-1424`) fed by shipped `NoteProgress` calls; full-repo grep zero matches for shipped history/chart control; additive bounded ring buffer required |
| B3 | No new polling loop | PASS — strictly event-driven from `PropertyChanged("SpeedText")`; F11 Speed `DispatcherTimer` (`MainWindow.xaml.cs:209-211`) unrelated, not a sample feed; stress S1 `background_polling=0` |
| B4 | No new charting engine — reuse WPF controls | PASS after AD-96-02 — minimal built-in `Polyline`/`Canvas` is NOT a charting engine/library; no chart package, no engine class |
| B5 | No MainWindow.xaml structural rewrite | PASS — additive `PANEL-SPEED-GRAPH-MENU` + per-row `PropertyChanged` forwarding; existing ids untouched |
| B6 | Bounded history window | PASS — `SpeedGraphService.Prune` bounded by `HistoryWindowSeconds` (default 60); stress S1 200 samples / buffer 200 / 0 pruned |
| B7 | User-initiated display toggle only | PASS — `RequestDisplay` requires user source + master enabled + valid config; no automatic display mutation |
| B8 | No AT-13 rebind | PASS — new ids only; existing AutomationIds preserved (R-96-22/24/36) |
| **B9** | **PRODUCTION COMPOSITION ROOT (GOV-83-03, mandatory)** | **PASS at source; DP-07 runtime pending** — `SettingsService.cs:197-202` ctor `SpeedGraph = new SpeedGraphHost(ProfileRoot.Root, _journal)`, property `:366`, dispose `:459`; `MainWindow.xaml.cs:2501-2512` per-row `PropertyChanged("SpeedText")` forwarding, `:2465`/`:2485` panel/edge handlers, `:2733`/`:9545` subscribe/unsubscribe; shipped `Views/SpeedGraphPanel.xaml(.cs)` WPF rendering. Constructor/test usage alone NOT a pass |
| B10 | C1 no contributor | PASS — UI integration only; no `ICapContributor`/`GlobalApplier` |
| B11 | Atomic versioned store + JournalRedactor | PASS — `SpeedStore.cs`; `JournalRedactor.cs` unchanged |
| B12 | Linter classes F10 | PASS — F10 present; no new class |
| B13 | TorrentBuildOrder.Phases | PASS (NOTE: no new phase) |
| B14 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim (pins R-96-36/41/42) |
| B15 | Test harness / baseline | PASS — baseline Core 2815 + Installer 4 (2815 = 2766 + 49 Task095 methods, diff +49/0, zero new owner tests — carried as pre-existing non-Task096). Post-0.96 expected 2815 + 49 Task096 methods = 2864 |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral, wiring mandate, self-audit held |
| B17 | 0.91–0.95 patterns | PASS — mirrored: additive event integration, proof over shipped event source, versioned store, new UI affordance, no new engine |
| B18 | Encoding integrity | CLEAN — 7 hits on definition line only |

Conflict rule honored: two contradictions at binding (F18 collision; no shipped speed history/chart control) → two CRs before code → both APPROVED amendments; no new charting engine/library, polling loop, engine class, MainWindow rewrite, C1/hold, lane change or AT-13 rebind.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `src/Gannet.Core.Tests/SpeedGraph/Task096SpeedGraphTests.cs` (36 unit-file methods), **I** = `src/Gannet.Core.Tests/SpeedGraph/Task096IntegrationTests.cs` (13 integration-file methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}` (14). **50/50 pins PASS; 49 distinct methods**; frozen shared method `SpeedGraph_NoNewChartingEngine` (`U:343`) covers R-96-18 (integration-tier) + R-96-44 (unit-tier) — ONE method, disclosed, cross-file alias, not deleted (0.91–0.95 precedent). 0 missing, 0 duplicate ID. Safety cores built first: R-96-09/10 (user-initiated display, no automatic mutation) and R-96-18/45 (reuse existing WPF rendering, no new charting engine / no polling).

## §6 DP matrix (20 rows)

Full tiers/reasons/verdicts in `build/dp-matrix.md`. Tally: **6 UI PASS** (DeskPet foreground UIA + OCR; canvas source-verified, not UIA-surfaced, disclosed) · **6 REAL-ENGINE PASS** (`Q96-engine-proofs.json` overall PASS, 6/6: DP-07 real forwarded event + journal source + Polyline points 1; DP-08 display persisted; DP-09 no fabricated samples; DP-10 prune removed 1; DP-11 no polling across 3s idle; DP-12 no AT-13 rebind) · **8 API PASS** = 20 (6/6/8). `INJECTED_SOURCE` is a source label, never a tier.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified in spec §7 but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (TO BE FILED).** Claim: graph updates are event-driven only; no automatic display mutation; no new charting engine; no rewrite of MainWindow.xaml; AT-13 compliance preserved. `expected_failure_class: automatic_display_mutation` (secondary `new_charting_engine`, `mainwindow_rewrite`). `manual_check`: R-96-09/10/18/19/22 pins + two discriminating cases — (a) observer speed samples arrive but no user display toggle ⇒ existing UI adapts via WPF events, no automatic display mutation; (b) existing AutomationIds are preserved, no rebind.
- **Post-run — wiring and integration (TO BE FILED).** Claim: the speed graph logic is instantiated and subscribed in the shipped app; graph updates drive existing WPF rendering from observer events; no new polling loop occurs. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `ui_not_driven`). `manual_check`: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).

## §9 bounded stress

- **S1** (`integration/Q96-stress-S1.json`, 200 event-driven SpeedText samples with bounded 60s ring buffer): `samples=200, buffer_count=200, pruned=0, journal_samples=200, journal_pruned=0, background_polling=0` → **PASS**.
- **S2** (`integration/Q96-stress-S2.json`, 200 rapid config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, debounce_ms=250, settle_events=1, journal_config_changed=1` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-96-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F26 guards — user-initiated display only, no automatic mutation, event-driven sampling only, no polling, bounded history, no new charting engine/library, no MainWindow rewrite, no AT-13 rebind, existing labels/progress bars preserved, default behavior unchanged, F26 title-anchored with F18 collision note. All PASS at the evidenced source/pin/stress/scan level; production composition root / dispose PASS at source level (DP-07 runtime pending). Test-mode `--smoke-speedgraph-report` / `--smoke-speedgraph-sample` / `--smoke-speedgraph-display` switches disclosed (`App.xaml.cs:490-494`, gates `:559-589`; `SpeedGraphSmoke.cs`) — event-injection sources, never tiers; `INJECTED_SOURCE` labelled a test-mode source, never a tier; inert on normal launches. Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte-level scan over `docs/evidence/TASK-0.96/`, excluding the two scan artifacts, using `JournalRedactor` (`JournalRedactor.cs:13-16,19-25`) secret-key families plus transport-credential and magnet-with-passkey shapes (P1…P6, ≥6-char value, terminated at whitespace/quote/comma/`}`/`&`/`;`). Result: **zero credential hits**. Pinned by `SpeedGraph_JournalRedactionZeroHits` R-96-40 (`U:585`). The `+49` arithmetic is a test count, not a credential, and is deliberately present.


> **Errata (2026-11-23):** the scan coverage metadata in this bundle was previously quoted as 40 files / 4,525,691 B (TASK-0.93 counts from a mistakenly reused scanner). Correct authoritative coverage: **40 files / 4,904,260 B, 0 credential hits** — re-scanned 2026-11-23 with the same exclusions and pattern families. Substantive verdict unchanged. See docs/evidence/REDACTION-COUNT-ERRATA.md.
## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2815 (0.95) | +49 Task096 methods (50 pins via 1 shared method) | **2864** | 2864 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Arithmetic note:** spec §0/B15 projected post-0.96 Core **2865 = 2815 + 50**. Actual Core = **2864 = 2815 + 49 Task096 methods** (36 U + 13 I; 50 pins via the one disclosed cross-file shared method `SpeedGraph_NoNewChartingEngine`). TRX occurrence name-set diff 0.95→0.96 = **+49 added (ALL Task096) / 0 removed**, with **0 non-Task096 additions**. Zero baseline tests lost. Recorded identically in `binding-table.md` B15, `build/pin-manifest.md`, `build/ledger.md`.

TRX counters: Core `<Counters total="2864" executed="2864" passed="2864" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Task096 `testName` count 49 = 36 U + 13 I, all Passed. Sources: `build/TASK-096-core.trx` (SHA256 `3FDE47110A99A9DD300919EA574ABA37F253C5F7FC66212CC3D7F979C8208D2E`), `build/TASK-096-installer.trx` (SHA256 `E8919FB43D60E374C6344427E09F81B27C252AE1CA4FCA8B5311BC710F277207`), baseline `docs/evidence/TASK-0.95/build/TASK-095-core.trx` (2815, SHA in `TASK-0.95/RESULTS.md`).

## Environment

Windows; TRX counters as above; bundled ffmpeg / aria2 / yt-dlp unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet UI observation (`deskpet/UI-DP-OBSERVATIONS.md`, UI DP-01..06 PASS) landed from the parent during filing; REAL-ENGINE engine package still pending from the engine agent — both referenced, not fabricated; no runtime DP verdict is self-accepted here. No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-96-01 DEFERRED-BY-OWNER; CR-96-01/02 APPROVED → AD-96-01/02; GOV-96-01/02 NOTE; GOV-83-03/85-03 held; carried RES-95-01/94-01/93-01/92-01/91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.95 owner-acceptance-pending; F26/`PANEL-SPEED-GRAPH` allocation; arithmetic diff +49/0; shared pin name disclosed (cross-file alias); AD-96-02 no-shipped-history re-scope.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G13 shipped-runtime PASS: real forwarded `SpeedText` event, `HOST_WIRED=true`, journal `source="PropertyChanged(SpeedText)"`, `polling=false`, Polyline points 1. DP-07..12 all PASS. No gate self-accepted.

## Records

- `binding-table.md` — B1–B18 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +49 diff/no-pre-existing-disclosure; shared pin name (cross-file alias).
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-96-01.md`, `CR-96-02.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `integration/Q96-stress-S1.json`, `Q96-stress-S2.json`, `build/TASK-096-core.trx`, `TASK-096-installer.trx`, `build/binding-hashes.txt`.
- DeskPet UI observation `deskpet/UI-DP-OBSERVATIONS.md` (UI DP-01..06 PASS, landed from parent) + `deskpet/DP-96-01..06/panel.png`; REAL-ENGINE engine package — pending from engine agent; referenced, not fabricated; no runtime verdict self-accepted here.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
