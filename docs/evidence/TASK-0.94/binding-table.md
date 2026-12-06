# TASK 0.94 — §0 binding table (B1–B20), spec v1.1

Spec v1.1 SHA `4C926A905B047C75592BDF5F138736EF2F60F869C3E99F06F6A9E6CC46743515`. Binding pass executed 2026-11-23 BEFORE feature code. One contradiction → CR-94-01, APPROVED → AD-94-01 (F16 → F22). Key-file SHA256 below captured post-AD where applicable.

| # | Contract | File + line (confirmed) | Shape confirmed | Verdict |
|---|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md F22 row + PANEL-GRABBER | `docs/engineering/FEATURE-ID-LEGEND.md` namespace-A table + panel allocations (SHA `CC46FA40…9D8A20`) | **F16 rejected** — occupied in namespace A (seeding panel / log-tap, 0.80-era, §C note #1) and namespace B (separate torrent engine process, 0.57). AD-94-01 allocated **F22** (free in both); namespace-A F22 row + PANEL-GRABBER added on disk, title-anchored. `MainWindow.xaml` has `MenuSiteGrabber` but no PANEL-GRABBER AutomationId (free). | **PASS after AD-94-01** |
| B2 | Existing site-grabber infrastructure | `GrabberCrawler.cs` (SHA `3ED8063E…9718B`), `GrabberModels.cs` (SHA `4AA173D4…D2D869`), `GrabberProjectStore.cs` (SHA `57996D23…665C1663`) | Shipped engine is REAL: breadth-first HTTP/FTP crawl, depth counters (`CurrentSiteLevels`/`OtherSiteLevels`:251-271,431-448), `MaxPages` 1000 / `MaxFiles` 10000 (:65-66), robots.txt (`:23,632-666`), same-domain `IsCurrentSite` (`:783`), `GrabberProjectStore` persists results. 0.94 drives it; no new engine. | **PASS** |
| B3 | Recursive depth/breadth bounds | `GrabberCrawler.cs:270-271,431-448`; `GrabberModels.cs:43-44,65-66` | Depth via 2 level counters; breadth-equivalent via MaxPages/MaxFiles. Bounded by shipped engine. | **PASS** |
| B4 | robots.txt / scope rules | `GrabberCrawler.cs:23,632-666`, `GrabberModels.cs` RespectRobots | `RespectRobots` flag, `RobotsAllowedAsync`, `/robots.txt` fetch + parse, disallow-all fallback. Same-domain scope at `:783`. | **PASS** |
| B5 | No new polling loop | Event-driven user invocation; no `Timer`/`DispatcherTimer` in new GrabberUi/GrabberUiHost sources; stress S1 background_polling=0 | No background polling. | **PASS** |
| B6 | No new muxer/probe | Output via existing download pipeline; no new muxer/probe in GrabberUi sources | Reuse shipped pipeline. | **PASS** |
| B7 | No mid-crawl mutation | Service has no scope-change method after StartCrawl; one-shot scope per request | Pre-crawl scope only. | **PASS** |
| B8 | Per-crawl state persistence | `GrabberUiStore` (versioned) + shipped `GrabberProjectStore` | Reuse existing store; no new schema field. | **PASS** |
| B9 | Observer narrow keys | No new bitfield/getPeers/background poll in GrabberUi sources | 0.85–0.93 discipline held. | **PASS** |
| B10 | No automatic crawling | `StartCrawl` requires user source + master enabled + valid config + valid scope | User-initiated only. | **PASS** |
| B11 | PRODUCTION COMPOSITION ROOT (GOV-83-03) | `SettingsService.cs` (SHA `544E75D2…5BC9`) ctor host instantiations + new `GrabberUiHost`; `MainWindow` subscription to `GrabberCrawlRequested`; shipped `GrabberCrawler.CrawlAsync` + `AddDownloadAsync` | Host instantiated in shipped composition root; UI publishes; engine driven at runtime. Constructor/test usage alone NOT a pass — DP-07 proves at runtime. | **PASS at source; DP-07 runtime pending** |
| B12 | C1 no contributor | New Core/Shell files: no `ICapContributor`, no `GlobalApplier`, no caps registration | UI integration only. | **PASS** |
| B13 | Atomic versioned store + JournalRedactor | New `GrabberUiStore.cs` (mirrors `DvrStore.cs`); `JournalRedactor.cs` | Reused pattern. | **PASS** |
| B14 | Linter classes F10 | `src/Gannet.Core/Linter/{LinterDomain,LinterRegistry,LinterRules}.cs` | F10 present; no new class. | **PASS** |
| B15 | TorrentBuildOrder.Phases | `TorrentSharedVocabulary.cs:126-130` (7 phases) | Present; UI integration adds no phase. | **PASS (NOTE: no new phase)** |
| B16 | AT-01 golden-map + exact hint; AT-13 | Standing invariants; new UI uses new AutomationIds only, no rebind (`MenuSiteGrabber` untouched) | Pins R-94-37/42/43 assert verbatim. | **PASS (pins pending)** |
| B17 | Test harness / baseline | TRX `TASK-093-core.trx` = **2717/2717**, installer **4/4** | Baseline confirmed (2717 = 2609 + 49 Task093 methods + 59 pre-existing owner tests — carried, not deleted). Post-0.94 expected 2717 + 49 Task094 methods = 2766. | **PASS** |
| B18 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | Carried governance; spec §0.3/§9; `qwen/governance-adoption.txt` | Soak deferred RES-94-01, wiring mandate, self-audit held. | **PASS** |
| B19 | 0.91/0.92/0.93 patterns | read-only helper outside pipeline, reuse existing path, user-initiated semantics, Dash*Id reuse | Mirrored: user-intent recording, shipped engine reuse, versioned store, new UI affordance. | **PASS** |
| B20 | Encoding integrity | §0.4 scan, `spec-freeze.txt` | CLEAN — all 7 pattern hits confined to the definition line. | **PASS** |

Self-audit (GOV-85-03, v1.1): §5 = 50 pins (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`); §6 = 20 DPs, declared 6 UI / 6 REAL-ENGINE / 8 API matching the enumerated rows (ui=6, re=6, api=8 — CR-93-04 lesson applied); retained-unmapped none. Frozen duplicate name `Grabber_NoNewCrawlerEngine` at R-94-19/45 — one method covers both (disclosed, 0.91/0.92/0.93 precedent).
