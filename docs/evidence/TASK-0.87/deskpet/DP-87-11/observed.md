# DP-87-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.7092621+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-11: Private tracker => Ask-first, no auto restart on the real engine.

## measured
- `scenario`: private
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 17856
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:39907/payload.torrent --smoke-dir <disposable> --smoke-piece-report <disposable> --smoke-piece-mode HeadTail --smoke-piece-private
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6a2d11dbd9124a54b3531cd37a302d2a
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6a2d11dbd9124a54b3531cd37a302d2a\journal\observer-journal.db
- `torrent_sha256`: E29CC726F7D85AE770B1A70985E773A6FA1781BEEB1244CEDC1FDB55B2C55ABC
- `torrent_web_seed`: http://127.0.0.1:39907/payload.bin
- `torrent_tracker`: http://127.0.0.1:39907/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":1094},{"Key":"pid","Value":39524},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"PiecePrioritySmoke/AutoSmokePiece"},{"Key":"MODE_ARG","Value":"HeadTail"},{"Key":"PRIVATE_ARG","Value":"True"},{"Key":"SECOND_ARG","Value":"False"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"29fe484178c6a0d1"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"39524"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"R1_TORRENT_ID","Value":"29fe484178c6a0d1"},{"Key":"R1_MODE","Value":"HeadTail"},{"Key":"R1_HEAD_BYTES","Value":"167772"},{"Key":"R1_TAIL_BYTES","Value":"167772"},{"Key":"R1_VALUE","Value":""},{"Key":"R1_RESTART_REQUIRED","Value":"False"},{"Key":"R1_APPLIED","Value":"False"},{"Key":"R1_STATUS","Value":"GateBlocked"},{"Key":"R1_GATE_REASON","Value":"ask-first-required"},{"Key":"R1_SIZE_DEFERRED","Value":"False"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T06:52:51.6271604\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"0"},{"Key":"BLOCKED_COUNT","Value":"1"},{"Key":"GID_FINAL","Value":"29fe484178c6a0d1"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6a2d11dbd9124a54b3531cd37a302d2a\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["29fe484178c6a0d1"]
- `options_by_gid`: [{"Key":"29fe484178c6a0d1","Value":{"bt-prioritize-piece":"(absent)","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","piece.mode_changed","piece.gate_blocked","health.factor_unknown","health.score_changed","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 27
- `scenario_error`: (null)
- `private_flag_source`: test hook --smoke-piece-private supplied to the REAL Gate (Ask-first branch); Gate + engine behaviour real
- `row_is_private`: False
- `gate_reason`: ask-first-required
- `applied`: False
- `restart_required`: False
- `gid_initial`: 29fe484178c6a0d1
- `gid_final`: 29fe484178c6a0d1
- `bt_prioritize_piece_readback`: (absent)
- `no_auto_restart`: True
- `gate_blocked_journal_rows`: 1

## readback
- `source`: real Gate decision (ask-first-required) + unchanged real gid/opt read-back
- `composition`: shipped

## Reason (honest)
Private torrent produced Gate reason=ask-first-required, applied=false, restart_required=false, and the real gid and engine option were unchanged: no unauthorized restart.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

