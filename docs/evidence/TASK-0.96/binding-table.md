# TASK 0.96 — §0 binding table (B1–B18), spec v1.1

Spec v1.1 SHA `DD5B190A61D7DF9BF14F50E5F44251AADCC3FDACCBCD9B5DFC06C47E822AF4A0`. Binding pass executed 2026-11-23 BEFORE feature code. Two contradictions → CR-96-01/02, both APPROVED → AD-96-01/02. Key-file SHA256 below captured pre-code.

| # | Contract | File + line (confirmed) | Shape confirmed | Verdict |
|---|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md F26 row + PANEL-SPEED-GRAPH | `docs/engineering/FEATURE-ID-LEGEND.md` (SHA `03BBB85D…13234`) | **F18 rejected** — occupied in BOTH namespaces (A Rules 0.83 line 28; B Watch folder 0.59 line 42). AD-96-01 allocated **F26** (free in both; F16→F22 precedent); legend row + PANEL-SPEED-GRAPH added on disk; title+namespace+task anchored. | **PASS after AD-96-01** |
| B2 | Existing speed/progress UI | `DownloadModels.cs` (SHA `380562D6…7701C4`): `:539,1243,1314,1423-1424`; `DownloadManager.cs` (SHA `C3DC20E0…C118`): `:636,702,1495,1544,1550,1571,1577,1842` | **CORRECTED by AD-96-02**: `DownloadRow : INotifyPropertyChanged`, `SpeedText` + `PropertyChanged("SpeedText")`, fed by shipped `NoteProgress` calls. Full-repo grep for SpeedHistory/SpeedSample/SpeedChart/Polyline/sparkline → ZERO matches: no shipped history buffer or chart control. Additive bounded ring buffer required. | **PASS after AD-96-02** |
| B3 | No new polling loop | ONLY event source is `PropertyChanged("SpeedText")`; F11 Speed schedule `DispatcherTimer` (`MainWindow.xaml.cs:209-211`) is unrelated 1-minute cadence, not a sample feed | Strictly event-driven; no timers/polling in F26 sources. | **PASS** |
| B4 | No new charting engine — reuse WPF controls | No shipped chart control; minimal built-in `Polyline`/`Canvas` rendering is NOT a charting engine/library (AD-96-02) | No chart library, no engine class; same additive class as 0.95 DpiChanged. | **PASS after AD-96-02** |
| B5 | No MainWindow.xaml structural rewrite | Additive `PANEL-SPEED-GRAPH-MENU` only; existing ids untouched | Additive behavior only. | **PASS** |
| B6 | Bounded history window | `SpeedGraphService.Prune(now)` bounded by `HistoryWindowSeconds` (default 60); stress S1 200 samples/50s → buffer 200, 0 polling | Bounded ring buffer, older samples discarded; no unbounded retention. | **PASS** |
| B7 | User-initiated display toggle only | `RequestDisplay` requires user source + master enabled + valid config | No automatic display mutation. | **PASS** |
| B8 | No AT-13 rebind | New UI uses new ids only; existing AutomationIds preserved | AT-13 held. | **PASS** |
| B9 | PRODUCTION COMPOSITION ROOT (GOV-83-03) | `SettingsService.cs` (SHA `742F02D4…44C`) ctor host instantiations + new `SpeedGraphHost`; `MainWindow` row `PropertyChanged("SpeedText")` forwarding + display delegate; built-in WPF rendering | Host instantiated in shipped composition root; event-driven sampling; runtime DP-07 proves. Constructor/test usage alone NOT a pass. | **PASS at source; DP-07 runtime pending** |
| B10 | C1 no contributor | New Core/Shell files: no `ICapContributor`, no `GlobalApplier`, no caps registration | UI integration only. | **PASS** |
| B11 | Atomic versioned store + JournalRedactor | New `SpeedStore.cs`; `JournalRedactor.cs` (SHA `8CC737DF…89429`) | Reused pattern. | **PASS** |
| B12 | Linter classes F10 | `src/Gannet.Core/Linter/{LinterDomain,LinterRegistry,LinterRules}.cs` | F10 present; no new class. | **PASS** |
| B13 | TorrentBuildOrder.Phases | `TorrentSharedVocabulary.cs:126-130` (7 phases) | Present; UI integration adds no phase. | **PASS (NOTE: no new phase)** |
| B14 | AT-01 golden-map + exact hint; AT-13 | Standing invariants; new UI uses new ids only | Pins R-96-36/41/42 assert verbatim. | **PASS (pins pending)** |
| B15 | Test harness / baseline | TRX `TASK-095-core.trx` = **2815/2815**, installer **4/4** | Baseline confirmed (2815 = 2766 + 49 Task095 methods, diff +49/0, zero new owner tests — carried as pre-existing non-Task096). Post-0.96 expected 2815 + 49 Task096 methods = 2864. | **PASS** |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | Carried governance; spec §0.3/§9; `qwen/governance-adoption.txt` | Soak deferred RES-96-01, wiring mandate, self-audit held. | **PASS** |
| B17 | 0.91–0.95 patterns | read-only helper outside pipeline, reuse existing path, user-initiated semantics, no new engine | Mirrored: additive event sampling, proof over shipped event source, versioned store, new UI affordance. | **PASS** |
| B18 | Encoding integrity | §0.4 scan, `spec-freeze.txt` | CLEAN — all 7 pattern hits confined to definition line 34. | **PASS** |

Self-audit (GOV-85-03, v1.1): §5 = 50 pins (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`); §6 = 20 DPs, declared 6 UI / 6 REAL-ENGINE / 8 API matching enumerated rows (ui=6, re=6, api=8 — CR-93-04 lesson applied); retained-unmapped none. Frozen duplicate name `SpeedGraph_NoNewChartingEngine` at R-96-18/44 — one method covers both (disclosed, 0.91–0.95 precedent).
