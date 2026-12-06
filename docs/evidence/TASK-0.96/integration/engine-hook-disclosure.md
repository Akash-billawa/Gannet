# TASK 0.96 — REAL-ENGINE trigger / harness disclosure (F26 Real-Time Speed Graph)

No self-acceptance. These are measured evidence artifacts only; owner/reviewer acceptance is pending.

## Outcome

| DP | Verdict | Source scenario(s) |
|---|---|---|
| DP-07 (load-bearing, GOV-83-03/G14) | **PASS** | `scenario-wired` + `scenario-display-off` + `scenario-ui-observation` |
| DP-08 | **PASS** | `scenario-wired` + `scenario-display-off` + `scenario-ui-observation` |
| DP-09 | **PASS** | `scenario-wired` + `scenario-no-sample` + `scenario-ui-observation` |
| DP-10 | **PASS** | `scenario-wired` + `scenario-display-off` + `scenario-no-sample` |
| DP-11 | **PASS** | all three engine scenarios + source timer scan + existing S1 artifact |
| DP-12 | **PASS** | `scenario-ui-observation` (DeskPet foreground UIA, before/after graph toggles) |
| **Overall** | **PASS** | 6 PASS / 0 NOT PROVEN / 0 QUALIFIED; 6 REAL-ENGINE rows, all composition `shipped` |

Machine-readable package: `docs/evidence/TASK-0.96/integration/Q96-engine-proofs.json` (schema
`TASK-0.96/REAL-ENGINE/v1`). Per-DP notes: `docs/evidence/TASK-0.96/deskpet/DP-96-07/observed.md`
… `DP-96-12/observed.md`, generated verbatim from the measured JSON. Raw witnesses:
`docs/evidence/TASK-0.96/deskpet/raw/scenario-{wired,display-off,no-sample,ui-observation}.json`
plus three full-window screenshots (`panel-before-toggle.png`, `panel-after-toggle.png`,
`panel-after-reattach.png`).

## Production files touched by this evidence package

The shipped test-mode hook was **genuinely insufficient** for three load-bearing facts:

1. It called `SpeedGraphHost.OnSpeedTextChanged` **directly**, so the real `MainWindow` per-row
   `PropertyChanged("SpeedText")` forwarding path (DP-07/DP-09) was never executed.
2. It never opened `SpeedGraphPanel` nor read `SpeedPolyline.Points.Count` / canvas visibility,
   so the built-in WPF rendering readback (DP-07/DP-09) and the applied display state (DP-08)
   were only source-level claims.
3. It journaled a display request but never exercised the shipped config persistence path,
   so `ShowSpeedGraph=true` in `speed-graph.json` (DP-08) was unproven.

A **TEST-MODE-ONLY** extension was therefore added. Exactly **one production file** was touched by
this package:

1. **`src/Gannet.Shell/SpeedGraphSmoke.cs`** — SHA-256 before
   `1238F6CBC117C8F61BC80EA47FAF166FC73A1CB8E2858908901DFF194740812D`, after
   `117B9F3847C23CA604956734B39E1C70A6554C8EAE6463CC7C0EA3599FE8F9BD`. All additions live inside
   the already-gated `AutoSmokeSpeedGraphReport`:
   - the real panel is opened via the shipped `OnOpenSpeedGraph` before any event, so the static
     display edge and `SamplePublished` reach it;
   - a REAL `DownloadRow` is added to the shipped `ObservableCollection` (triggering
     `Rows.CollectionChanged` → `SubscribeSpeedGraphRow`), its shipped `SpeedText` backing field is
     written with the injected value, and the shipped `OnPropertyChanged("SpeedText")` is invoked —
     the VALUE is injected, the event/forwarder/parser/recorder/renderer are real shipped code;
   - readbacks `REAL_EVENT_DISPATCHED`, `REAL_FORWARD_HANDLER_COUNT`,
     `REAL_EVENT_SAMPLE_COUNT_DELTA`, `REAL_EVENT_LAST_SAMPLE_EVENT_ID`, `PANEL_OPENED`,
     `POLYLINE_POINT_COUNT`, `CANVAS_VISIBILITY_AFTER_TOGGLE`, `SHOW_SPEED_GRAPH_PERSISTED`;
   - the shipped `host.ApplyConfigNow(Config with { ShowSpeedGraph = visible })` →
     `SpeedStore.TrySave` path is invoked and `speed-graph.json` is read back;
   - the probe row is removed through the real collection so its `OldItems` path unsubscribes it
     and the pre-existing 250 ms row-refresh cadence cannot emit further no-sample rows;
   - the `INJECTED_SOURCE` string was updated to describe the real-value-only injection accurately.

