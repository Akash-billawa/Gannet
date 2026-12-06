# DP-87-09 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.7003256+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: RarestFirst => bt-prioritize-piece option absent/default on the real engine (real getOption read-back).

## measured
- `scenario`: rarest
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 50508
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:39907/payload.torrent --smoke-dir <disposable> --smoke-piece-report <disposable> --smoke-piece-mode RarestFirst
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\68a0af6611cf4965bf57e60f0ae1bd6a
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\68a0af6611cf4965bf57e60f0ae1bd6a\journal\observer-journal.db
- `torrent_sha256`: E29CC726F7D85AE770B1A70985E773A6FA1781BEEB1244CEDC1FDB55B2C55ABC
- `torrent_web_seed`: http://127.0.0.1:39907/payload.bin
- `torrent_tracker`: http://127.0.0.1:39907/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":1034},{"Key":"pid","Value":51088},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"PiecePrioritySmoke/AutoSmokePiece"},{"Key":"MODE_ARG","Value":"RarestFirst"},{"Key":"PRIVATE_ARG","Value":"False"},{"Key":"SECOND_ARG","Value":"False"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"c3b82e82757c9dbf"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"51088"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"R1_TORRENT_ID","Value":"c3b82e82757c9dbf"},{"Key":"R1_MODE","Value":"RarestFirst"},{"Key":"R1_HEAD_BYTES","Value":"(null)"},{"Key":"R1_TAIL_BYTES","Value":"(null)"},{"Key":"R1_VALUE","Value":""},{"Key":"R1_RESTART_REQUIRED","Value":"False"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_STATUS","Value":"Applied"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_SIZE_DEFERRED","Value":"False"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T06:52:32.6775906\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"c3b82e82757c9dbf"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\68a0af6611cf4965bf57e60f0ae1bd6a\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["c3b82e82757c9dbf"]
- `options_by_gid`: [{"Key":"c3b82e82757c9dbf","Value":{"bt-prioritize-piece":"(absent)","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","piece.mode_changed","health.factor_unknown","health.score_changed","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 26
- `scenario_error`: (null)
- `mode`: RarestFirst
- `gate_reason`: allowed
- `value_written`: 
- `restart_required`: False
- `gid_initial`: c3b82e82757c9dbf
- `gid_final`: c3b82e82757c9dbf
- `bt_prioritize_piece_readback`: (absent)
- `option_absent_or_default`: True

## readback
- `source`: real shipped-engine getOption read-back on the unchanged gid
- `composition`: shipped

## Reason (honest)
RarestFirst wrote no option: value empty, no restart, gid unchanged, and real getOption shows bt-prioritize-piece absent/default.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

