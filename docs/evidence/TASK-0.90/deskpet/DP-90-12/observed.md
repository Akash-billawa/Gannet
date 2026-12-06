# DP-90-12 — API observed

- **tier**: API
- **tier_qualifier**: API tier, proven in the SHIPPED app via a TEST-MODE-ONLY trigger; not a real-engine DP
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T11:00:50.2736024+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json
- **verdict**: PASS

## Claim
DP-12 (API tier): argument injection safety — a real malicious custom command template containing '&' is rejected by the shipped allowlist before any process starts; verified in the shipped app by an absent real process marker, no scan observation and a forbidden-metacharacter journal row.

## measured
- `scenario`: inject
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 48852
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40686/payload.torrent --smoke-dir <disposable> --smoke-scanner-report <disposable> --smoke-scanner-scenario inject --smoke-scanner-exe C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --smoke-scanner-quarantine <disposable>
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\dab8d4301e62406da5ef0cbcc606a0a1
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\dab8d4301e62406da5ef0cbcc606a0a1\journal\observer-journal.db
- `torrent_sha256`: 86BA62171490948C8CC32E32BD71D0157E1778B8E28CB3927ACF11C649986065
- `torrent_web_seed`: http://127.0.0.1:40686/payload.bin
- `torrent_tracker`: http://127.0.0.1:40686/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":57285},{"Key":"pid","Value":28040},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"ScannerSmoke/AutoSmokeScanner"},{"Key":"SCENARIO_ARG","Value":"inject"},{"Key":"HOST_WIRED","Value":"True"},{"Key":"INJECTED_SOURCE","Value":"test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real"},{"Key":"CUSTOM_TEMPLATE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\scannerengine\\bin\\Release\\net8.0-windows\\scannerengine.exe --scanner-exit 0 --scanner-marker C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\dab8d4301e62406da5ef0cbcc606a0a1\\scanner-process.marker \u0026 calc.exe {path}"},{"Key":"CONFIG_VALID","Value":"True"},{"Key":"AUTO_QUARANTINE","Value":"False"},{"Key":"QUARANTINE_DIR","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\dab8d4301e62406da5ef0cbcc606a0a1\\Quarantine"},{"Key":"OPTIN_RECORDED","Value":"False"},{"Key":"LEGACY_AV_ENABLED","Value":"True"},{"Key":"WAIT_TICKS","Value":"2"},{"Key":"ROW_COUNT","Value":"1"},{"Key":"ROW_SNAPSHOT_FIRST","Value":"torrent::Running:payload.bin"},{"Key":"ROW_SNAPSHOT_LAST","Value":"torrent::Running:payload.bin"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":""},{"Key":"FILESIZE","Value":"0"},{"Key":"TORRENT_ID","Value":"payload.bin"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\dab8d4301e62406da5ef0cbcc606a0a1\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"False"},{"Key":"PAYLOAD_SHA256_BEFORE","Value":""},{"Key":"COMPLETION_TICKS","Value":"28"},{"Key":"STATE_AT_COMPLETION","Value":"Completed"},{"Key":"LEGACY_AV_RAN","Value":"False"},{"Key":"COMPLETION_COUNT","Value":"1"},{"Key":"SCAN_OBSERVATION","Value":"none"},{"Key":"PROCESS_MARKER_EXISTS","Value":"False"},{"Key":"LEGACY_PROCESS_MARKER_EXISTS","Value":"False"},{"Key":"NO_SCANNER_PROCESS_STARTED","Value":"True"},{"Key":"GID_FINAL","Value":"9d77781b572e0b75"},{"Key":"STATE_FINAL","Value":"Completed"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"DONE","Value":"1"}]
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","scanner.config_changed","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.stall_detected","health.score_changed","health.band_changed","scanner.scan_completed"]
- `journal_count`: 20
- `scenario_error`: (null)
- `tier_note`: API tier (argument injection safety); included as an extra DP, NOT mislabelled REAL-ENGINE
- `malicious_template`: C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --scanner-exit 0 --scanner-marker C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\dab8d4301e62406da5ef0cbcc606a0a1\scanner-process.marker & calc.exe {path}
- `forbidden_character`: &
- `completion_count`: 1
- `scanner_process_started`: False
- `process_marker_readback`: False
- `scan_observation`: none
- `rejection_journal_rows`: 1
- `rejection_source_anchor`: ScannerService.OnCompletion:82-89 -> ScannerEvaluator.ValidateCommand:16-32 rejects '&' before ScanRequested is raised; no process is started
- `scanner_journal_kinds`: ["scanner.config_changed","scanner.scan_completed"]

## readback
- `source`: shipped allowlist rejection (ScannerEvaluator.ValidateCommand) + absent real process marker + shipped journal
- `composition`: shipped

## Reason (honest)
The malicious template containing '&' was rejected before ScanRequested: no scanner process marker, SCAN_OBSERVATION=none, and a scanner.scan_completed row with reason=forbidden-metacharacter. Argument injection prevented before process start.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The scanner was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-scanner-report, plus --smoke-scanner-scenario/--smoke-scanner-exe/--smoke-scanner-quarantine); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/ScannerSmoke.cs. The scanner COMMAND SOURCE is an INJECTED test-mode custom command (a controlled real process that exits 0/2 with real stdout); the process, exit code, Gate decision, per-torrent opt-in and file MOVE/restore are all real. No real anti-virus engine is claimed.

