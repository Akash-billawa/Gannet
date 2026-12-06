# DP-88-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9534559+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-11: metadata-private stalled torrent => Ask-first, no auto recovery, no restart on the real engine (AD-88-04: Private and Unknown are never auto-recovered).

## measured
- `scenario`: private
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 26932
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40132/private.torrent --smoke-dir <disposable> --smoke-swarm-report <disposable> --smoke-swarm-scenario private
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\03d3f34984c049a58b3c41b3b95c1dbe
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\03d3f34984c049a58b3c41b3b95c1dbe\journal\observer-journal.db
- `torrent_sha256`: 9F48A5BD6C7AAC0030F78C86B70FBDDB726587BAC95AC8938B968291ABE4F7D3
- `shipped_engine_rpc`: [{"Key":"port","Value":8720},{"Key":"pid","Value":9480},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"SwarmSmoke/AutoSmokeSwarm"},{"Key":"SCENARIO_ARG","Value":"private"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"2e476c7fba9e1f30"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"True"},{"Key":"ENGINE_PID_BEFORE","Value":"9480"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"BT_TRACKER_BEFORE","Value":"(absent)"},{"Key":"TEST_CONFIG","Value":"window=500,dwell=500,speed=1024,cooldown=600000"},{"Key":"TICK_0","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_2","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_3","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_4","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_5","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_6","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_7","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_8","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_9","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"RECOVERY_REQUEST_COUNT","Value":"0"},{"Key":"APPLIED_COUNT","Value":"0"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"PRIVATE_MANUAL_APPLIED","Value":"False"},{"Key":"PRIVATE_MANUAL_GATE_REASON","Value":"ask-first-required"},{"Key":"GID_FINAL","Value":"2e476c7fba9e1f30"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\03d3f34984c049a58b3c41b3b95c1dbe\\downloads\\Torrents\\private.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"BT_TRACKER_FINAL_ON_INITIAL_GID","Value":"(absent)"},{"Key":"BT_TRACKER_FINAL","Value":"(absent)"},{"Key":"BT_MAX_PEERS_FINAL","Value":"55"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["2e476c7fba9e1f30"]
- `options_by_gid`: [{"Key":"2e476c7fba9e1f30","Value":{"bt-tracker":"(absent)","bt-max-peers":"55"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","swarm.config_changed","health.factor_unknown","swarm.stall_detected","swarm.gate_blocked","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 28
- `scenario_error`: (null)
- `privacy_source`: real metadata-private torrent (info.private=i1e) detected by shipped DownloadResolver; no test flag
- `row_is_private`: True
- `genuinely_stalled`: True
- `narrow_key_ticks`: [{"Key":"TICK_0","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_2","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_3","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_4","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_5","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_6","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_7","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_8","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_9","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"}]
- `auto_recovery_applied_count`: 0
- `manual_attempt_applied`: False
- `manual_attempt_gate_reason`: ask-first-required
- `gid_initial`: 2e476c7fba9e1f30
- `gid_final`: 2e476c7fba9e1f30
- `bt_tracker_readback`: (absent)
- `no_auto_restart`: True
- `gate_blocked_journal_rows`: 1

## readback
- `source`: real metadata-private torrent + real Gate decision (ask-first-required) + unchanged real gid/opt read-back
- `composition`: shipped

## Reason (honest)
Real private torrent (info.private=i1e) produced 0 auto recoveries; an explicit manual attempt was blocked by the real Gate with ask-first-required; gid and bt-tracker unchanged: no unauthorized restart or write.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

