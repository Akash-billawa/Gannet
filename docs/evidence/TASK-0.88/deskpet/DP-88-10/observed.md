# DP-88-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9519245+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-10: Gate cool-down suppression on the real engine (rapid 2nd request => cooldown-active, no 2nd restart/write).

## measured
- `scenario`: cooldown
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 17404
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40132/cooldown.torrent --smoke-dir <disposable> --smoke-swarm-report <disposable> --smoke-swarm-scenario cooldown
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0c6adef8fa2b44b59a8210fd38be1792
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0c6adef8fa2b44b59a8210fd38be1792\journal\observer-journal.db
- `torrent_sha256`: 22D60D65C3A1A324F2C74E37E5B8533722FF30B4DF8E67B3FDDE202E50FD3FC7
- `shipped_engine_rpc`: [{"Key":"port","Value":2827},{"Key":"pid","Value":29544},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"SwarmSmoke/AutoSmokeSwarm"},{"Key":"SCENARIO_ARG","Value":"cooldown"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"88518277ee536605"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"29544"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"BT_TRACKER_BEFORE","Value":"(absent)"},{"Key":"TEST_CONFIG","Value":"window=500,dwell=500,speed=1024,cooldown=600000"},{"Key":"TICK_0","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"R1_ACTION","Value":"SubstituteTrackers"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_RESTART_REQUIRED","Value":"True"},{"Key":"R1_TRACKER_COUNT","Value":"2"},{"Key":"R1_TRACKERS","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T08:01:31.1032091\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Stall detection is a Gannet heuristic over Observer narrow keys, not tracker-failure truth. Precise announce-failure detection needs the F16 log-tap (deferred, privacy-gated). Tracker recovery appends Gannet fallback trackers to the torrent\u0027s embedded announce list; it never removes embedded trackers. PEX/LSD are global add-time options and are advisory only \u2014 F2 never toggles them per torrent. Recovery is restart-scoped and Gate-budgeted (300 s cool-down, 6/day); latency is bounded by the cool-down and restart time, never instant or reactive-per-second. Private and Unknown-privacy torrents are never auto-recovered. A slow-but-healthy swarm can look stalled; dwell and multiple signals mitigate false positives, which are disclosed."},{"Key":"RECOVERY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"R2_APPLIED","Value":"False"},{"Key":"R2_GATE_REASON","Value":"cooldown-active"},{"Key":"RECOVERY_REQUEST_COUNT_AFTER2","Value":"2"},{"Key":"APPLIED_COUNT_AFTER2","Value":"1"},{"Key":"GID_FINAL","Value":"d50467bbf3ff5896"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0c6adef8fa2b44b59a8210fd38be1792\\downloads\\Torrents\\stall.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"BT_TRACKER_FINAL_ON_INITIAL_GID","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"BT_TRACKER_FINAL","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"BT_MAX_PEERS_FINAL","Value":"55"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["d50467bbf3ff5896"]
- `options_by_gid`: [{"Key":"d50467bbf3ff5896","Value":{"bt-tracker":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce","bt-max-peers":"55"}},{"Key":"88518277ee536605","Value":{"bt-tracker":"(absent)","bt-max-peers":"55"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","swarm.config_changed","health.factor_unknown","swarm.stall_detected","swarm.recovery_requested","swarm.restart_pending","swarm.gate_blocked","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 31
- `scenario_error`: (null)
- `first_applied`: True
- `first_gate_reason`: allowed
- `second_applied`: False
- `second_gate_reason`: cooldown-active
- `recovery_request_count_after_first`: 1
- `recovery_request_count_after_second`: 2
- `applied_count_after_first`: 1
- `applied_count_after_second`: 1
- `restart_pending_journal_rows`: 1
- `shipped_audit_swarm_lines`: ["2026-11-22T08:01:29.4815783Z pid=17404 swarm-recovery: gid=88518277ee536605 trackers=2 reason=allowed additive=true","2026-11-22T08:01:29.5525189Z pid=17404 per-torrent-restart: row=stall.bin reason=swarm-recovery: allowed enginePid=29544 oldGid=88518277ee536605"]

## readback
- `source`: shipped Gate decision (SwarmRecoveryResult.GateReason) + shipped journal/audit showing no 2nd attributed write
- `composition`: shipped

## Reason (honest)
Rapid second recovery request was suppressed by the Gate with reason=cooldown-active: request count incremented but applied count did not, only one restart_pending row, no second engine write.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

