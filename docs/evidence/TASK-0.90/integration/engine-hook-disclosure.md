# TASK 0.90 — REAL-ENGINE trigger disclosure

No self-acceptance. These are measured evidence artifacts only; owner acceptance is pending.

## Production files touched (exactly two)

1. `src/Gannet.Shell/ScannerSmoke.cs` — **new file**. `partial class MainWindow` with `internal async void AutoSmokeScanner(...)`. Contains the test-mode-only trigger and the injected scanner command source. No `using` or call site outside the gated dispatch below.
2. `src/Gannet.Shell/App.xaml.cs` — three edits: four local variables for the new switches; four `switch` cases in the existing `--smoke-*` argument loop; one dispatch branch inside the `url is not null` block, **before** all other smoke hooks.

No other production file was edited for this evidence package. `src/Gannet.Core/Scanner/*`, `src/Gannet.Shell/ScannerHost.cs`, `DownloadManager.cs`, `SettingsService.cs`, `MainWindow.xaml.cs`, and the UI files were read only.

## Exact CLI switches added (all TEST-MODE-ONLY)

| Switch | Meaning |
|---|---|
| `--smoke-scanner-report <path>` | Required. Enables the hook and names the witness file. |
| `--smoke-scanner-scenario <clean\|threat\|restore\|cooldown\|inject>` | Selects the controlled exit-code/action scenario. |
| `--smoke-scanner-exe <path>` | Controlled REAL scanner process (the harness exe in `--scanner-exit` mode). |
| `--smoke-scanner-quarantine <dir>` | Disposable quarantine directory inside the isolated profile. |

Inert gate: `AutoSmokeScanner` is reachable only from `App.OnStartup` when **both** `smokeScannerReport is not null` **and** `Gannet.Core.Engine.ProfileRoot.TestModeEnabled` (which itself requires a validated `--test-mode --test-profile <disposable>` launch). Normal launches never enter this branch; no Timer, polling loop, C1 registration or Gate bypass is added.

## Invocation shape used by the harness

```
Gannet.Shell.exe --test-mode --test-profile <disposable> \
  --smoke-url http://127.0.0.1:<port>/payload.torrent \
  --smoke-dir <disposable> \
  --smoke-scanner-report <disposable> \
  --smoke-scanner-scenario <scenario> \
  --smoke-scanner-exe <controlled-real-process> \
  --smoke-scanner-quarantine <disposable>
```

`aria2.addTorrent` is G5 harness setup only: the harness serves the `.torrent` over loopback HTTP; the shipped app performs its own `addTorrent` through its own File-Info dialog path. No fixture seeding, no fake torrent state, no fabricated scan result.

## Disposable tooling (not production)

- Harness: `C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\` (`Program.cs`, `scannerengine.csproj`). In `--scanner-exit N` mode it is the controlled real scanner: writes a start marker, prints a threat line, exits `N`.
- All profiles: `%LOCALAPPDATA%\Temp\Gannet-TestRuns\q90-*` created by `IsolationGuard.CreateIsolatedProfile`. The production profile `%LOCALAPPDATA%\Gannet` was never used by any of these launches; no `scanner.json` was created there.

## Artifacts

- `docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json` — schema `TASK-0.90/REAL-ENGINE/v1`, 6 DPs, overall PASS (5 REAL-ENGINE DP-07..11 + 1 API DP-12).
- `docs/evidence/TASK-0.90/deskpet/DP-90-07/observed.md` … `DP-90-12/observed.md` — verbatim measured values.
- `docs/evidence/TASK-0.90/deskpet/raw/scenario-{clean,threat,restore,cooldown,inject}.json` — raw witnesses.

## Honest limitations

- The scanner COMMAND SOURCE is injected (INJECTED_SOURCE, not a tier); no real anti-virus engine is claimed. The process, exit codes, threat-name parsing, Gate decisions, recorded opt-in and `File.Move` operations are real.
- The restore DP uses a test-mode-only injected clock (`quarantine_time + 301 s`) to clear the real 300 s Gate cool-down; the Gate decision and the file MOVE are real and undisguised in the report (`INJECTED_CLOCK`).
- `DP-12` is API tier (argument-injection safety) and is labelled as such; it is not counted as a REAL-ENGINE DP.
- The `--smoke-scanner-*` switches are production code solely because the trigger must execute inside the shipped composition root (GOV-83-03 / G14, B12). They are strictly test-mode gated.
