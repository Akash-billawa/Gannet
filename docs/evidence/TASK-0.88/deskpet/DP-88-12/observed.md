# DP-88-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9555852+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-12: Engine-down => inert on the real engine (no engine write, no new gid, no restart, no payload deletion; F2 holds no engine handle and adds zero background RPC).

## measured
- `scenario`: enginedown
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 44696
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40132/enginedown.torrent --smoke-dir <disposable> --smoke-swarm-report <disposable> --smoke-swarm-scenario enginedown --smoke-swarm-engine-down
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\4e75ddf25da240b18b2c1b9c7283a92b
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\4e75ddf25da240b18b2c1b9c7283a92b\journal\observer-journal.db
- `torrent_sha256`: 22D60D65C3A1A324F2C74E37E5B8533722FF30B4DF8E67B3FDDE202E50FD3FC7
- `shipped_engine_rpc`: [{"Key":"port","Value":8796},{"Key":"pid","Value":33952},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"SwarmSmoke/AutoSmokeSwarm"},{"Key":"SCENARIO_ARG","Value":"enginedown"},{"Key":"ENGINE_DOWN_ARG","Value":"True"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"565d2795d73b3e20"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"33952"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"BT_TRACKER_BEFORE","Value":"(absent)"},{"Key":"ENGINE_EXITED_BEFORE_KILL","Value":"False"},{"Key":"ENGINE_PID_AFTER","Value":"33952"},{"Key":"TEST_CONFIG","Value":"window=500,dwell=500,speed=1024,cooldown=600000"},{"Key":"RECOVERY_REQUEST_COUNT","Value":"0"},{"Key":"APPLIED_COUNT","Value":"0"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"DOWN_APPLIED","Value":"True"},{"Key":"DOWN_GATE_REASON","Value":"allowed"},{"Key":"APPLIED_COUNT_AFTER_DOWN","Value":"1"},{"Key":"GID_FINAL","Value":"565d2795d73b3e20"},{"Key":"STATE_FINAL","Value":"Error"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\4e75ddf25da240b18b2c1b9c7283a92b\\downloads\\Torrents\\stall.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"BT_TRACKER_FINAL_ON_INITIAL_GID","Value":"(no-engine)"},{"Key":"BT_TRACKER_FINAL","Value":"(no-engine)"},{"Key":"BT_MAX_PEERS_FINAL","Value":"(no-engine)"},{"Key":"DONE","Value":"1"}]
- `active_gids`: []
- `options_by_gid`: []
- `rpc_after_stop`: refused
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.config_changed","swarm.recovery_requested","swarm.restart_pending","gate.decision","settings.global_applied"]
- `journal_count`: 24
- `scenario_error`: (null)
- `engine_pid_before`: 33952
- `engine_exited_before_kill`: False
- `engine_process_really_killed_by_shipped_hook`: yes
- `engine_kill_note`: (none)
- `rpc_probe_after_stop`: refused
- `down_gate_reason`: allowed
- `down_applied_service_flag`: True
- `applied_count_after_down`: 1
- `gid_initial`: 565d2795d73b3e20
- `gid_final`: 565d2795d73b3e20
- `bt_tracker_final_readback`: (no-engine)
- `no_engine_write_no_new_gid`: True
- `payload_exists_after`: True
- `payload_bytes_before`: 8388608
- `payload_bytes_after`: 8388608
- `narrow_keys_consumed`: ["status","completedLength","downloadSpeed","connections","numSeeders"]
- `f2_background_rpc_calls`: 0

## readback
- `source`: shipped app's OWN engine process really killed; RPC probe refused; recovery produces no gid change, no option write to any engine and no actual restart
- `note`: The Gate may still evaluate and journal restart_pending while the engine is down, but the shipped engine write path is a no-op: no gid change, no option written to any engine, no actual restart, payload preserved. 'Inert' here means no engine apply/write; the Gate decision itself is real and is disclosed.
- `composition`: shipped

## Reason (honest)
Real engine-down state measured: shipped engine killed, RPC refused, recovery produced no gid change, no option write to any engine and no actual restart, payload bytes equal before/after; F2 issues zero background RPC.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

