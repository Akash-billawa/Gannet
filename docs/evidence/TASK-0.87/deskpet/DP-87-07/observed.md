# DP-87-07 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T06:53:08.6906066+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.87/integration/Q87-engine-proofs.json
- **verdict**: PASS

## Claim
DP-07 (GOV-83-03/G14, load-bearing): SHIPPED Gannet.Shell.exe + real torrent => SettingsService ctor -> PiecePriorityHost -> PiecePriorityService.Gate -> ApplyPublished -> DownloadManager.PiecePriorityHook is live and Gate reason=allowed; the real engine read-back shows head=...,tail=.... Harness composition is NOT used.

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
- `shipped_composition_anchors`: SettingsService.cs:123 Piece=new PiecePriorityHost; :124 TorrentInfoProvider; :125 ApplyPublished->DownloadManager.PiecePriorityHook; DownloadManager.cs:100 PiecePriorityHook=ApplyPiecePriorityValueAsync (source-pinned by R-87-36)
- `runtime_hook`: PiecePrioritySmoke/AutoSmokePiece
- `gate_reason`: allowed
- `gate_allowed`: True
- `prioritize_value_written`: head=167772,tail=167772
- `restart_required`: True
- `gid_initial`: d86b2feed2c1947c
- `gid_final`: 85f99576e582e032
- `journal_piece_kinds`: ["piece.mode_changed","piece.restart_pending"]
- `c1_piece_registrations`: 0
- `health_kinds_from_piece_path`: []
- `shipped_audit_piece_lines`: ["2026-11-22T06:52:23.1173782Z pid=9836 piece-priority: gid=d86b2feed2c1947c value=head=167772,tail=167772 reason=allowed","2026-11-22T06:52:23.1900725Z pid=9836 per-torrent-restart: row=payload.bin reason=piece-priority: allowed enginePid=41052 oldGid=d86b2feed2c1947c"]
- `payload_exists_before_restart`: True
- `payload_exists_after_restart`: True
- `payload_bytes_before`: 8388608
- `payload_bytes_after`: 8388608
- `per_torrent_other_options_unchanged`: True
- `per_torrent_bt_max_peers`: ["55"]
- `per_torrent_bt_request_peer_speed_limit`: ["51200"]
- `narrow_keys_consumed`: []
- `rpc_methods_issued_by_harness_readback`: ["aria2.getVersion","aria2.tellActive","aria2.getOption"]

## readback
- `source`: SHIPPED app's OWN observer-journal.db piece.* rows AND its OWN aria2c getOption/tellActive
- `option_readback_on_gid`: 85f99576e582e032
- `option_readback_value`: head=167772,tail=167772
- `composition`: shipped

## Reason (honest)
SHIPPED composition root proven: Gate reason=allowed, piece.mode_changed + piece.restart_pending journal rows, real gid changed across restart, and the exact head/tail value read back from the shipped engine's getOption. No harness composition, no C1, no health.* from the piece path, narrow keys zero.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The apply was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-piece-report, plus --smoke-piece-mode/--smoke-piece-private/--smoke-piece-second/--smoke-piece-engine-down); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/PiecePrioritySmoke.cs. The torrent, engine, Gate decision, engine write and read-back are all real.

