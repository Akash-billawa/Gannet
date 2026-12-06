# DP-88-09 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9507901+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: no recovery when there is no stall (Rarest-equivalent: no write) — a genuinely advancing real torrent produces no swarm recovery request, no write, no restart, no swarm.stall_detected journal row.

## measured
- `scenario`: nostall (genuinely advancing real torrent)
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 49008
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40132/nostall.torrent --smoke-dir <disposable> --smoke-swarm-report <disposable> --smoke-swarm-scenario nostall
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ce67fca1ce70483fb0bdb19ba625be55
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ce67fca1ce70483fb0bdb19ba625be55\journal\observer-journal.db
- `torrent_sha256`: DCEB90824F69DC6DF0BD98953D7151F32142AF76E0D15662450DBECDC23F020B
- `shipped_engine_rpc`: [{"Key":"port","Value":12418},{"Key":"pid","Value":41768},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"SwarmSmoke/AutoSmokeSwarm"},{"Key":"SCENARIO_ARG","Value":"nostall"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"9"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"44eca85cc548b598"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"41768"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"BT_TRACKER_BEFORE","Value":"(absent)"},{"Key":"TEST_CONFIG","Value":"window=500,dwell=500,speed=1024,cooldown=600000"},{"Key":"TICK_0","Value":"status=active,completed=16384,speed=167183,conns=1,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=65536,speed=144991,conns=1,seeds=0"},{"Key":"TICK_2","Value":"status=active,completed=98304,speed=122268,conns=1,seeds=0"},{"Key":"TICK_3","Value":"status=active,completed=131072,speed=113580,conns=1,seeds=0"},{"Key":"TICK_4","Value":"status=active,completed=163840,speed=108791,conns=1,seeds=0"},{"Key":"TICK_5","Value":"status=active,completed=212992,speed=114696,conns=1,seeds=0"},{"Key":"TICK_6","Value":"status=active,completed=245760,speed=111203,conns=1,seeds=0"},{"Key":"TICK_7","Value":"status=active,completed=294912,speed=115110,conns=1,seeds=0"},{"Key":"TICK_8","Value":"status=active,completed=327680,speed=112488,conns=1,seeds=0"},{"Key":"TICK_9","Value":"status=active,completed=360448,speed=110465,conns=1,seeds=0"},{"Key":"RECOVERY_REQUEST_COUNT","Value":"0"},{"Key":"APPLIED_COUNT","Value":"0"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"44eca85cc548b598"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ce67fca1ce70483fb0bdb19ba625be55\\downloads\\Torrents\\flow.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"BT_TRACKER_FINAL_ON_INITIAL_GID","Value":"(absent)"},{"Key":"BT_TRACKER_FINAL","Value":"(absent)"},{"Key":"BT_MAX_PEERS_FINAL","Value":"55"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["44eca85cc548b598"]
- `options_by_gid`: [{"Key":"44eca85cc548b598","Value":{"bt-tracker":"(absent)","bt-max-peers":"55"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","swarm.config_changed","swarm.stall_detected","health.score_changed","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 29
- `scenario_error`: (null)
- `recovery_request_count`: 0
- `applied_count`: 0
- `blocked_count`: 0
- `gid_initial`: 44eca85cc548b598
- `gid_final`: 44eca85cc548b598
- `bt_tracker_readback`: (absent)
- `option_absent_or_empty`: True
- `narrow_key_ticks`: [{"Key":"TICK_0","Value":"status=active,completed=16384,speed=167183,conns=1,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=65536,speed=144991,conns=1,seeds=0"},{"Key":"TICK_2","Value":"status=active,completed=98304,speed=122268,conns=1,seeds=0"},{"Key":"TICK_3","Value":"status=active,completed=131072,speed=113580,conns=1,seeds=0"},{"Key":"TICK_4","Value":"status=active,completed=163840,speed=108791,conns=1,seeds=0"},{"Key":"TICK_5","Value":"status=active,completed=212992,speed=114696,conns=1,seeds=0"},{"Key":"TICK_6","Value":"status=active,completed=245760,speed=111203,conns=1,seeds=0"},{"Key":"TICK_7","Value":"status=active,completed=294912,speed=115110,conns=1,seeds=0"},{"Key":"TICK_8","Value":"status=active,completed=327680,speed=112488,conns=1,seeds=0"},{"Key":"TICK_9","Value":"status=active,completed=360448,speed=110465,conns=1,seeds=0"}]
- `journal_swarm_kinds`: ["swarm.config_changed","swarm.stall_detected"]
- `swarm_stall_evidence`: ["{\u0022reason\u0022:\u0022baseline-established\u0022,\u0022can_determine\u0022:true,\u0022sub_signals\u0022:[\u0022numSeeders=0\u0022],\u0022privacy\u0022:\u0022Public\u0022,\u0022stall\u0022:false}","{\u0022reason\u0022:\u0022progress-advancing\u0022,\u0022can_determine\u0022:true,\u0022sub_signals\u0022:[\u0022numSeeders=0\u0022],\u0022privacy\u0022:\u0022Public\u0022,\u0022stall\u0022:false}"]
- `no_stall_verdict_all_rows_stall_false`: True

## readback
- `source`: shipped service counters + real getOption read-back on the unchanged gid + shipped journal
- `composition`: shipped

## Reason (honest)
Non-stalled real torrent: 0 recovery requests, 0 applies, gid unchanged, bt-tracker not written, no swarm.* journal rows.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

