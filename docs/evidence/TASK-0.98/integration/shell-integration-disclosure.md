# TASK 0.98 — SHELL layer implementation / evidence-support record

Spec v1.0 SHA `00995096BAFE6932FF1175694EEB93D838FB2DFBAD96B72AFC2853F9E1D92895`, §0 ACCEPTED, no CR.

**Status: CODE COMPLETE — NO SELF-ACCEPTANCE. Owner acceptance pending.** This file is an
implementation + evidence-support record only; it is not a verdict, sign-off or acceptance.

## Scope honoured

- SHELL layer only; the frozen `src/Gannet.Core/SoakHarness/*` API was consumed unchanged (not modified).
- No Git operations (one read-only `git status` at task start). Production profile `%LOCALAPPDATA%\Gannet`
  never a write target; only read for before/after SHA-256 hashing in the smoke.
- No new validation engine, no new polling/timer in production, no fabricated engine/stream/torrent
  state, no unbounded 24h run, no C1/Gate/engine write, no rebind of existing AutomationIds (AT-13).
- RES-97-02 (native OS toast) explicitly excluded — noted separately, never a matrix row.

## Files created (code)

| File | Role |
|---|---|
| `src/Gannet.Shell/SoakHost.cs` | Shipped composition root over frozen `SoakStore`/`SoakService`; `soak-config.json` in the active profile root; static `Action<string>? SoakInvocationRequested` delegate; pass-through `StartSoak`/`ProcessEvent`/`Complete`/`SetDisposition`/`MatrixSnapshot`/`ApplyConfigNow`/`Dispose`. |
| `src/Gannet.Shell/SoakSmoke.cs` | TEST-MODE-ONLY bounded smoke (`MainWindow.AutoSmokeSoakReport`), static `BoundedWorkloadDriver` consumed by the shipped static edge, real journal/store readbacks, production hash guard, aggregate 16-row RES matrix, JSON report. |
| `src/Gannet.Shell/Views/SoakPanel.xaml` (+ `.xaml.cs`) | New AT-13-only dialog: `SoakPanelDialog`, `SoakDashboard`, `SoakMatrixReport`, `SoakHonestLimits` (verbatim Core disclosure), `SoakMasterToggle`, `SoakExistingUINote`, `SoakStartButton`, `SoakStopButton`. No action on load. |

## Files modified (minimal additive edits)

| File | Change |
|---|---|
| `src/Gannet.Shell/MainWindow.xaml` | Added `PANEL-SOAK-MENU` (`Header="Final Soak"`, `Click="OnOpenSoak"`) under Advanced Panels; no existing id touched. |
| `src/Gannet.Shell/MainWindow.xaml.cs` | Added `using Gannet.Core.SoakHarness;`, `_soakPanel` field, `OnOpenSoak`, `OnSoakInvocationRequested` (single consumer of the static edge; drives the shipped smoke validation driver), subscribe/unsubscribe in init/`OnClosing`, panel close in cleanup. |
| `src/Gannet.Shell/SettingsService.cs` | `public SoakHost Soak { get; }`, instantiated after `ToastPreferences`, disposed in `Dispose()`. |
| `src/Gannet.Shell/App.xaml.cs` | TEST-MODE-ONLY switches + dispatch (below). |

## Exact switches

```
--test-mode --test-profile <fresh disposable root> \
  --smoke-soak-report <path> \
  --smoke-soak-workload <int>          (default 200; bounded 1..5000) \
  --smoke-soak-duration-min <float>    (default 0.05; bounded 0.01..5.0 minutes)
```

Inert on normal launches: the dispatch requires BOTH `--test-mode` (fail-closed validated at
`App.OnStartup`) AND `ProfileRoot.TestModeEnabled` AND `--smoke-soak-report`.

## Build verification

`C:\Users\Akash\.dotnet\dotnet.exe build Gannet.sln -c Release --nologo`
→ **Build succeeded, 0 errors**. Warnings are pre-existing (`DownloadManager.cs` CS8601 ×2 in Shell,
plus Core.Tests analyzer/nullability warnings); no new warning from the 0.98 files.

## Functional evidence-support probe (NOT owner acceptance)

One short in-process run of the real shipped Release `Gannet.Shell.exe` in a fresh disposable profile
(`%TEMP%\Gannet-TestRuns\2733bc5f8767414897130f2251b14637`, sentinel `gannet-task-0.98-shell-smoke`)
with workload 200 / duration 0.05 min. Raw measured report:
`docs/evidence/TASK-0.98/integration/shell-soak-smoke-report.json`.

Measured readback highlights: `DONE=1`; both bounds enforced with readback (Run A `workload_completed`,
200/200 events; Run B `duration_reached` with forced Core predicate, 10 events, workload NOT reached);
16 matrix rows covering RES-82-01…RES-97-01, `RES-97-02` present only as the excluded note, never a row;
`PROD_BYTE_IDENTICAL=true` for downloads.json/downloads.json.bak/settings.json; production sentinel absent;
`NEW_TIMER_FIELD_COUNT=0`; single static-edge subscriber; shipped SpeedGraph smoke anchor `DONE=true`;
soak store persisted under the disposable profile; two user-owned Gannet processes were present before the
probe, only the installed production one remained after; only the two PIDs started by this probe were
closed.

### Limitations / honest disclosure

- Per-RES disposition is at the AGGREGATE final-soak execution level (frozen Core `BuildMatrix` marks all
  16 tracked obligations DISCHARGED with `discharged_by_final_soak_execution`); no per-RES self-acceptance.
- `--smoke-soak-duration-min` is a real wall-clock loop guard; the Core config stores whole minutes, so
  the deterministic Core duration predicate is exercised with an explicit test-mode clock argument
  (a clock argument, not a polling loop).
- Live UI (DeskPet) observation, the 14-integration-DP campaign, full suite re-run and owner sign-off
  remain with the owner/acceptance harness. This record makes no acceptance claim.
