# TASK 0.94 — F22 Site Grabber Recursive Crawler (Foundation Slice) — evidence & report

> **§6 split correct this task:** declared 6 UI / 6 REAL-ENGINE / 8 API = 20 and enumerated 6/6/8 match exactly (CR-93-04 lesson applied; no split discrepancy, no CR required). Feature ID **F22**, not bare F16 — CR-94-01 raised at §0 before code, APPROVED → AD-94-01 (F16 occupied in both legend namespaces per §C note #1; F22 free in both).

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — no self-acceptance; owner acceptance pending. Spec **v1.1 ACCEPTED at §0** (CR-94-01 before code → AD-94-01 F22 allocation; SHAs v1.0 `5E1E1549…5AE1`, v1.1 `4C926A90…3515` retained in `spec-freeze.txt`). **50 pins / 49 distinct methods** (36 unit `Task094SiteGrabberTests.cs` + 13 integration `Task094IntegrationTests.cs`; 50 pins via one disclosed shared method `Grabber_NoNewCrawlerEngine` covering R-94-19 + R-94-45), frozen split 36 unit / 14 integration, all PASS. Core **2766/2766** = 2717 baseline + 49 Task094 methods (spec projection 2767 = 2717 + 50; the −1 is the disclosed shared method), Installer **4/4**, Release **0/0**; TRX occurrence diff 0.93→0.94 **+49 added (ALL Task094) / 0 removed** — no new pre-existing owner tests this time. Stress S1 **200 started / 200 stopped / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI / 6 REAL-ENGINE (`Q94-engine-proofs.json` overall PASS, 6/6) / 8 API (6/6/8). **Soak: DEFERRED** (RES-94-01, AD-82-02, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — zero credential hits at the ≥6-char threshold. G1–G15: 15/15 PASS (G13 shipped-runtime PASS).

## Freeze

- Spec **v1.1 (authoritative, ACCEPTED at §0)**: SHA256 `4C926A905B047C75592BDF5F138736EF2F60F869C3E99F06F6A9E6CC46743515`, 19,963 B / 19,529 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `5E1E1549532F4250A9E6502B858CB07F5DFA20615BA032F9FF7B1EB3D8745AE1` (19,215 B / 18,789 chars) **retained, not overwritten**; v1.1 re-frozen 2026-11-23 after AD-94-01. End marker "End of TASK-0.94-SPEC v1.1." present.
- Amendment AD-94-01 (APPROVED by Qwen, 2026-11-23, CR-94-01): F16 → F22 in header + B1; legend namespace-A F22 row + `PANEL-GRABBER` allocation added on disk. Governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (recorded as line 36 in the v1.0 freeze; line 38 in v1.1 on disk after AD-94-01's two-line insertion), 0 substantive hits.
- Model note: no model-switch event recorded for 0.94 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B20)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (v1.0 capture; legend + spec hashes post-AD). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F22 row / `PANEL-GRABBER` / namespace A | PASS after AD-94-01 — title-anchored, new id, no rebind; F16 rejected (occupied in both namespaces, §C note #1); F22 free in both |
| B2 | Existing site-grabber infrastructure | PASS — shipped `GrabberCrawler` is a real engine (breadth-first; depth counters `GrabberCrawler.cs:251-271,431-448`; `MaxPages` 1000 / `MaxFiles` 10000 `GrabberModels.cs:65-66`); `GrabberProjectStore` persists results; no new engine |
| B3 | Recursive depth/breadth bounds | PASS — depth via 2 level counters; breadth-equivalent via MaxPages/MaxFiles |
| B4 | robots.txt / scope rules | PASS — `RespectRobots` + `RobotsAllowedAsync` + `/robots.txt` fetch/parse (`GrabberCrawler.cs:23,632-666`); same-domain `IsCurrentSite` (`:783`) |
| B5 | No new polling loop | PASS — event-driven; no `Timer`/`DispatcherTimer` in new sources; stress S1 polling 0 |
| B6 | No new muxer/probe | PASS — output via existing download pipeline |
| B7 | No mid-crawl mutation | PASS — one-shot scope per request, no post-start scope change |
| B8 | Per-crawl state persistence | PASS — `GrabberUiStore` versioned + shipped `GrabberProjectStore`; no new schema field |
| B9 | Observer narrow keys | PASS — no new bitfield/getPeers/background poll |
| B10 | No automatic crawling | PASS — user source + master + valid config + valid scope required |
| **B11** | **PRODUCTION COMPOSITION ROOT (GOV-83-03, mandatory)** | **PASS at source; DP-07 runtime pending** — `SettingsService.cs` ctor + new `GrabberUiHost`; `MainWindow` subscription to `GrabberCrawlRequested`; shipped `GrabberCrawler.CrawlAsync` + `AddDownloadAsync`. Constructor/test usage alone NOT a pass |
| B12 | C1 no contributor | PASS — UI integration only; no `ICapContributor`/`GlobalApplier` |
| B13 | Atomic versioned store + JournalRedactor | PASS — `GrabberUiStore.cs` mirrors `DvrStore.cs`; redactor reused |
| B14 | Linter classes F10 | PASS — no new class |
| B15 | TorrentBuildOrder.Phases | NOTE — no new phase |
| B16 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim, new ids only, no rebind (pins R-94-37/42/43) |
| B17 | Test harness / baseline | PASS — baseline Core 2717 + Installer 4; post-0.94 2717 + 49 = 2766 (+49 diff, all Task094) |
| B18 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral, wiring mandate, self-audit held |
| B19 | 0.91/0.92/0.93 patterns | PASS — mirrored (user-intent recording, shipped engine reuse, versioned store, new UI affordance) |
| B20 | Encoding integrity | CLEAN — 7 hits on definition line only |

Conflict rule honored: one contradiction at binding (F16 collision) → one CR before code → APPROVED amendment; no parallel crawler engine, no new download path, no polling loop, no muxer/probe, no schema field.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `Task094SiteGrabberTests.cs` (36 unit-file methods), **I** = `Task094IntegrationTests.cs` (13 integration-file methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}` (14). **50/50 pins PASS; 49 distinct methods**; frozen shared method `Grabber_NoNewCrawlerEngine` (`U:298`) covers R-94-19 (unit pin) + R-94-45 (integration pin) — ONE method, disclosed, not deleted (0.91/0.92/0.93 precedent). 0 missing, 0 duplicate ID. Safety cores built first: R-94-09/10 and R-94-16/17/19/45.

## §6 DP matrix (20 rows)

Full tiers/reasons/artifacts in `build/dp-matrix.md`. Tally: **6 UI PASS** · **6 REAL-ENGINE PASS** (`Q94-engine-proofs.json` overall PASS, 6/6) · **8 API PASS** = 20 (6/6/8). DP-07 (GOV-83-03/G13) load-bearing shipped proof PASS: runtime static-edge dispatch (`EDGE_DISPATCH_SUBSCRIBERS=1`), real site, real crawl via shipped `GrabberCrawler`, 7 normal-file rows, journal `grabber.crawl_started`, no auto-crawl/polling. DP-10 depth/breadth bounds proven (depth-4 GET=0; `Truncated=true` with 2 pages/2 files), DP-12 robots.txt disallowed paths zero GETs. UI DP-01..06 PASS per DeskPet foreground observation with UIA + OCR.

## §7 exchanges (2 required) — PENDING

Both exchanges are specified in spec §7 but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (PENDING).** Claim: crawl is user-initiated only; no automatic crawl; no mid-crawl mutation; no new crawler engine; depth/breadth bounded. `expected_failure_class: automatic_crawl` (secondary `mid_crawl_mutation`, `new_crawler_engine`). `manual_check`: R-94-09/10/12/19/45/48 pins + two discriminating cases — (a) site available but no user invocation ⇒ existing behavior applies, no automatic crawl; (b) output downloaded via existing pipeline, no new crawler engine.
- **Post-run — wiring and integration (PENDING).** Claim: the crawler is instantiated and subscribed in the shipped app; crawling drives the existing URL extraction/download path; no new polling loop. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `pipeline_not_driven`). `manual_check`: DP-07 (shipped composition root + real pipeline integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).

## §9 bounded stress

- **S1** (`integration/Q94-stress-S1.json`, 200 user-initiated bounded crawl intents + scope exhaustion): `invocations=200, started=200, stopped=200, journal_started=200, journal_exhausted=200, background_polling=0` → **PASS**.
- **S2** (`integration/Q94-stress-S2.json`, 200 config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, settle_events=1, journal_config_changed=1, debounce_ms=250` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-94-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F22 guards — user-initiated only, no auto-crawl, bounded depth/breadth, robots.txt respect, same-domain scope, no mid-crawl mutation, no new crawler engine/download path/polling, no new muxer/probe, no new schema, default behavior unchanged, F22 not bare F16. All PASS at the evidenced source/pin/stress/UI/runtime level. Production composition root / dispose PASS at source and shipped-runtime level (DP-07 PASS). Test-mode `--smoke-grabber-*` overlap mechanism disclosed (report switch shared with legacy smoke; F22 path selected by presence of `--smoke-grabber-url`). Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte-level scan over `docs/evidence/TASK-0.94/`, excluding the two scan artifacts, using `JournalRedactor` (`JournalRedactor.cs:13-16,19-25`) secret-key families plus transport-credential shapes (P1…P6, ≥6-char value). Result: **zero credential hits**; per-pattern P1=0 P2=0 P3=0 P4=0 P5=0 P6=0; no literal secret values reproduced. The `+49` arithmetic is a test count, not a credential, and is deliberately present. Pinned by `Grabber_JournalRedactionZeroHits` R-94-41 (`U:523`).


> **Errata (2026-11-23):** the scan coverage metadata in this bundle was previously quoted as 40 files / 4,525,691 B (TASK-0.93 counts from a mistakenly reused scanner). Correct authoritative coverage: **36 files / 4,909,768 B, 0 credential hits** — re-scanned 2026-11-23 with the same exclusions and pattern families. Substantive verdict unchanged. See docs/evidence/REDACTION-COUNT-ERRATA.md.
## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2717 (0.93) | +49 Task094 methods (50 pins via 1 shared method) | **2766** | 2766 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Arithmetic note:** spec §0/B17 projected post-0.94 Core **2767 = 2717 + 50**. Actual Core = **2766 = 2717 + 49 Task094 methods** (36 U + 13 I; 50 pins via the one disclosed shared method `Grabber_NoNewCrawlerEngine`). TRX occurrence name-set diff 0.93→0.94 = **+49 added (ALL Task094) / 0 removed**, with **0 non-Task094 additions** this time (unlike 0.93's +59 pre-existing owner-test block). Zero baseline tests lost. Recorded identically in `binding-table.md` B17, `build/pin-manifest.md`, `build/ledger.md`.

TRX counters: Core `<Counters total="2766" executed="2766" passed="2766" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Task094 `testName` count 49 = 36 U + 13 I, all Passed. Sources: `build/TASK-094-core.trx` (SHA256 `EA7E7BD10AD8E84EB75CD2CE4A8B370F3BD99195F7D08F64D8E48B27AD695071`), `build/TASK-094-installer.trx` (SHA256 `5C3178B8012A4E0B90172F39AD00200C6C5B6DF702FDC4BAD828E1D53B1BDC83`), baseline `docs/evidence/TASK-0.93/build/TASK-093-core.trx` (SHA256 `37D7BDDAE717F9FE26C494E33A7502DB62A86325A8EAE25FA9C5E51FDC74A1F0`).

## Environment

Windows; TRX counters as above; bundled ffmpeg (and aria2/yt-dlp) unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet foreground UI observation from an alternate build output to avoid file locks held by a parallel engine build (disclosed in `deskpet/UI-DP-OBSERVATIONS.md:3`); no different composition root, no user-owned process stopped. Real-site crawl evidence is the parent engine package's responsibility (REAL-ENGINE DP-07..12 pending). No Git operations; production code unchanged by this evidence bundle (one test-only 0.93 assertion maintenance change disclosed in `build/ledger.md`).

## Ledger

`build/ledger.md`: RES-94-01 DEFERRED-BY-OWNER; CR-94-01 APPROVED → AD-94-01; GOV-94-01/02 NOTE; GOV-83-03/85-03 held; carried RES-93-01/92-01/91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.93 owner-acceptance-pending; F22/PANEL-GRABBER allocation; arithmetic diff +49/0 (no pre-existing owner tests this time); shared pin name disclosed; stale-0.93-test assertion fix note; §6 split correct.

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G13 shipped-runtime PASS: real site, static-edge dispatch, crawl drives existing `GrabberCrawler` path, 7 normal-file rows, no auto-crawl/polling. REAL-ENGINE DP rows 07..12 all PASS. No gate self-accepted.

## Records

- `binding-table.md` — B1–B20 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +49 diff/no-pre-existing disclosure; shared pin name.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-94-01.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `deskpet/UI-DP-OBSERVATIONS.md`, `deskpet/DP-94-01..06/panel.png`, `integration/Q94-stress-S1.json`, `Q94-stress-S2.json`, `build/TASK-094-core.trx`, `TASK-094-installer.trx`.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