**`src/Gannet.Shell/App.xaml.cs` was NOT modified by this package** (SHA-256 unchanged at
`F6F1DB73FDA70AFF36AD30F7689A1C7FE68D0A80A7F379DC895EA2BACAEF4BCC`). Its existing TEST-MODE-ONLY
dispatch (declarations `:219-223`, parser arms `:489-494`, gated call `:584-597`) was used
unchanged. No other production file was edited, added or deleted by this package. Git was used
**read-only** (`status`) — no commit, stage, checkout or revert. The frozen spec, existing stress
artifacts and production profile were not touched.

**Inertness in normal runs:** every added member executes only inside a method called from
`App.OnStartup`'s branch requiring `--smoke-speedgraph-report` **AND** `--test-mode` **AND**
`ProfileRoot.TestModeEnabled`. Normal launches never execute any of it. No C1 registration, no Gate
call, no timer, no polling loop, no new charting engine, no MainWindow.xaml rewrite, no AT-13 rebind.

## Exact CLI switches (verbatim from the raw witnesses)

```
Gannet.Shell.exe --test-mode --test-profile <disposable-root> --smoke-speedgraph-report <root>\<scenario>-report.json --smoke-speedgraph-sample 1572864 --smoke-speedgraph-display on

Gannet.Shell.exe --test-mode --test-profile <disposable-root> --smoke-speedgraph-report <root>\<scenario>-report.json --smoke-speedgraph-sample 524288 --smoke-speedgraph-display off

Gannet.Shell.exe --test-mode --test-profile <disposable-root> --smoke-speedgraph-report <root>\<scenario>-report.json --smoke-speedgraph-display on     [no --sample: zero fabricated samples]

Gannet.Shell.exe --test-mode --test-profile <ui-profile> --smoke-speedgraph-report <root>\ui-report.json --smoke-speedgraph-sample 1048576 --smoke-speedgraph-display on     [kept open for DeskPet foreground UIA]
```

All `--smoke-speedgraph-*` switches were already present in the shipped hook and were used
unchanged; no new switch was added. `--smoke-speedgraph-sample` is parsed with
`double.TryParse(..., NumberStyles.Float, CultureInfo.InvariantCulture)` and is an
**INJECTED_SOURCE** value label only. `--smoke-speedgraph-display` supplies user-initiated intent
through the shipped static edge.

## Fresh Release build

`C:\Users\Akash\.dotnet\dotnet.exe build C:\REA\Gannet\Gannet.sln -c Release -o
C:\Users\Akash\AppData\Local\Temp\opencode\q96-engine-shipped` — **0 errors** (only pre-existing
nullable/test warnings and the expected solution-level `-o` notice). The binary below is the one used
for every artifact in this package. No process not started by the harness was stopped. Unrelated
Gannet/OpenCode/Edge windows were observed but never touched.

| Artifact | SHA-256 |
|---|---|
| `Gannet.Shell.exe` | `8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606` |
| `Gannet.Shell.dll` | `5317e6d792df012226b337ff36d7933cfdb40f049f0596808d576865eeb36e0c` |
| `Gannet.Core.dll` | `e52dae0df74a8635da24c9631af3cd226c2971e63b793ab9e371d06cb9a40ac8` |

## Harness and profiles

