# DP-87-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.7103483+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-12: Engine-down => inert on the real engine (no engine write, no new gid, no restart, no payload deletion; F6 holds no engine handle and adds zero background RPC).

## measured
- `scenario`: enginedown
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 31260
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:39907/payload.torrent --smoke-dir <disposable> --smoke-piece-report <disposable> --smoke-piece-mode HeadTail --smoke-piece-engine-down
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\38b4a737ae394f77a896eb155f18fe14
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\38b4a737ae394f77a896eb155f18fe14\journal\observer-journal.db
- `torrent_sha256`: E29CC726F7D85AE770B1A70985E773A6FA1781BEEB1244CEDC1FDB55B2C55ABC
- `torrent_web_seed`: http://127.0.0.1:39907/payload.bin
- `torrent_tracker`: http://127.0.0.1:39907/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":1131},{"Key":"pid","Value":48864},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"PiecePrioritySmoke/AutoSmokePiece"},{"Key":"MODE_ARG","Value":"HeadTail"},{"Key":"PRIVATE_ARG","Value":"False"},{"Key":"SECOND_ARG","Value":"False"},{"Key":"ENGINE_DOWN_ARG","Value":"True"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"d8ed64387422d8d0"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"48864"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"ENGINE_EXITED_BEFORE_KILL","Value":"False"},{"Key":"ENGINE_PID_AFTER","Value":"48864"},{"Key":"R1_TORRENT_ID","Value":"d8ed64387422d8d0"},{"Key":"R1_MODE","Value":"HeadTail"},{"Key":"R1_HEAD_BYTES","Value":"167772"},{"Key":"R1_TAIL_BYTES","Value":"167772"},{"Key":"R1_VALUE","Value":"head=167772,tail=167772"},{"Key":"R1_RESTART_REQUIRED","Value":"True"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_STATUS","Value":"Applied"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_SIZE_DEFERRED","Value":"False"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T06:53:02.6623341\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"d8ed64387422d8d0"},{"Key":"STATE_FINAL","Value":"Error"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\38b4a737ae394f77a896eb155f18fe14\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"DONE","Value":"1"}]
- `active_gids`: []
- `options_by_gid`: []
- `rpc_after_stop`: refused
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","piece.mode_changed","piece.restart_pending","gate.decision","settings.global_applied"]
- `journal_count`: 23
- `scenario_error`: (null)
- `engine_pid_before`: 48864
- `engine_process_really_killed_by_shipped_hook`: yes
- `engine_kill_note`: (none)
- `rpc_probe_after_stop`: refused
- `apply_gate_reason`: allowed
- `apply_applied_result`: True
- `gid_initial`: d8ed64387422d8d0
- `gid_final`: d8ed64387422d8d0
- `no_engine_write_no_new_gid`: True
- `payload_exists_after`: True
- `payload_bytes_after`: 8388608
- `narrow_keys_consumed`: []
- `f6_background_rpc_calls`: 0

## readback
- `source`: shipped app's OWN engine process really killed; RPC probe refused; F6 has no engine handle
- `note`: The Gate may still evaluate and journal restart_pending while the engine is down, but the shipped engine write path is a no-op: no gid change, no option written to any engine, no actual restart, payload preserved. 'Inert' here means no engine apply/write; the Gate decision itself is real and is disclosed (applied=true, reason=allowed).
- `composition`: shipped

## Reason (honest)
Real engine-down state measured: shipped engine killed, RPC refused, Gate-approved apply produced no gid change, no option write to any engine and no actual restart (restart_pending intent may be journaled, but the write path is inert), and payload preserved; F6 issues zero background RPC.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

