# DP-87-08 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.6982269+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-08: HeadTail => bt-prioritize-piece read-back correct on the real engine; the head/tail bytes match the Gannet percent->bytes derivation over the real file size.

## measured
- `scenario`: headtail
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 9836
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:39907/payload.torrent --smoke-dir <disposable> --smoke-piece-report <disposable> --smoke-piece-mode HeadTail
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\8dfb004b103a4d5d892830cc6bd6385e
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\8dfb004b103a4d5d892830cc6bd6385e\journal\observer-journal.db
- `torrent_sha256`: E29CC726F7D85AE770B1A70985E773A6FA1781BEEB1244CEDC1FDB55B2C55ABC
- `torrent_web_seed`: http://127.0.0.1:39907/payload.bin
- `torrent_tracker`: http://127.0.0.1:39907/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":38300},{"Key":"pid","Value":41052},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"PiecePrioritySmoke/AutoSmokePiece"},{"Key":"MODE_ARG","Value":"HeadTail"},{"Key":"PRIVATE_ARG","Value":"False"},{"Key":"SECOND_ARG","Value":"False"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"d86b2feed2c1947c"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"41052"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"R1_TORRENT_ID","Value":"d86b2feed2c1947c"},{"Key":"R1_MODE","Value":"HeadTail"},{"Key":"R1_HEAD_BYTES","Value":"167772"},{"Key":"R1_TAIL_BYTES","Value":"167772"},{"Key":"R1_VALUE","Value":"head=167772,tail=167772"},{"Key":"R1_RESTART_REQUIRED","Value":"True"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_STATUS","Value":"Applied"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_SIZE_DEFERRED","Value":"False"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T06:52:23.0987950\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"GID_FINAL","Value":"85f99576e582e032"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\8dfb004b103a4d5d892830cc6bd6385e\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["85f99576e582e032"]
- `options_by_gid`: [{"Key":"85f99576e582e032","Value":{"bt-prioritize-piece":"head=167772,tail=167772","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}},{"Key":"d86b2feed2c1947c","Value":{"bt-prioritize-piece":"(absent)","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","health.factor_unknown","piece.mode_changed","piece.restart_pending","health.score_changed","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 30
- `scenario_error`: (null)
- `filesize_from_real_row`: 8388608
- `head_percent`: 2
- `tail_percent`: 2
- `expected_head_bytes`: 167772
- `expected_tail_bytes`: 167772
- `expected_option_value`: head=167772,tail=167772
- `value_written_by_shipped_hook`: head=167772,tail=167772
- `value_read_back_from_engine`: head=167772,tail=167772
- `percent_to_bytes_formula`: round(fileSize * percent/100, MidpointRounding.AwayFromZero), clamped [0,fileSize] (PiecePriorityEvaluator.PercentToBytes)

## readback
- `source`: real shipped-engine getOption read-back of the exact value the shipped hook wrote
- `option_readback_on_gid`: 85f99576e582e032
- `composition`: shipped

## Reason (honest)
Real engine read-back equals the exact percent->bytes derivation and the exact value written: head=167772,tail=167772

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

