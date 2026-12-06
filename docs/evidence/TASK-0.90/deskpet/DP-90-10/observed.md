# DP-90-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; INJECTED scanner command source where noted; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T11:00:50.2705743+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json
- **verdict**: PASS

## Claim
DP-10: quarantine MOVE + restore: real File.Move of the payload into the quarantine directory, then a user-initiated Gate-routed restore moving it back; both paths and SHA-256 verified, nothing deleted.

## measured
- `scenario`: restore
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 33816
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40686/payload.torrent --smoke-dir <disposable> --smoke-scanner-report <disposable> --smoke-scanner-scenario restore --smoke-scanner-exe C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --smoke-scanner-quarantine <disposable>
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\06af3609b664483b844e4491ee823aac
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\06af3609b664483b844e4491ee823aac\journal\observer-journal.db
- `torrent_sha256`: 86BA62171490948C8CC32E32BD71D0157E1778B8E28CB3927ACF11C649986065
- `torrent_web_seed`: http://127.0.0.1:40686/payload.bin
- `torrent_tracker`: http://127.0.0.1:40686/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":10308},{"Key":"pid","Value":24912},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"ScannerSmoke/AutoSmokeScanner"},{"Key":"SCENARIO_ARG","Value":"restore"},{"Key":"HOST_WIRED","Value":"True"},{"Key":"INJECTED_SOURCE","Value":"test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real"},{"Key":"CUSTOM_TEMPLATE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\scannerengine\\bin\\Release\\net8.0-windows\\scannerengine.exe --scanner-exit 2 --scanner-threat EICAR-Test-Signature --scanner-marker C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\scanner-process.marker {path}"},{"Key":"CONFIG_VALID","Value":"True"},{"Key":"AUTO_QUARANTINE","Value":"True"},{"Key":"QUARANTINE_DIR","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\Quarantine"},{"Key":"OPTIN_RECORDED","Value":"True"},{"Key":"OPTIN_IS_APPROVED","Value":"True"},{"Key":"LEGACY_AV_ENABLED","Value":"True"},{"Key":"WAIT_TICKS","Value":"2"},{"Key":"ROW_COUNT","Value":"1"},{"Key":"ROW_SNAPSHOT_FIRST","Value":"torrent::Running:payload.bin"},{"Key":"ROW_SNAPSHOT_LAST","Value":"torrent::Running:payload.bin"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":""},{"Key":"FILESIZE","Value":"0"},{"Key":"TORRENT_ID","Value":"payload.bin"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"False"},{"Key":"PAYLOAD_SHA256_BEFORE","Value":""},{"Key":"COMPLETION_TICKS","Value":"27"},{"Key":"STATE_AT_COMPLETION","Value":"Completed"},{"Key":"LEGACY_AV_RAN","Value":"False"},{"Key":"COMPLETION_COUNT","Value":"1"},{"Key":"SCAN_RESULT","Value":"ThreatDetected"},{"Key":"SCAN_EXIT_CODE","Value":"2"},{"Key":"SCAN_THREAT_COUNT","Value":"1"},{"Key":"SCAN_THREAT_NAMES","Value":"Threat detected: EICAR-Test-Signature"},{"Key":"SCAN_MARKER_EXISTS","Value":"True"},{"Key":"ACTION","Value":"Quarantine"},{"Key":"ACTION_APPLIED","Value":"True"},{"Key":"GATE_REASON","Value":"allowed"},{"Key":"RECORDED_OPT_IN","Value":"True"},{"Key":"ACTION_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"QUARANTINE_FILE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\Quarantine\\20261122110032_payload.bin"},{"Key":"ORIGINAL_EXISTS_AFTER_QUARANTINE","Value":"False"},{"Key":"QUARANTINE_BYTES","Value":"2097152"},{"Key":"QUARANTINE_SHA256","Value":"6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC"},{"Key":"INJECTED_CLOCK","Value":"restore Gate evaluation at quarantine_time\u002B301s (test-mode only) to satisfy the real 300s cool-down; Gate decision \u002B File.Move are real"},{"Key":"RESTORE_ORIGINAL_EXISTS","Value":"True"},{"Key":"RESTORE_QUARANTINE_EXISTS","Value":"False"},{"Key":"RESTORE_GATE_REASON","Value":"allowed"},{"Key":"RESTORE_APPLIED","Value":"True"},{"Key":"RESTORE_BYTES","Value":"2097152"},{"Key":"RESTORE_SHA256","Value":"6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC"},{"Key":"ACTION_REQUEST_COUNT_AFTER_RESTORE","Value":"2"},{"Key":"APPLIED_COUNT_AFTER_RESTORE","Value":"2"},{"Key":"GID_FINAL","Value":"304e4325b8406808"},{"Key":"STATE_FINAL","Value":"Completed"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"DONE","Value":"1"}]
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","scanner.config_changed","scanner.flag_changed","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.stall_detected","health.score_changed","health.band_changed","scanner.scan_started","scanner.scan_completed","scanner.quarantine_completed","scanner.restore_completed"]
- `journal_count`: 24
- `scenario_error`: (null)
- `original_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\06af3609b664483b844e4491ee823aac\downloads\Torrents\payload.bin
- `quarantine_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\06af3609b664483b844e4491ee823aac\Quarantine\20261122110032_payload.bin
- `original_exists_after_quarantine`: False
- `quarantine_file_exists_during_quarantine`: True
- `quarantine_file_exists_at_end`: False
- `quarantine_end_note`: After the restore MOVE the quarantine path is intentionally empty; the quarantine SHA-256/BYTES below were recorded by the shipped hook while the file was in quarantine.
- `quarantine_bytes`: 2097152
- `quarantine_sha256_recorded_before_restore`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `payload_sha256_served`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `quarantine_hash_matches_served_payload`: True
- `restore_gate_reason`: allowed
- `restore_applied`: True
- `restore_original_exists`: True
- `restore_quarantine_exists`: False
- `restore_sha256`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `restore_hash_matches`: True
- `no_deletion`: File.Move used in both directions (DownloadManager.cs:4080 quarantine, :4091 restore); no File.Delete anywhere in the scanner path
- `shipped_audit_scanner_lines`: ["2026-11-22T11:00:32.5104077Z pid=33816 scanner: gid=payload.bin exit=2 result=ThreatDetected","2026-11-22T11:00:32.5257619Z pid=33816 scanner: quarantine MOVE gid=payload.bin dest=C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\Quarantine\\20261122110032_payload.bin","2026-11-22T11:00:32.5458980Z pid=33816 scanner: restore MOVE gid=payload.bin dest=C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\06af3609b664483b844e4491ee823aac\\downloads\\Torrents\\payload.bin"]

## readback
- `source`: independent file presence + SHA-256 readback at original and quarantine paths, plus shipped Gate decisions/audit
- `composition`: shipped

## Reason (honest)
Quarantine MOVE vacated the original path and placed a byte-identical (SHA-256) file in the quarantine dir; user-initiated restore was Gate-approved (allowed) and moved the byte-identical file back, vacating the quarantine path. No deletion.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The scanner was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-scanner-report, plus --smoke-scanner-scenario/--smoke-scanner-exe/--smoke-scanner-quarantine); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/ScannerSmoke.cs. The scanner COMMAND SOURCE is an INJECTED test-mode custom command (a controlled real process that exits 0/2 with real stdout); the process, exit code, Gate decision, per-torrent opt-in and file MOVE/restore are all real. No real anti-virus engine is claimed.

