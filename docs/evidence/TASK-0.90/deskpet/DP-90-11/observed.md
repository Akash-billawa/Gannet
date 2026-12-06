# DP-90-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; INJECTED scanner command source where noted; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T11:00:50.2721367+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json
- **verdict**: PASS

## Claim
DP-11: Gate cool-down suppression on rapid completions (<=1 quarantine). Two immediate quarantine requirements through the shipped Gate: first allowed, second blocked cooldown-active; request count increments, applied count does not, only one file MOVE.

## measured
- `scenario`: cooldown
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 24216
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40686/payload.torrent --smoke-dir <disposable> --smoke-scanner-report <disposable> --smoke-scanner-scenario cooldown --smoke-scanner-exe C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --smoke-scanner-quarantine <disposable>
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d33b7292397f462d8eed58a43f857440
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d33b7292397f462d8eed58a43f857440\journal\observer-journal.db
- `torrent_sha256`: 86BA62171490948C8CC32E32BD71D0157E1778B8E28CB3927ACF11C649986065
- `torrent_web_seed`: http://127.0.0.1:40686/payload.bin
- `torrent_tracker`: http://127.0.0.1:40686/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":10367},{"Key":"pid","Value":51188},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"ScannerSmoke/AutoSmokeScanner"},{"Key":"SCENARIO_ARG","Value":"cooldown"},{"Key":"HOST_WIRED","Value":"True"},{"Key":"INJECTED_SOURCE","Value":"test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real"},{"Key":"CUSTOM_TEMPLATE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\scannerengine\\bin\\Release\\net8.0-windows\\scannerengine.exe --scanner-exit 2 --scanner-threat EICAR-Test-Signature --scanner-marker C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d33b7292397f462d8eed58a43f857440\\scanner-process.marker {path}"},{"Key":"CONFIG_VALID","Value":"True"},{"Key":"AUTO_QUARANTINE","Value":"True"},{"Key":"QUARANTINE_DIR","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d33b7292397f462d8eed58a43f857440\\Quarantine"},{"Key":"OPTIN_RECORDED","Value":"True"},{"Key":"OPTIN_IS_APPROVED","Value":"True"},{"Key":"LEGACY_AV_ENABLED","Value":"True"},{"Key":"WAIT_TICKS","Value":"2"},{"Key":"ROW_COUNT","Value":"1"},{"Key":"ROW_SNAPSHOT_FIRST","Value":"torrent::Running:payload.bin"},{"Key":"ROW_SNAPSHOT_LAST","Value":"torrent::Running:payload.bin"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":""},{"Key":"FILESIZE","Value":"0"},{"Key":"TORRENT_ID","Value":"payload.bin"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d33b7292397f462d8eed58a43f857440\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"False"},{"Key":"PAYLOAD_SHA256_BEFORE","Value":""},{"Key":"COMPLETION_TICKS","Value":"28"},{"Key":"STATE_AT_COMPLETION","Value":"Completed"},{"Key":"LEGACY_AV_RAN","Value":"False"},{"Key":"COMPLETION_COUNT","Value":"1"},{"Key":"SCAN_RESULT","Value":"ThreatDetected"},{"Key":"SCAN_EXIT_CODE","Value":"2"},{"Key":"SCAN_THREAT_COUNT","Value":"1"},{"Key":"SCAN_THREAT_NAMES","Value":"Threat detected: EICAR-Test-Signature"},{"Key":"SCAN_MARKER_EXISTS","Value":"True"},{"Key":"ACTION","Value":"Quarantine"},{"Key":"ACTION_APPLIED","Value":"True"},{"Key":"GATE_REASON","Value":"allowed"},{"Key":"RECORDED_OPT_IN","Value":"True"},{"Key":"ACTION_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"QUARANTINE_FILE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d33b7292397f462d8eed58a43f857440\\Quarantine\\20261122110039_payload.bin"},{"Key":"ORIGINAL_EXISTS_AFTER_QUARANTINE","Value":"False"},{"Key":"QUARANTINE_BYTES","Value":"2097152"},{"Key":"QUARANTINE_SHA256","Value":"6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC"},{"Key":"R2_APPLIED","Value":"False"},{"Key":"R2_GATE_REASON","Value":"cooldown-active"},{"Key":"ACTION_REQUEST_COUNT_AFTER2","Value":"2"},{"Key":"APPLIED_COUNT_AFTER2","Value":"1"},{"Key":"BLOCKED_COUNT_AFTER2","Value":"1"},{"Key":"GID_FINAL","Value":"edb9041f6884c275"},{"Key":"STATE_FINAL","Value":"Completed"},{"Key":"PAYLOAD_EXISTS","Value":"False"},{"Key":"DONE","Value":"1"}]
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","scanner.config_changed","scanner.flag_changed","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.stall_detected","health.score_changed","health.band_changed","scanner.scan_started","scanner.scan_completed","scanner.quarantine_completed","scanner.quarantine_requested"]
- `journal_count`: 24
- `scenario_error`: (null)
- `trigger`: first quarantine from natural completion; second immediate quarantine request via shipped ScannerHost.RequestQuarantine (INJECTED trigger, proxy for a rapid second completion); both evaluated by the SAME real Gate
- `first_applied`: True
- `first_gate_reason`: allowed
- `second_applied`: False
- `second_gate_reason`: cooldown-active
- `action_request_count_after_first`: 1
- `action_request_count_after_second`: 2
- `applied_count_after_first`: 1
- `applied_count_after_second`: 1
- `blocked_count_after_second`: 1
- `quarantine_file_count`: 1
- `quarantine_hash_matches`: True
- `scanner_journal_kinds`: ["scanner.config_changed","scanner.flag_changed","scanner.scan_started","scanner.scan_completed","scanner.quarantine_completed","scanner.quarantine_requested"]

## readback
- `source`: shipped Gate decisions (FileActionResult.GateReason) + applied/blocked counters + quarantine directory readback (<=1 file)
- `composition`: shipped

## Reason (honest)
Rapid second quarantine request was suppressed by the real Gate with reason=cooldown-active: request count incremented but applied count did not, only one quarantine MOVE (<=1 file), payload preserved byte-identically in quarantine.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The scanner was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-scanner-report, plus --smoke-scanner-scenario/--smoke-scanner-exe/--smoke-scanner-quarantine); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/ScannerSmoke.cs. The scanner COMMAND SOURCE is an INJECTED test-mode custom command (a controlled real process that exits 0/2 with real stdout); the process, exit code, Gate decision, per-torrent opt-in and file MOVE/restore are all real. No real anti-virus engine is claimed.

