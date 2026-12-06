# DP-90-07 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; INJECTED scanner command source where noted; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T11:00:50.2585268+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.90/integration/Q90-engine-proofs.json
- **verdict**: PASS

## Claim
DP-07 (GOV-83-03/G14, load-bearing): SHIPPED Gannet.Shell.exe + real torrent => SettingsService ctor -> ScannerHost -> ScannerService.Gate -> ScanRequested -> DownloadManager.ScannerHook (real process, ArgumentList, real exit code) -> RecordScanResult -> Gate -> ActionPublished -> DownloadManager.ScannerFileHook (real File.Move) is live; payload preserved in quarantine, 0 C1, 0 forbidden kinds from the scanner path, no new polling loop, legacy AV superseded when MasterEnabled. Harness composition is NOT used.

## measured
- `scenario`: threat
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 39876
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40686/payload.torrent --smoke-dir <disposable> --smoke-scanner-report <disposable> --smoke-scanner-scenario threat --smoke-scanner-exe C:\Users\Akash\AppData\Local\Temp\opencode\scannerengine\bin\Release\net8.0-windows\scannerengine.exe --smoke-scanner-quarantine <disposable>
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\806ba2f5efd94969bba2c5eec442c777
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\806ba2f5efd94969bba2c5eec442c777\journal\observer-journal.db
- `torrent_sha256`: 86BA62171490948C8CC32E32BD71D0157E1778B8E28CB3927ACF11C649986065
- `torrent_web_seed`: http://127.0.0.1:40686/payload.bin
- `torrent_tracker`: http://127.0.0.1:40686/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":59343},{"Key":"pid","Value":23472},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"ScannerSmoke/AutoSmokeScanner"},{"Key":"SCENARIO_ARG","Value":"threat"},{"Key":"HOST_WIRED","Value":"True"},{"Key":"INJECTED_SOURCE","Value":"test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real"},{"Key":"CUSTOM_TEMPLATE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\scannerengine\\bin\\Release\\net8.0-windows\\scannerengine.exe --scanner-exit 2 --scanner-threat EICAR-Test-Signature --scanner-marker C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\806ba2f5efd94969bba2c5eec442c777\\scanner-process.marker {path}"},{"Key":"CONFIG_VALID","Value":"True"},{"Key":"AUTO_QUARANTINE","Value":"True"},{"Key":"QUARANTINE_DIR","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\806ba2f5efd94969bba2c5eec442c777\\Quarantine"},{"Key":"OPTIN_RECORDED","Value":"True"},{"Key":"OPTIN_IS_APPROVED","Value":"True"},{"Key":"LEGACY_AV_ENABLED","Value":"True"},{"Key":"WAIT_TICKS","Value":"2"},{"Key":"ROW_COUNT","Value":"1"},{"Key":"ROW_SNAPSHOT_FIRST","Value":"torrent::Running:payload.bin"},{"Key":"ROW_SNAPSHOT_LAST","Value":"torrent::Running:payload.bin"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":""},{"Key":"FILESIZE","Value":"0"},{"Key":"TORRENT_ID","Value":"payload.bin"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\806ba2f5efd94969bba2c5eec442c777\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"False"},{"Key":"PAYLOAD_SHA256_BEFORE","Value":""},{"Key":"COMPLETION_TICKS","Value":"28"},{"Key":"STATE_AT_COMPLETION","Value":"Completed"},{"Key":"LEGACY_AV_RAN","Value":"False"},{"Key":"COMPLETION_COUNT","Value":"1"},{"Key":"SCAN_RESULT","Value":"ThreatDetected"},{"Key":"SCAN_EXIT_CODE","Value":"2"},{"Key":"SCAN_THREAT_COUNT","Value":"1"},{"Key":"SCAN_THREAT_NAMES","Value":"Threat detected: EICAR-Test-Signature"},{"Key":"SCAN_MARKER_EXISTS","Value":"True"},{"Key":"ACTION","Value":"Quarantine"},{"Key":"ACTION_APPLIED","Value":"True"},{"Key":"GATE_REASON","Value":"allowed"},{"Key":"RECORDED_OPT_IN","Value":"True"},{"Key":"ACTION_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"QUARANTINE_FILE","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\806ba2f5efd94969bba2c5eec442c777\\Quarantine\\20261122110026_payload.bin"},{"Key":"ORIGINAL_EXISTS_AFTER_QUARANTINE","Value":"False"},{"Key":"QUARANTINE_BYTES","Value":"2097152"},{"Key":"QUARANTINE_SHA256","Value":"6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC"},{"Key":"GID_FINAL","Value":"364a58c0625312b3"},{"Key":"STATE_FINAL","Value":"Completed"},{"Key":"PAYLOAD_EXISTS","Value":"False"},{"Key":"DONE","Value":"1"}]
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","scanner.config_changed","scanner.flag_changed","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.stall_detected","health.score_changed","health.band_changed","scanner.scan_started","scanner.scan_completed","scanner.quarantine_completed"]
- `journal_count`: 23
- `scenario_error`: (null)
- `shipped_composition_anchors`: SettingsService.cs:159 Scanner=new ScannerHost; :160-162 ScannerQuarantineDirectory; ScannerHost.cs:23-25 ScanRequested/ActionPublished/ScannerCompletionHook subscribe; DownloadManager.cs:108-114 hooks; :130-132 real process + File.Move; MainWindow.xaml.cs:3519 RunAvScan supersession guard
- `runtime_hook`: ScannerSmoke/AutoSmokeScanner
- `host_wired`: True
- `completion_state`: Completed
- `completion_count`: 1
- `real_process_marker_exists`: True
- `scan_exit_code`: 2
- `scan_result`: ThreatDetected
- `scan_threat_count`: 1
- `scan_threat_names`: Threat detected: EICAR-Test-Signature
- `gate_reason`: allowed
- `action`: Quarantine
- `action_applied`: True
- `recorded_opt_in`: True
- `original_exists_after_quarantine`: False
- `quarantine_file`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\806ba2f5efd94969bba2c5eec442c777\Quarantine\20261122110026_payload.bin
- `quarantine_file_exists_readback`: True
- `payload_sha256_before`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `quarantine_sha256_readback`: 6932FD31E5DAF4739B9FA78FF777B2831B0995CC1D0B0093CAC80601902013BC
- `quarantine_hash_matches_served_payload`: True
- `scanner_journal_kinds`: ["scanner.config_changed","scanner.flag_changed","scanner.scan_started","scanner.scan_completed","scanner.quarantine_completed"]
- `forbidden_kinds_from_scanner_path`: []
- `c1_scanner_registrations`: 0
- `shipped_audit_scanner_lines`: ["2026-11-22T11:00:26.2449540Z pid=39876 scanner: gid=payload.bin exit=2 result=ThreatDetected","2026-11-22T11:00:26.2603356Z pid=39876 scanner: quarantine MOVE gid=payload.bin dest=C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\806ba2f5efd94969bba2c5eec442c777\\Quarantine\\20261122110026_payload.bin"]
- `legacy_av_ran`: False
- `legacy_process_marker_exists`: False
- `new_polling_loop`: 0
- `polling_source_anchor`: ScannerHost.cs subscribes only DownloadManager.ScannerCompletionHook (no Timer/DispatcherTimer); ScannerNarrowKeys.Consumed is empty
- `narrow_keys_consumed`: []
- `rpc_methods_issued_by_harness_readback`: ["aria2.getVersion"]

## readback
- `source`: SHIPPED app's OWN observer-journal.db scanner.* rows, audit, real process marker, and independent SHA-256 readback of the moved payload
- `composition`: shipped
- `qualifier`: shipped

## Reason (honest)
SHIPPED composition root proven: natural real completion, real scanner process started (marker), real exit code 2 with parsed threat name, Gate reason=allowed, recorded opt-in, real File.Move to quarantine with SHA-256 equal to the served payload, original path vacated, no C1 registration, no forbidden kinds from the scanner path, zero new polling loop, legacy AV superseded (LEGACY_AV_RAN=False).

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The scanner was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-scanner-report, plus --smoke-scanner-scenario/--smoke-scanner-exe/--smoke-scanner-quarantine); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/ScannerSmoke.cs. The scanner COMMAND SOURCE is an INJECTED test-mode custom command (a controlled real process that exits 0/2 with real stdout); the process, exit code, Gate decision, per-torrent opt-in and file MOVE/restore are all real. No real anti-virus engine is claimed.

