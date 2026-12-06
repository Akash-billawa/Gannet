# TASK 0.98 — REAL-ENGINE evidence hook & injection disclosure

This document discloses exactly what this evidence run touched, the switches used, and what was injected versus measured. It accompanies `Q98-engine-proofs.json` and the `deskpet/DP-98-*/observed.md` files.

## 1. Production files touched by THIS evidence run

**None.** No production source file was created, edited, or deleted by this evidence run.

The shipped test-mode hook was **sufficient**; no TEST-MODE-ONLY change was added to `src/Gannet.Shell/SoakSmoke.cs` or `App.xaml.cs`.

The hook files below were already present in the working tree when this run began (they are the shipped implementation of TASK 0.98, authored by the implementation/shell agent). They are listed for provenance, NOT as edits made here:

| File | Role | Touched by this evidence run? |
|---|---|---|
| `src/Gannet.Shell/SoakSmoke.cs` | TEST-MODE-ONLY smoke trigger (`AutoSmokeSoakReport`), bounds, hash readback, timer reflection, anchor call | No — pre-existing |
| `src/Gannet.Shell/App.xaml.cs` | `--smoke-soak-*` argument parsing + gated `Dispatcher.BeginInvoke` dispatch at lines 511–516, 638–646 | No — pre-existing |
| `src/Gannet.Shell/SoakHost.cs` | shipped composition root pass-through host | No — pre-existing |
| `src/Gannet.Shell/Views/SoakPanel.xaml(.cs)` | new PANEL-SOAK UI (new AT-13 ids only) | No — pre-existing |
| `src/Gannet.Core/SoakHarness/{SoakModel,SoakService,SoakStore,SoakDoctor}.cs` | frozen Core soak service / store / facts | No — pre-existing |

Files **created** by this run are evidence artifacts only, under `docs/evidence/TASK-0.98/` (this JSON/MD set, the raw witnesses, and PNG screenshots).

Git usage was read-only (`git status --porcelain` for context). No `git add`, commit, checkout, stash, reset, or merge was performed.

## 2. Test-mode switches used (exact)

Both runs used the shipped switches, gated on `--test-mode` AND `ProfileRoot.TestModeEnabled` AND a supplied report path. No switch was added or changed.

Scenario A (workload bound):

```
--test-mode
--test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\9465e0bc2a5143cc9f72a844224ea915
--smoke-soak-report C:\Users\Akash\AppData\Local\Temp\opencode\q98-scenario-A-report.json
--smoke-soak-workload 200
--smoke-soak-duration-min 0.05
```

Scenario B (real elapsed-time duration bound + clamp):

```
--test-mode
--test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\13421e98886f485ba69b2c24ab494cc3
--smoke-soak-report C:\Users\Akash\AppData\Local\Temp\opencode\q98-scenario-B-report.json
--smoke-soak-workload 5000
--smoke-soak-duration-min 0.01
```

Shipped bounds (verbatim from `BOUND_CLAMP_DISCLOSURE`): workload `[1,5000]`, duration `[0.01,5]` minutes; the loop breaks on either workload completion or elapsed duration. No sleep, no timer, no unbounded run.

## 3. Build / executable injection disclosure

- SDK: `C:\Users\Akash\.dotnet\dotnet.exe`, version 8.0.427.
- Command: `dotnet build src/Gannet.Shell/Gannet.Shell.csproj -c Release -o C:\Users\Akash\AppData\Local\Temp\opencode\q98-engine-build`.
- Result: **0 errors, 4 warnings** (pre-existing CS8601 at `DownloadManager.cs:4134-4135`). Built to a disposable temp output; the installed production binary was not replaced.
- SHA-256: `Gannet.Shell.exe` = `8068AE074984A202A88673C22BC1D6C480EC921761031845DA120487F62FA606`; `Gannet.Core.dll` = `86219EDC11071E400FE10FD26A71FD041440A588205A8A384D6006892A0EA4D7`.
- Disposable profiles created with `dotnet run --project C:\Users\Akash\AppData\Local\Temp\opencode\mkprofile\mkprofile.csproj -c Release -- <name>`.

## 4. Injection disclosure — what is INJECTED_SOURCE versus measured

`INJECTED_SOURCE` (a source label, **never a tier**) covers only:

1. Harness event ids `soak-smoke:<run>:<n>` and journal kinds rotated from the frozen `SoakFacts.JournalKinds`.
2. The injected workload value (200 / 5000) and duration value (0.05 / 0.01 min) passed via CLI switches.
3. The injected bytes-per-second sample (1048576) formatted by the shipped `SpeedGraphSmoke` anchor into a shipped-style `SpeedText`.

Everything else is **measured or read back**, not injected: elapsed time (`Stopwatch`), event counts (`SoakService.EventCount`), workload/duration predicate results, completion stop reasons, journal emission counts, the 16-row matrix, production-file SHA-256 hashes (in-process and external), the timer/subscriber reflection counts, and all DeskPet UIA observations. No engine, stream or torrent state is fabricated.

## 5. Process hygiene and profile safety

- Agent-started processes: PID 47488 (A) and PID 41568 (B), both from the temp build; both closed gracefully via `CloseMainWindow`. `remaining_agent_q98_processes = 0`.
- Pre-existing processes left untouched: PID 26724 (`C:\Program Files\Gannet\app\Gannet.Shell.exe`, user-owned production) and PID 14520 (`r98ui-build` UI-agent app). No focus theft, click, close, or kill on either.
- Production profile `%LOCALAPPDATA%\Gannet`: hashed `downloads.json`, `downloads.json.bak`, `settings.json` before and after; byte-identical in-process and externally; no `soak-config.json` created there.
- **Disclosed confound:** the production `journal\observer-journal.db` was written at `2026-11-23T00:00:58Z` inside the observation window by those non-agent processes; it is not a soak write (the soak journal resolves to the disposable profile). The literal claim "production profile entirely untouched" is therefore not made — see DP-11 honest limit.

## 6. DeskPet foreground observation

DeskPet execution mode was set to **foreground** per the task directive. Only windows belonging to agent-started PIDs were inspected/snapshotted. Pre-existing AT-13 controls (e.g. `AddUrlButton`) were confirmed unchanged. One UIA projection limitation is disclosed in `deskpet/raw/deskpet-uia-observations.json`: two declared TextBlock AutomationIds (`SoakDashboard`, `SoakExistingUINote`) were not enumerated by the UIA walker although their text is set in code; source declaration is verified in `deskpet/raw/static-source-checks.json`.

## 7. Scope boundaries reaffirmed

- `RES-97-02` (native OS toast) explicitly EXCLUDED (owner decision); noted, not a matrix row.
- No self-acceptance: all six DP verdicts are reviewer classification; owner acceptance pending.
- Aggregate-level RES disposition only (`integration/res-disposition-matrix.json`); no per-RES self-acceptance.
