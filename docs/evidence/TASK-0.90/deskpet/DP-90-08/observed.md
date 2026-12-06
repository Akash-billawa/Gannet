# DP-90-08 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; INJECTED scanner command source where noted; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T11:00:50.2672199+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json
- **verdict**: PASS

## Claim
DP-08: real scan clean (real exit code 0) => resume: no quarantine requested, payload left in place with unchanged bytes; the ScannerHost feeds the real process exit code into the shipped service.

## measured
- `scenario`: clean
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 31240
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40686/payload.torrent --smoke-dir <disposable> --smoke-scanner-report <disposable> --smoke-scanner-scenario clean --smoke-scanner-exe C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --smoke-scanner-quarantine <disposable>
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\40237ce2f97746518992baa14d7901fe
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\40237ce2f97746518992baa14d7901fe\journal\observer-journal.db
- `torrent_sha256`: 86BA62171490948C8CC32E32BD71D0157E1778B8E28CB3927ACF11C649986065
- `torrent_web_seed`: http://127.0.0.1:40686/payload.bin
- `torrent_tracker`: http://127.0.0.1:40686/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":55320},{"Key":"pid","Value":34936},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"ScannerSmoke/AutoSmokeScanner"},{"Key":"SCENARIO_ARG","Value":"clean"},{"Key":"HOST_WIRED","Value":"True"},{"Key":"INJECTED_SOURCE","Value":"test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real"},{"Key":"CUSTOM_TEMPLATE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\scannerengine\\bin\\Release\\net8.0-windows\\scannerengine.exe --scanner-exit 0 --scanner-marker C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\40237ce2f97746518992baa14d7901fe\\scanner-process.marker {path}"},{"Key":"CONFIG_VALID","Value":"True"},{"Key":"AUTO_QUARANTINE","Value":"False"},{"Key":"QUARANTINE_DIR","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\40237ce2f97746518992baa14d7901fe\\Quarantine"},{"Key":"OPTIN_RECORDED","Value":"False"},{"Key":"LEGACY_AV_ENABLED","Value":"True"},{"Key":"WAIT_TICKS","Value":"2"},{"Key":"ROW_COUNT","Value":"1"},{"Key":"ROW_SNAPSHOT_FIRST","Value":"torrent::Running:payload.bin"},{"Key":"ROW_SNAPSHOT_LAST","Value":"torrent::Running:payload.bin"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":""},{"Key":"FILESIZE","Value":"0"},{"Key":"TORRENT_ID","Value":"payload.bin"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\40237ce2f97746518992baa14d7901fe\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"False"},{"Key":"PAYLOAD_SHA256_BEFORE","Value":""},{"Key":"COMPLETION_TICKS","Value":"28"},{"Key":"STATE_AT_COMPLETION","Value":"Completed"},{"Key":"LEGACY_AV_RAN","Value":"False"},{"Key":"COMPLETION_COUNT","Value":"1"},{"Key":"SCAN_RESULT","Value":"Clean"},{"Key":"SCAN_EXIT_CODE","Value":"0"},{"Key":"SCAN_THREAT_COUNT","Value":"0"},{"Key":"SCAN_THREAT_NAMES","Value":""},{"Key":"SCAN_MARKER_EXISTS","Value":"True"},{"Key":"ACTION_REQUEST_COUNT","Value":"0"},{"Key":"APPLIED_COUNT","Value":"0"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"35264852cda3949f"},{"Key":"STATE_FINAL","Value":"Completed"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"DONE","Value":"1"}]
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","scanner.config_changed","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.stall_detected","health.score_changed","health.band_changed","scanner.scan_started","scanner.scan_completed"]
- `journal_count`: 21
- `scenario_error`: (null)
- `scan_exit_code`: 0
- `scan_result`: Clean
- `real_process_marker_exists`: True
- `action_request_count`: 0
- `action_result`: LastActionResult=null (no quarantine requested on a Clean result)
- `resume_evidence`: Clean result => no quarantine requested, file remains at its original path with SHA-256 unchanged (no hold escalation, no action)
- `original_exists_now`: True
- `original_sha256_readback`: 
- `payload_sha256_served`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `original_hash_matches_served_payload`: True
- `quarantine_file_count`: 0

## readback
- `source`: real scanner process exit code 0 + shipped ScannerService state + independent file/SHA-256 readback
- `composition`: shipped

## Reason (honest)
Real scanner process exited 0, result=Clean, ACTION_REQUEST_COUNT=0, no quarantine file, original payload still present with SHA-256 identical to the served bytes: clean result resumes with no action.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The scanner was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-scanner-report, plus --smoke-scanner-scenario/--smoke-scanner-exe/--smoke-scanner-quarantine); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/ScannerSmoke.cs. The scanner COMMAND SOURCE is an INJECTED test-mode custom command (a controlled real process that exits 0/2 with real stdout); the process, exit code, Gate decision, per-torrent opt-in and file MOVE/restore are all real. No real anti-virus engine is claimed.

