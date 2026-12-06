# TASK 0.95 — §0 binding table (B1–B18), spec v1.1

Spec v1.1 SHA `CC3205DDC167FC6E9FE11E505B3939E8086676DFE1BCD270545D48B28938F355`. Binding pass executed 2026-11-23 BEFORE feature code. One contradiction → CR-95-01, APPROVED → AD-95-01 (re-scope to additive). Key-file SHA256 below captured pre-code.

| # | Contract | File + line (confirmed) | Shape confirmed | Verdict |
|---|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md F17 row + PANEL-TOOLBAR | `docs/engineering/FEATURE-ID-LEGEND.md` (SHA `CC46FA40…D8A20` pre-code; `7F1825AC…2B82A` post-addition) | F17 free in namespace A; occupied in namespace B (Peer / tracker inspector, 0.58). Spec supplies namespace+title+task anchor → unambiguous (unlike 0.94 F16 in BOTH namespaces). **NOTE recorded, no CR** (Qwen acknowledged). F17 row + PANEL-TOOLBAR added by parent during binding (B1 obligation) — disclosed, not a test weakening. | **PASS (title-anchored)** |
| B2 | Existing toolbar infrastructure | `MainWindow.xaml.cs` (SHA `D126E4DC…38B88`): `:213,1591-1629,2085-2096,2212,2233+,2395`; `MainWindow.xaml` (SHA `FABF9455…CCF40`): `:472,474` | **ALREADY SHIPPED**: `SizeChanged → UpdateHeaderResponsiveLayout → ToolbarDensityTier(Full/Compact/IconOnly) → ApplyToolbar`; user `OnToggleCompactDensity`; `OnCustomizeToolbar`; CompactDensityMenuItem + customize-toolbar menu. Reused, not reimplemented (AD-95-01). | **PASS (reuse)** |
| B3 | DPI / monitor topology | Full-repo grep: no `DpiChanged` subscription in Shell; `VisualTreeHelper.GetDpi` used for rendering only (`TrackingText.cs:89-120`, `MainWindow.xaml.cs:380,9056`) | **HALF-TRUE corrected by AD-95-01**: SizeChanged shipped; `Window.DpiChanged` available in WPF but not wired. 0.95 adds ONLY an additive subscription calling the existing adaptation path — no new layout logic/polling. | **PASS after AD-95-01** |
| B4 | No new layout engine | Existing WPF layout reused; no LayoutEngine/ToolbarEngine class in new Core sources | No new engine. | **PASS** |
| B5 | No MainWindow.xaml structural rewrite | Additive menu item only; existing ids (`CompactDensityMenuItem`, `customize-toolbar`) untouched | Additive behavior only. | **PASS** |
| B6 | No new polling loop | Event-driven (SizeChanged/DpiChanged); no `Timer`/`DispatcherTimer` in ToolbarResponsive sources; stress S1 background_polling=0 | No polling. | **PASS** |
| B7 | No rebind of existing AutomationIds (AT-13) | New UI uses new ids only; `MainWindow.xaml:472,474` unchanged | AT-13 held. | **PASS** |
| B8 | User-initiated density only | Service `RequestDensity` requires user source; shipped `OnToggleCompactDensity` reused | No automatic inference. | **PASS** |
| B9 | PRODUCTION COMPOSITION ROOT (GOV-83-03) | `SettingsService.cs` (SHA `6C19C9DD…71DEB`) ctor host instantiations + new `ToolbarResponsiveHost`; `MainWindow` SizeChanged/DpiChanged subscriptions + density delegate | Host instantiated in shipped composition root; additive event subscriptions; runtime DP-07 proves. Constructor/test usage alone NOT a pass. | **PASS at source; DP-07 runtime pending** |
| B10 | C1 no contributor | New Core/Shell files: no `ICapContributor`, no `GlobalApplier`, no caps registration | UI integration only. | **PASS** |
| B11 | Atomic versioned store + JournalRedactor | New `ToolbarStore.cs` (mirrors `ToolbarResponsiveService` peers); `JournalRedactor.cs` (SHA `8CC737DF…89429`) | Reused pattern. | **PASS** |
| B12 | Linter classes F10 | `src/Gannet.Core/Linter/{LinterDomain,LinterRegistry,LinterRules}.cs` | F10 present; no new class. | **PASS** |
| B13 | TorrentBuildOrder.Phases | `TorrentSharedVocabulary.cs:126-130` (7 phases) | Present; UI integration adds no phase. | **PASS (NOTE: no new phase)** |
| B14 | AT-01 golden-map + exact hint; AT-13 | Standing invariants; new UI uses new ids only | Pins R-95-36/41/42 assert verbatim. | **PASS (pins pending)** |
| B15 | Test harness / baseline | TRX `TASK-094-core.trx` = **2766/2766**, installer **4/4** | Baseline confirmed (2766 = 2717 + 49 Task094 methods, diff +49/0, zero new owner tests — carried as pre-existing non-Task095). Post-0.95 expected 2766 + 49 Task095 methods = 2815. | **PASS** |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | Carried governance; spec §0.3/§9; `qwen/governance-adoption.txt` | Soak deferred RES-95-01, wiring mandate, self-audit held. | **PASS** |
| B17 | 0.91–0.94 patterns | read-only helper outside pipeline, reuse existing path, user-initiated semantics, no new engine | Mirrored: additive event integration, proof over shipped path, versioned store, new UI affordance. | **PASS** |
| B18 | Encoding integrity | §0.4 scan, `spec-freeze.txt` | CLEAN — all 7 pattern hits confined to definition line 34. | **PASS** |

Self-audit (GOV-85-03, v1.1): §5 = 50 pins (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`); §6 = 20 DPs, declared 6 UI / 6 REAL-ENGINE / 8 API matching enumerated rows (ui=6, re=6, api=8 — CR-93-04 lesson applied); retained-unmapped none. Frozen duplicate name `Toolbar_NoNewLayoutEngine` at R-95-19/44 — one method covers both (disclosed, 0.91–0.94 precedent).
