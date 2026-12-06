# DP-88-08 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T08:02:02.9489636+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.88/integration/Q88-engine-proofs.json
- **verdict**: PASS

## Claim
DP-08: additive tracker substitution read-back correct on the real engine — bt-tracker (getOption) contains the Gannet fallback list and the torrent's embedded announce URI is still present (torrent SHA-256 unchanged, engine still announces to the loopback tracker after restart).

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
- `fallback_trackers_configured`: ["http://tracker.opentrackr.org:1337/announce","udp://open.stealth.si:80/announce"]
- `bt_tracker_readback_on_final_gid`: http://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce
- `all_fallbacks_present`: True
- `embedded_announce_uri`: http://127.0.0.1:40132/announce
- `announce_requests_before_scenario`: 0
- `announce_requests_after_scenario`: 3
- `torrent_sha256_after_scenario`: 22D60D65C3A1A324F2C74E37E5B8533722FF30B4DF8E67B3FDDE202E50FD3FC7
- `embedded_announce_preserved`: True
- `additive_semantics`: aria2 bt-tracker appends Gannet fallbacks to the torrent's embedded announce URIs; embedded URIs are never removed (AD-88-02).

## readback
- `source`: real shipped-engine getOption read-back on the restarted gid + loopback tracker request count + torrent SHA-256
- `option_readback_on_gid`: 3b5a3a13b77a7626
- `composition`: shipped

## Reason (honest)
Real engine read-back contains all bundled Gannet fallback trackers; embedded announce preserved (SHA-256 identical, engine re-announced to the loopback tracker after restart).

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The recovery was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-swarm-report, plus --smoke-swarm-scenario/--smoke-swarm-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/SwarmSmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real; test-mode time injection and a shortened dwell are disclosed in the artifact.

