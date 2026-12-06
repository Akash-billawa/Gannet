# DP-87-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.7048817+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-10: Gate cool-down suppression on the real engine (rapid 2nd apply => no 2nd write; Gate reason cooldown-active).

## measured
- `scenario`: cooldown
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 46484
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:39907/payload.torrent --smoke-dir <disposable> --smoke-piece-report <disposable> --smoke-piece-mode HeadTail --smoke-piece-second
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\fbe7e3d0a56144b5bad87583b2f5f5ef
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\fbe7e3d0a56144b5bad87583b2f5f5ef\journal\observer-journal.db
- `torrent_sha256`: E29CC726F7D85AE770B1A70985E773A6FA1781BEEB1244CEDC1FDB55B2C55ABC
- `torrent_web_seed`: http://127.0.0.1:39907/payload.bin
- `torrent_tracker`: http://127.0.0.1:39907/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":1062},{"Key":"pid","Value":8200},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `hook_report`: [{"Key":"HOOK","Value":"PiecePrioritySmoke/AutoSmokePiece"},{"Key":"MODE_ARG","Value":"HeadTail"},{"Key":"PRIVATE_ARG","Value":"False"},{"Key":"SECOND_ARG","Value":"True"},{"Key":"ENGINE_DOWN_ARG","Value":"False"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"5314141fb6d6842b"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ISPRIVATE_ROW","Value":"False"},{"Key":"ENGINE_PID_BEFORE","Value":"8200"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"R1_TORRENT_ID","Value":"5314141fb6d6842b"},{"Key":"R1_MODE","Value":"HeadTail"},{"Key":"R1_HEAD_BYTES","Value":"167772"},{"Key":"R1_TAIL_BYTES","Value":"167772"},{"Key":"R1_VALUE","Value":"head=167772,tail=167772"},{"Key":"R1_RESTART_REQUIRED","Value":"True"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_STATUS","Value":"Applied"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_SIZE_DEFERRED","Value":"False"},{"Key":"R1_AS_OF_UTC","Value":"2026-11-22T06:52:42.1623975\u002B00:00"},{"Key":"R1_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"R2_TORRENT_ID","Value":"5314141fb6d6842b"},{"Key":"R2_MODE","Value":"HeadTail"},{"Key":"R2_HEAD_BYTES","Value":"167772"},{"Key":"R2_TAIL_BYTES","Value":"167772"},{"Key":"R2_VALUE","Value":""},{"Key":"R2_RESTART_REQUIRED","Value":"False"},{"Key":"R2_APPLIED","Value":"False"},{"Key":"R2_STATUS","Value":"GateBlocked"},{"Key":"R2_GATE_REASON","Value":"cooldown-active"},{"Key":"R2_SIZE_DEFERRED","Value":"False"},{"Key":"R2_AS_OF_UTC","Value":"2026-11-22T06:52:42.1704170\u002B00:00"},{"Key":"R2_DISCLOSURE","Value":"Piece priority is a Gannet estimate derived from engine options and file sizes, not an aria2 fact. v1 ships RarestFirst and HeadTail (head/tail at tunable %), applied through the Gate. Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2. A mode change is NOT instant: it is bounded by the Gate cool-down (300 s, daily cap 6) and, because bt-prioritize-piece is restart-scope, by restart time. No reactive per-piece tuning, no background bitfield polling. Preview engagement is always user-initiated."},{"Key":"APPLY_REQUEST_COUNT_AFTER2","Value":"2"},{"Key":"APPLIED_COUNT_AFTER2","Value":"1"},{"Key":"GID_FINAL","Value":"bd42c7e6f87e0a74"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\fbe7e3d0a56144b5bad87583b2f5f5ef\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["bd42c7e6f87e0a74"]
- `options_by_gid`: [{"Key":"bd42c7e6f87e0a74","Value":{"bt-prioritize-piece":"head=167772,tail=167772","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}},{"Key":"5314141fb6d6842b","Value":{"bt-prioritize-piece":"(absent)","bt-max-peers":"55","bt-request-peer-speed-limit":"51200"}}]
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","piece.mode_changed","piece.restart_pending","health.factor_unknown","piece.gate_blocked","health.score_changed","gate.decision","settings.global_applied","caps.applied"]
- `journal_count`: 31
- `scenario_error`: (null)
- `first_apply_applied`: True
- `first_gate_reason`: allowed
- `first_value`: head=167772,tail=167772
- `second_apply_applied`: False
- `second_gate_reason`: cooldown-active
- `apply_request_count_after_first`: 1
- `apply_request_count_after_second`: 2
- `applied_count_after_first`: 1
- `applied_count_after_second`: 1
- `restart_pending_journal_rows`: 1
- `shipped_audit_piece_lines`: ["2026-11-22T06:52:42.1825655Z pid=46484 piece-priority: gid=5314141fb6d6842b value=head=167772,tail=167772 reason=allowed","2026-11-22T06:52:42.2465792Z pid=46484 per-torrent-restart: row=payload.bin reason=piece-priority: allowed enginePid=8200 oldGid=5314141fb6d6842b"]

## readback
- `source`: shipped Gate decision (PieceApplyResult.GateReason) + shipped journal/audit showing no 2nd attributed write
- `composition`: shipped

## Reason (honest)
Rapid second apply was suppressed by the Gate with reason=cooldown-active: request count incremented but applied count did not, only one restart_pending row, no second engine write.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

