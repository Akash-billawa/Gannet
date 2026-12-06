# DP-88-07 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9422380+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-07 (GOV-83-03/G14, load-bearing): SHIPPED Gannet.Shell.exe + real stalled torrent => SettingsService ctor -> SwarmRecoveryHost -> SwarmRecoveryService.Gate -> RecoveryPublished -> DownloadManager.SwarmRecoveryHook is live and Gate reason=allowed; journal swarm.recovery_requested + swarm.restart_pending; gid changed across restart; additive bt-tracker read back from the real engine with Gannet fallbacks; payload preserved; 0 C1 swarm registrations; 0 health.*/piece.* from the swarm path. Harness composition is NOT used.

## measured
- `scenario`: recover
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 19340
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40132/recover.torrent --smoke-dir <disposable> --smoke-swarm-report <disposable> --smoke-swarm-scenario recover
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\8c2cda0ce8d54d7ebeba0b741f2734f7
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\8c2cda0ce8d54d7ebeba0b741f2734f7\journal\observer-journal.db
- `torrent_sha256`: 22D60D65C3A1A324F2C74E37E5B8533722FF30B4DF8E67B3FDDE202E50FD3FC7
- `shipped_engine_rpc`: [{"Key":"port","Value":59450},{"Key":"pid","Value":31968},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"SwarmSmoke/AutoSmokeSwarm"},{"Key":"SCENARIO_ARG","Value":"recover"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"58a1042045df669b"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"31968"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"BT_TRACKER_BEFORE","Value":"(absent)"},{"Key":"TEST_CONFIG","Value":"window=500,dwell=500,speed=1024,cooldown=600000"},{"Key":"TICK_0","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"R1_ACTION","Value":"SubstituteTrackers"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_RESTART_REQUIRED","Value":"True"},{"Key":"R1_TRACKER_COUNT","Value":"2"},{"Key":"R1_TRACKERS","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T08:01:07.4708427\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Stall detection is a Gannet heuristic over Observer narrow keys, not tracker-failure truth. Precise announce-failure detection needs the F16 log-tap (deferred, privacy-gated). Tracker recovery appends Gannet fallback trackers to the torrent\u0027s embedded announce list; it never removes embedded trackers. PEX/LSD are global add-time options and are advisory only \u2014 F2 never toggles them per torrent. Recovery is restart-scoped and Gate-budgeted (300 s cool-down, 6/day); latency is bounded by the cool-down and restart time, never instant or reactive-per-second. Private and Unknown-privacy torrents are never auto-recovered. A slow-but-healthy swarm can look stalled; dwell and multiple signals mitigate false positives, which are disclosed."},{"Key":"RECOVERY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"3b5a3a13b77a7626"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\8c2cda0ce8d54d7ebeba0b741f2734f7\\downloads\\Torrents\\stall.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"BT_TRACKER_FINAL_ON_INITIAL_GID","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"BT_TRACKER_FINAL","Value":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce"},{"Key":"BT_MAX_PEERS_FINAL","Value":"55"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["3b5a3a13b77a7626"]
- `options_by_gid`: [{"Key":"3b5a3a13b77a7626","Value":{"bt-tracker":"http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce","bt-max-peers":"55"}},{"Key":"58a1042045df669b","Value":{"bt-tracker":"(absent)","bt-max-peers":"55"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","swarm.config_changed","health.factor_unknown","swarm.stall_detected","swarm.recovery_requested","swarm.restart_pending","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 30
- `scenario_error`: (null)
- `shipped_composition_anchors`: SettingsService.cs:139 Swarm=new SwarmRecoveryHost; :140 SwarmPollHook->Swarm.OnEnginePoll; :141 RecoveryPublished->DownloadManager.SwarmRecoveryHook; DownloadManager.cs:113-114 SwarmPrivacyHook/SwarmRecoveryHook bind; :4008-4021 ApplySwarmTrackerRecoveryAsync (AdditionalTrackers + RestartTorrentRowAsync)
- `runtime_hook`: SwarmSmoke/AutoSmokeSwarm
- `scenario_arg`: recover
- `test_config`: window=500,dwell=500,speed=1024,cooldown=600000
- `narrow_key_ticks`: [{"Key":"TICK_0","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"},{"Key":"TICK_1","Value":"status=active,completed=0,speed=0,conns=0,seeds=0"}]
- `gate_reason`: allowed
- `gate_allowed`: True
- `action`: SubstituteTrackers
- `trackers_requested`: http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce
- `restart_required`: True
- `gid_initial`: 58a1042045df669b
- `gid_final`: 3b5a3a13b77a7626
- `journal_swarm_kinds`: ["swarm.config_changed","swarm.stall_detected","swarm.recovery_requested","swarm.restart_pending"]
- `c1_swarm_registrations`: 0
- `health_piece_kinds_from_swarm_path`: []
- `piece_kinds_in_journal`: []
- `shipped_audit_swarm_lines`: ["2026-11-22T08:01:05.8516336Z pid=19340 swarm-recovery: gid=58a1042045df669b trackers=2 reason=allowed additive=true","2026-11-22T08:01:05.9236931Z pid=19340 per-torrent-restart: row=stall.bin reason=swarm-recovery: allowed enginePid=31968 oldGid=58a1042045df669b"]
- `payload_exists_before_restart`: True
- `payload_exists_after_restart`: True
- `payload_bytes_before`: 8388608
- `payload_bytes_after`: 8388608
- `narrow_keys_consumed`: ["status","completedLength","downloadSpeed","connections","numSeeders"]
- `rpc_methods_issued_by_harness_readback`: ["aria2.getVersion","aria2.tellActive","aria2.getOption"]
- `bt_tracker_readback_on_final_gid`: http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce

## readback
- `source`: SHIPPED app's OWN observer-journal.db swarm.* rows AND its OWN aria2c getOption/tellActive
- `option_readback_on_gid`: 3b5a3a13b77a7626
- `option_readback_value`: http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce
- `composition`: shipped

## Reason (honest)
SHIPPED composition root proven: Gate reason=allowed on a genuine stall (real narrow keys), swarm.recovery_requested + swarm.restart_pending journaled, real gid changed across restart, additive Gannet fallback trackers read back from the shipped engine's getOption, payload bytes equal before/after, zero C1 swarm registrations, zero health/piece kinds from the swarm path.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