- Disposable harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q96-engine-harness\`
  (`harness.py`, `generate_evidence.py`, `generate_observed.py`, `probe_ui_witness.py`, `raw/`).
  Readback is exclusively of the shipped app's own artifacts (smoke report,
  `<profile>\journal\observer-journal.db`, `<profile>\settings.json`, `<profile>\speed-graph.json`)
  plus DeskPet foreground UIA inspection. Journal counts were snapshotted at report time and again
  after a 3 s idle window following process stop; a polling loop would have appended rows, but none did.
- Profiles created with `dotnet run --project ...\mkprofile\mkprofile.csproj -c Release -- <name>`.
  `%LOCALAPPDATA%\Gannet` (production) was never opened.

| Scenario | mkprofile name | Disposable profile root |
|---|---|---|
| scenario-wired | `q96f-wired` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\2319e1187c08408dbafbff857c51dbdf` |
| scenario-display-off | `q96f-display-off` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d46a9358816d45549d8e0b29a132749b` |
| scenario-no-sample | `q96f-no-sample` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\09961ce89d694df1a9ddb17e48f5360f` |
| scenario-ui-observation | `q96-ui-obs` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\08997a749d2e47da9259027c40ff57ba` |

- Three earlier throwaway profiles (`q96e-*`) were used for dry runs before the final capture; they
  are not referenced by the evidence package.
- All `captured_utc` / journal timestamps are the harness host clock observed at run time
  (2026-11-22 UTC). The workspace "today" is 2026-11-23; recorded as observed, not reconciled.

## Injection disclosure (INJECTED_SOURCE — a source, never a tier)

- **INJECTED_SOURCE (value only):** `--smoke-speedgraph-sample` supplies a bytes/sec number formatted
  by the shipped `FormatInjected` into a shipped-style HumanRate string (e.g. `1572864` → `1.5 MB/s`).
  That string is written into a real `DownloadRow`'s shipped `SpeedText` backing field and the shipped
  `OnPropertyChanged("SpeedText")` is invoked on the UI thread. The event, the row subscription, the
  `MainWindow` per-row forwarder, the parser/recorder, journal, static display edge and WPF
  `Polyline` render are all real shipped code. The two `sample_processed` rows per engine scenario
  are **1 disclosed injected-source direct parser call + 1 disclosed real forwarded row event**,
  not two spontaneous samples.
- **INJECTED CLOCK ARGUMENT:** the prune probe passes `UtcNow + HistoryWindowSeconds + 1` to
  `SpeedGraphService.Prune` to advance beyond the bounded window. This is a test-mode clock argument,
  not a timer or polling loop; the real event handler also calls `Prune(now)` on every sample.
- **NO INJECTION IN THE UI SCENARIO:** the two display toggles were physical UIA `TogglePattern`
  clicks by DeskPet on the real `SpeedDisplayToggle`; the journal rows carry
  `source="speed-graph-panel"`. No UI state was fabricated.
- **NO FABRICATED SAMPLE:** the `scenario-no-sample` launch omitted `--smoke-speedgraph-sample` and
  recorded `sample_processed=0`, `POLYLINE_POINT_COUNT=0`, `NO_SAMPLE_BUFFER_DELTA=0`. `--` always
  routes to `RecordNoSample`, which never enters the ring buffer.

## DeskPet foreground UI observation (mandatory for UI DPs)

DeskPet was set to **foreground** execution mode before observation. The freshly built shipped app
was launched in `--test-mode` with the disposable `q96-ui-obs` profile and kept open (pid 39240,
main HWND 10094596, panel HWND 21104764). Observations:

- `snap_331`: real `SpeedGraphDialog` with new AutomationIds `SpeedMasterToggle` and
  `SpeedDisplayToggle`; full-window screenshot `panel-before-toggle.png`.
- `snap_333`: UIA text `SpeedGraphStatus` = "1 sample(s) in the bounded window; last 1.0 MB/s.
  Source: PropertyChanged(SpeedText), no polling." plus verbatim `SpeedHonestLimits`.
- `snap_336`: real UIA toggle off → `outcome=moved` (confidence 0.86); checkbox unchecked, canvas
  collapsed; `panel-after-toggle.png`; journal `display_toggled visible=false source=speed-graph-panel`.
- `snap_339`: real UIA toggle on → UIA state hash returned to checked; `panel-after-reattach.png`;
  journal `display_toggled visible=true source=speed-graph-panel`.
- `snap_335` vs `snap_342`: main-window toolbar AutomationIds identical before/after the graph
  toggles (13 elements, same names/types/bounds) — zero UI mutation, no AT-13 rebind.
- `snap_343`: `SpeedProgressBarsNote` present; the disposable profile had no download rows, so no
  progress-bar instances existed to inspect.

The only process stopped by the harness was the app it started (pid 39240, `taskkill /PID 39240 /T /F`).

## Spec / arithmetic context (recorded, not re-measured)

- Task context: spec **v1.1**, SHA
  `DD5B190A61D7DF9BF14F50E5F44251AADCC3FDACCBCD9B5DFC06C47E822AF4A0` (§0 ACCEPTED, AD-96-01/02,
  F26 title-anchored because F18 was occupied in both legend namespaces). `docs/evidence/TASK-0.96/spec-freeze.txt`
  and `qwen/governance-adoption.txt` record the re-scope and GOV-83-03 load-bearing requirement.
- Arithmetic context (not re-measured): Core **2864** = 2815 + 49 Task096 methods, diff **+49/0**,
  zero new owner tests. §6 split 6 UI / 6 REAL-ENGINE / 8 API.

## Measured headline values (verbatim in the JSON / raw witnesses)

| Fact | wired (display on) | display off | no injected sample |
|---|---|---|---|
| `DONE` / `ERR` | 1 / — | 1 / — | 1 / — |
| `HOST_WIRED` | true | true | true |
| `SAMPLE_SOURCE` / text | injected-sample / `1.5 MB/s` | injected-sample / `512.0 KB/s` | none / `--` |
| `PARSED_BYTES_PER_SECOND` | 1572864 | 524288 | 0 (`PARSE_OK=false`) |
| `REAL_EVENT_DISPATCHED` / handler count | true / 1 | true / 1 | false / 1 |
| `REAL_EVENT_SAMPLE_COUNT_DELTA` | 1 | 1 | 0 |
| `POLYLINE_POINT_COUNT` | 1 | 1 | 0 |
| `CANVAS_VISIBILITY_AFTER_TOGGLE` | Visible | Collapsed | Visible |
| `SHOW_SPEED_GRAPH_PERSISTED` | true | false | true |
| `PRUNE_REMOVED` / `BUFFER_COUNT_AFTER_PRUNE` | 1 / 0 | 1 / 0 | 0 / 0 |
| `NO_SAMPLE_BUFFER_DELTA` | 0 | 0 | 0 |
| `DISPLAY_EDGE_SUBSCRIBER_COUNT` | 1 | 1 | 1 |
| Journal sample/pruned/display/flag | 2 / 1 / 1 / 1 | 2 / 1 / 1 / 1 | 0 / 0 / 1 / 2 |
| `journal_unchanged_across_idle` | true | true | true |

## Honest limitations

- INJECTED_SOURCE is a value/source label only, never a tier. All six DPs are tier `REAL-ENGINE`,
  composition qualifier `shipped`; the shipped handlers, composition root, journal and WPF rendering
  are real, and the UI scenario used zero injected events.
- A real download was **not** run in the disposable profile; the real-row event was produced by
  invoking the shipped `DownloadRow.OnPropertyChanged("SpeedText")` with an injected value string.
  This is disclosed in every engine scenario's `REAL_EVENT_SOURCE_LABEL`.
- The UTF-8 arrow/em-dash characters in the emitted report strings appear as cp1252 mojibake
  (source files have no BOM); preserved verbatim as emitted, not corrected. No verdict depends on them.
- WPF `Canvas`/`Polyline` expose no UIA control type here; canvas visibility and point count come
  from the disclosed test-mode readback plus full-window screenshots and the UIA status text.
- The disposable UI profile had zero download rows, so no per-row progress-bar instances were
  present; AT-13 compliance is evidenced by the identical 13 toolbar AutomationIds before/after.
- The pre-existing 250 ms row-refresh cadence is unrelated F26 plumbing: the test-mode probe row is
  removed after dispatch so it cannot generate surplus no-sample rows; zero Timer/DispatcherTimer
  code exists in the F26 sources.
- The existing stress S1/S2 artifacts were cited as context, not re-measured; the runtime evidence
  for "no polling" here is the exact journal/event match and unchanged counts across the idle window,
  reinforced by the source scan with zero Timer/DispatcherTimer matches.
- NO self-acceptance; owner/reviewer acceptance pending.
