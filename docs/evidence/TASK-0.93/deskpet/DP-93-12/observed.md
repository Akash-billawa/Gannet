# DP-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root of the freshly built source: Gannet.sln -c Release -> temp -o q93-shipped; Gannet.Shell.exe SHA256 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606 (launcher stub, unchanged), Gannet.Shell.dll SHA256 1d92d56d6b948ab15a81fd16f917be22f9c26cac001e56ca9c0becd753aeab24, Gannet.Core.dll SHA256 47fa1d0015af335d4ce6af2f1dc6abe0274fe012a687d92898ffef5558069b8c. TEST-MODE-ONLY --test-mode --test-profile launches against NEW disposable profiles only; the production profile %LOCALAPPDATA%\Gannet is never opened. REAL locally-served LIVE HLS media playlists (no #EXT-X-ENDLIST) with REAL MPEG-TS bytes from the shipped ffmpeg. Composition qualifier 'shipped' describes the build and the intake, not an assumption that each DP passed.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T18:57:38Z
- **artifact**: docs/evidence/TASK-0.93/integration/Q93-engine-proofs.json
- **verdict**: PASS

## Claim

DP-12: capture ends on finite snapshot exhaustion — shipped host StopCapture(snapshot_exhausted) -> journal dvr.snapshot_exhausted with endlist_signal=false / stream_end_signal=false; prove NO fabricated ENDLIST/stream-end event; no refresh loop.

## Scenarios included

dp12_snapshot_exhausted, ctrl_nonlive_refusal, ctrl_dash_live_cannot

## measured + readback (verbatim from measured.json)

### readback source

- `source`: SHIPPED app's own --smoke-dvr-* JSON witness + its own persisted downloads.json + journal/observer-journal.db dvr.* rows + produced-file bytes + bundled-ffmpeg probe + loopback HTTP request counters, read back by the harness from the disposable profiles. Cases: dp12_snapshot_exhausted, ctrl_nonlive_refusal, ctrl_dash_live_cannot.
- `composition`: shipped

### case: dp12_snapshot_exhausted (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421, app_pid 36560, cli `--test-mode --test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421 --smoke-dvr-report C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421\dvr-report.json --smoke-dvr-url http://127.0.0.1:21979/hls/live-a.m3u8 --smoke-dvr-variant variant-live-a --smoke-dvr-stop-reason snapshot_exhausted`)

#### hook report + readback (verbatim fields)

- `hook_report.HOOK`: DvrSmoke/AutoSmokeDvr
- `hook_report.HOOK_REVISION`: TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real — no new muxer, probe, download path, refresh loop or rolling DVR
- `hook_report.URL`: http://127.0.0.1:21979/hls/live-a.m3u8
- `hook_report.VARIANT_ARG`: variant-live-a
- `hook_report.STOP_ID_ARG`: 
- `hook_report.STOP_REASON_ARG`: snapshot_exhausted
- `hook_report.NORMALIZED_STOP_REASON`: snapshot_exhausted
- `hook_report.HOST_WIRED`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.STORE_EXISTS`: False
- `hook_report.HONEST_LIMITS_VERBATIM`: This is a ONE-SHOT capture of the current HLS playlist snapshot — NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported — the shipped parser rejects type="dynamic" — and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture — you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.
- `hook_report.STARTED_JOURNAL_BEFORE`: 0
- `hook_report.PLAYLIST_FETCHED`: True
- `hook_report.PLAYLIST_FETCH_ERROR`: 
- `hook_report.PLAYLIST_TEXT_SHA256`: 44ad38fd8ceb804a8b4817866de3961c6e3caf7d701c8e86cb4240e002e9fad5
- `hook_report.PLAYLIST_SEGMENT_COUNT`: 3
- `hook_report.PLAYLIST_MEDIA_SEQUENCE`: 0
- `hook_report.HAS_ENDLIST`: False
- `hook_report.LIVE_SNAPSHOT`: True
- `hook_report.CLASSIFY_FROM_SERVICE`: captured
- `hook_report.ONE_SHOT_ONLY`: True
- `hook_report.REFRESH_LOOP`: False
- `hook_report.PRODUCTION_POLLING_LOOP`: False
- `hook_report.REQUEST_PUBLISHED`: True
- `hook_report.START_COUNT_DELTA`: 1
- `hook_report.STARTED_JOURNAL_AFTER`: 1
- `hook_report.AUTO_CAPTURE_ABSENT`: True
- `hook_report.DOWNLOAD_ID`: a3efc6318d524c0591b392399f03e9f4
- `hook_report.LAST_REQUEST_SOURCE`: smoke-dvr-hook
- `hook_report.REQUEST_VARIANT_ID`: variant-live-a
- `hook_report.WAIT_TICKS`: 1
- `hook_report.ROW_FOUND`: True
- `hook_report.ROW_ID`: dvr-a3efc6318d524c0591b392399f03e9f4.mp4
- `hook_report.ROW_URL`: http://127.0.0.1:21979/hls/live-a.m3u8
- `hook_report.ROW_STATE`: Running
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: variant-live-a
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421\downloads\Videos\dvr-a3efc6318d524c0591b392399f03e9f4.mp4
- `hook_report.TARGET_EXTENSION_READBACK`: .mp4
- `hook_report.TARGET_EXTENSION_OK`: True
- `hook_report.STREAM_TYPE_HLS_CONFIRMED`: True
- `hook_report.FINAL_WAIT_TICKS`: 1
- `hook_report.ROW_FINAL_STATE`: Completed
- `hook_report.ROW_FINAL_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421\downloads\Videos\dvr-a3efc6318d524c0591b392399f03e9f4.mp4
- `hook_report.ROW_FINAL_EXTENSION`: .mp4
- `hook_report.ROW_FINAL_ERROR`: 
- `hook_report.PRODUCED_EXISTS`: True
- `hook_report.PRODUCED_SIZE`: 48734
- `hook_report.PRODUCED_SHA256`: 29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889
- `hook_report.PRODUCED_FIRST16_HEX`: 0000001c6674797069736f6d00000200
- `hook_report.PRODUCED_IS_MP4_FTYP`: True
- `hook_report.PRODUCED_IS_TS_SYNC`: False
- `hook_report.PRODUCED_TS_SYNC_FIRST_BYTE`: False
- `hook_report.STOPPED_ID`: a3efc6318d524c0591b392399f03e9f4
- `hook_report.STOP_COUNT_DELTA`: 1
- `hook_report.RESULT_STATUS`: captured
- `hook_report.RESULT_STOP_REASON`: snapshot_exhausted
- `hook_report.LAST_RESULT_STOP_REASON`: snapshot_exhausted
- `hook_report.STOP_REASON_JOURNAL_ROWS`: 1
- `hook_report.JOURNAL_ROWS.dvr.recording_started`: 1
- `hook_report.JOURNAL_ROWS.dvr.recording_stopped`: 0
- `hook_report.JOURNAL_ROWS.dvr.snapshot_exhausted`: 1
- `hook_report.JOURNAL_ROWS.dvr.config_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.flag_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.recovered`: 0
- `hook_report.JOURNAL_ROWS.dvr.invalid_store`: 0
- `hook_report.JOURNAL_EMISSION_COUNT`: 2
- `hook_report.STOP_JOURNAL_KIND`: dvr.snapshot_exhausted
- `hook_report.STOP_JOURNAL_EVIDENCE`: ["{\"stop_reason\":\"snapshot_exhausted\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"]
- `hook_report.EVIDENCE_STOP_REASON`: snapshot_exhausted
- `hook_report.EVIDENCE_ENDLIST_SIGNAL`: False
- `hook_report.EVIDENCE_STREAM_END_SIGNAL`: False
- `hook_report.EVIDENCE_ONE_SHOT`: True
- `hook_report.NO_FABRICATED_ENDLIST_OR_STREAM_END`: True
- `hook_report.DONE`: 1

#### hook report raw (verbatim)

```json
{
  "HOOK": "DvrSmoke/AutoSmokeDvr",
  "HOOK_REVISION": "TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason \u002B file/journal readback)",
  "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ee1063966f694ea49ce1ed812063f421",
  "TEST_MODE_ENABLED": true,
  "INJECTED_SOURCE": "test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real \u2014 no new muxer, probe, download path, refresh loop or rolling DVR",
  "URL": "http://127.0.0.1:21979/hls/live-a.m3u8",
  "VARIANT_ARG": "variant-live-a",
  "STOP_ID_ARG": "",
  "STOP_REASON_ARG": "snapshot_exhausted",
  "NORMALIZED_STOP_REASON": "snapshot_exhausted",
  "HOST_WIRED": true,
  "MASTER_ENABLED": true,
  "CONFIG_VALID": true,
  "STORE_EXISTS": false,
  "HONEST_LIMITS_VERBATIM": "This is a ONE-SHOT capture of the current HLS playlist snapshot \u2014 NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported \u2014 the shipped parser rejects type=\u0022dynamic\u0022 \u2014 and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture \u2014 you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.",
  "STARTED_JOURNAL_BEFORE": 0,
  "PLAYLIST_FETCHED": true,
  "PLAYLIST_FETCH_ERROR": "",
  "PLAYLIST_TEXT_SHA256": "44ad38fd8ceb804a8b4817866de3961c6e3caf7d701c8e86cb4240e002e9fad5",
  "PLAYLIST_SEGMENT_COUNT": 3,
  "PLAYLIST_MEDIA_SEQUENCE": "0",
  "HAS_ENDLIST": false,
  "LIVE_SNAPSHOT": true,
  "CLASSIFY_FROM_SERVICE": "captured",
  "ONE_SHOT_ONLY": true,
  "REFRESH_LOOP": false,
  "PRODUCTION_POLLING_LOOP": false,
  "REQUEST_PUBLISHED": true,
  "START_COUNT_DELTA": 1,
  "STARTED_JOURNAL_AFTER": 1,
  "AUTO_CAPTURE_ABSENT": true,
  "DOWNLOAD_ID": "a3efc6318d524c0591b392399f03e9f4",
  "LAST_REQUEST_SOURCE": "smoke-dvr-hook",
  "REQUEST_VARIANT_ID": "variant-live-a",
  "WAIT_TICKS": 1,
  "ROW_FOUND": true,
  "ROW_ID": "dvr-a3efc6318d524c0591b392399f03e9f4.mp4",
  "ROW_URL": "http://127.0.0.1:21979/hls/live-a.m3u8",
  "ROW_STATE": "Running",
  "ROW_STREAM_TYPE": "hls",
  "ROW_CATEGORY": "Videos",
  "ROW_DASH_VIDEO_ID": "variant-live-a",
  "ROW_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ee1063966f694ea49ce1ed812063f421\\downloads\\Videos\\dvr-a3efc6318d524c0591b392399f03e9f4.mp4",
  "TARGET_EXTENSION_READBACK": ".mp4",
  "TARGET_EXTENSION_OK": true,
  "STREAM_TYPE_HLS_CONFIRMED": true,
  "FINAL_WAIT_TICKS": 1,
  "ROW_FINAL_STATE": "Completed",
  "ROW_FINAL_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ee1063966f694ea49ce1ed812063f421\\downloads\\Videos\\dvr-a3efc6318d524c0591b392399f03e9f4.mp4",
  "ROW_FINAL_EXTENSION": ".mp4",
  "ROW_FINAL_ERROR": "",
  "PRODUCED_EXISTS": true,
  "PRODUCED_SIZE": 48734,
  "PRODUCED_SHA256": "29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889",
  "PRODUCED_FIRST16_HEX": "0000001c6674797069736f6d00000200",
  "PRODUCED_IS_MP4_FTYP": true,
  "PRODUCED_IS_TS_SYNC": false,
  "PRODUCED_TS_SYNC_FIRST_BYTE": false,
  "STOPPED_ID": "a3efc6318d524c0591b392399f03e9f4",
  "STOP_COUNT_DELTA": 1,
  "RESULT_STATUS": "captured",
  "RESULT_STOP_REASON": "snapshot_exhausted",
  "LAST_RESULT_STOP_REASON": "snapshot_exhausted",
  "STOP_REASON_JOURNAL_ROWS": 1,
  "JOURNAL_ROWS": {
    "dvr.recording_started": 1,
    "dvr.recording_stopped": 0,
    "dvr.snapshot_exhausted": 1,
    "dvr.config_changed": 0,
    "dvr.flag_changed": 0,
    "dvr.recovered": 0,
    "dvr.invalid_store": 0
  },
  "JOURNAL_EMISSION_COUNT": 2,
  "STOP_JOURNAL_KIND": "dvr.snapshot_exhausted",
  "STOP_JOURNAL_EVIDENCE": [
    "{\u0022stop_reason\u0022:\u0022snapshot_exhausted\u0022,\u0022endlist_signal\u0022:false,\u0022stream_end_signal\u0022:false,\u0022one_shot\u0022:true}"
  ],
  "EVIDENCE_STOP_REASON": "snapshot_exhausted",
  "EVIDENCE_ENDLIST_SIGNAL": false,
  "EVIDENCE_STREAM_END_SIGNAL": false,
  "EVIDENCE_ONE_SHOT": true,
  "NO_FABRICATED_ENDLIST_OR_STREAM_END": true,
  "DONE": 1
}
```

#### persisted rows readback (verbatim)

- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:21979/hls/live-a.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ee1063966f694ea49ce1ed812063f421\\downloads\\Videos\\dvr-a3efc6318d524c0591b392399f03e9f4.mp4", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\ee1063966f694ea49ce1ed812063f421\\journal\\42c72248798e4964a824b1e22d8be93c.state.json", "CycleId": "56df2c60e4a54cd3a6fc42c832a6c2a6", "FileName": "dvr-a3efc6318d524c0591b392399f03e9f4.mp4", "TotalSize": 59220, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "DVR", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T18:53:22.4931092Z", "StartedUtc": "2026-11-22T18:53:22.4773865Z", "CompletedUtc": "2026-11-22T18:53:22.7008087Z", "ActiveMilliseconds": 160.2552, "State": 3, "Error": null, "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "variant-live-a", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)

- `file.produced_file`: {"exists": true, "size": 48734, "sha256": "29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889", "first16_hex": "0000001c6674797069736f6d00000200", "is_mp4_container": true, "is_ts_sync": false}
- `file.produced_file_probe`: {"exists": true, "ffmpeg_probe_stream_lines": ["Duration: 00:00:03.13, start: 0.000000, bitrate: 124 kb/s", "Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 120 kb/s (default)"], "ffmpeg_probe_exit_code": 1}
- `file.produced_file_final_size`: 48734

#### journal dvr.* rows (verbatim)

- `journal_dvr`: {"dvr.recording_started": [{"ts": "2026-11-22T18:53:22.4075501+00:00", "torrent_id": "a3efc6318d524c0591b392399f03e9f4", "actor": "user", "evidence": "{\"url\":\"http://[REDACTED-IP]:21979/hls/live-a.m3u8\",\"variant_id\":\"variant-live-a\",\"one_shot_snapshot\":true,\"refresh_loop\":false,\"new_download_path\":false,\"source\":\"smoke-dvr-hook\"}"}], "dvr.recording_stopped": [], "dvr.snapshot_exhausted": [{"ts": "2026-11-22T18:53:22.7216752+00:00", "torrent_id": "a3efc6318d524c0591b392399f03e9f4", "actor": "user", "evidence": "{\"stop_reason\":\"snapshot_exhausted\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"}], "dvr.config_changed": [], "dvr.flag_changed": [], "dvr.recovered": [], "dvr.invalid_store": []}

#### HTTP request counters (verbatim)

- `http_playlist_gets_at_report`: {"/hls/live-a.m3u8": 4}
- `http_playlist_gets_after_3s_idle`: {"/hls/live-a.m3u8": 4}

### case: ctrl_nonlive_refusal (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6287262e9b0848eaaf51ceb9e8f409bf, app_pid 43208, cli `--test-mode --test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6287262e9b0848eaaf51ceb9e8f409bf --smoke-dvr-report C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6287262e9b0848eaaf51ceb9e8f409bf\dvr-report.json --smoke-dvr-url http://127.0.0.1:21979/hls/nonlive.m3u8 --smoke-dvr-variant variant-nonlive --smoke-dvr-stop-reason user_stop`)

#### hook report + readback (verbatim fields)

- `hook_report.HOOK`: DvrSmoke/AutoSmokeDvr
- `hook_report.HOOK_REVISION`: TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6287262e9b0848eaaf51ceb9e8f409bf
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real — no new muxer, probe, download path, refresh loop or rolling DVR
- `hook_report.URL`: http://127.0.0.1:21979/hls/nonlive.m3u8
- `hook_report.VARIANT_ARG`: variant-nonlive
- `hook_report.STOP_ID_ARG`: 
- `hook_report.STOP_REASON_ARG`: user_stop
- `hook_report.NORMALIZED_STOP_REASON`: user_stop
- `hook_report.HOST_WIRED`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.STORE_EXISTS`: False
- `hook_report.HONEST_LIMITS_VERBATIM`: This is a ONE-SHOT capture of the current HLS playlist snapshot — NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported — the shipped parser rejects type="dynamic" — and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture — you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.
- `hook_report.STARTED_JOURNAL_BEFORE`: 0
- `hook_report.PLAYLIST_FETCHED`: True
- `hook_report.PLAYLIST_FETCH_ERROR`: 
- `hook_report.PLAYLIST_TEXT_SHA256`: 262331cf5746a0333cc172db79abcce37971a4c80367239209139fb9d31bd99a
- `hook_report.PLAYLIST_SEGMENT_COUNT`: 3
- `hook_report.PLAYLIST_MEDIA_SEQUENCE`: 0
- `hook_report.HAS_ENDLIST`: True
- `hook_report.LIVE_SNAPSHOT`: False
- `hook_report.CLASSIFY_FROM_SERVICE`: not_live
- `hook_report.ONE_SHOT_ONLY`: True
- `hook_report.REFRESH_LOOP`: False
- `hook_report.PRODUCTION_POLLING_LOOP`: False
- `hook_report.REQUEST_PUBLISHED`: False
- `hook_report.START_COUNT_DELTA`: 0
- `hook_report.STARTED_JOURNAL_AFTER`: 0
- `hook_report.AUTO_CAPTURE_ABSENT`: False
- `hook_report.ERR`: capture-refused
- `hook_report.CLASSIFY_AT_REFUSAL`: not_live

#### hook report raw (verbatim)

```json
{
  "HOOK": "DvrSmoke/AutoSmokeDvr",
  "HOOK_REVISION": "TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason \u002B file/journal readback)",
  "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6287262e9b0848eaaf51ceb9e8f409bf",
  "TEST_MODE_ENABLED": true,
  "INJECTED_SOURCE": "test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real \u2014 no new muxer, probe, download path, refresh loop or rolling DVR",
  "URL": "http://127.0.0.1:21979/hls/nonlive.m3u8",
  "VARIANT_ARG": "variant-nonlive",
  "STOP_ID_ARG": "",
  "STOP_REASON_ARG": "user_stop",
  "NORMALIZED_STOP_REASON": "user_stop",
  "HOST_WIRED": true,
  "MASTER_ENABLED": true,
  "CONFIG_VALID": true,
  "STORE_EXISTS": false,
  "HONEST_LIMITS_VERBATIM": "This is a ONE-SHOT capture of the current HLS playlist snapshot \u2014 NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported \u2014 the shipped parser rejects type=\u0022dynamic\u0022 \u2014 and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture \u2014 you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.",
  "STARTED_JOURNAL_BEFORE": 0,
  "PLAYLIST_FETCHED": true,
  "PLAYLIST_FETCH_ERROR": "",
  "PLAYLIST_TEXT_SHA256": "262331cf5746a0333cc172db79abcce37971a4c80367239209139fb9d31bd99a",
  "PLAYLIST_SEGMENT_COUNT": 3,
  "PLAYLIST_MEDIA_SEQUENCE": "0",
  "HAS_ENDLIST": true,
  "LIVE_SNAPSHOT": false,
  "CLASSIFY_FROM_SERVICE": "not_live",
  "ONE_SHOT_ONLY": true,
  "REFRESH_LOOP": false,
  "PRODUCTION_POLLING_LOOP": false,
  "REQUEST_PUBLISHED": false,
  "START_COUNT_DELTA": 0,
  "STARTED_JOURNAL_AFTER": 0,
  "AUTO_CAPTURE_ABSENT": false,
  "ERR": "capture-refused",
  "CLASSIFY_AT_REFUSAL": "not_live"
}
```

#### persisted rows readback (verbatim)

- `persisted.persisted_rows`: []
- `persisted.persisted_row_label`: 

#### produced file readback (verbatim)

- `file.produced_file`: {"exists": false, "size": 0}
- `file.produced_file_probe`: {"exists": false}
- `file.produced_file_final_size`: 0

#### journal dvr.* rows (verbatim)

- `journal_dvr`: {"dvr.recording_started": [], "dvr.recording_stopped": [], "dvr.snapshot_exhausted": [], "dvr.config_changed": [], "dvr.flag_changed": [], "dvr.recovered": [], "dvr.invalid_store": []}

#### HTTP request counters (verbatim)

- `http_playlist_gets_at_report`: {"/hls/nonlive.m3u8": 1}
- `http_playlist_gets_after_3s_idle`: {"/hls/nonlive.m3u8": 1}

### case: ctrl_dash_live_cannot (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c681f7070156457e83793d64d56f036c, app_pid 17252, cli `--test-mode --test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c681f7070156457e83793d64d56f036c --smoke-dvr-report C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c681f7070156457e83793d64d56f036c\dvr-report.json --smoke-dvr-url http://127.0.0.1:21979/dash/live.mpd --smoke-dvr-variant variant-dash --smoke-dvr-stop-reason user_stop`)

#### hook report + readback (verbatim fields)

- `hook_report.HOOK`: DvrSmoke/AutoSmokeDvr
- `hook_report.HOOK_REVISION`: TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c681f7070156457e83793d64d56f036c
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real — no new muxer, probe, download path, refresh loop or rolling DVR
- `hook_report.URL`: http://127.0.0.1:21979/dash/live.mpd
- `hook_report.VARIANT_ARG`: variant-dash
- `hook_report.STOP_ID_ARG`: 
- `hook_report.STOP_REASON_ARG`: user_stop
- `hook_report.NORMALIZED_STOP_REASON`: user_stop
- `hook_report.HOST_WIRED`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.STORE_EXISTS`: False
- `hook_report.HONEST_LIMITS_VERBATIM`: This is a ONE-SHOT capture of the current HLS playlist snapshot — NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported — the shipped parser rejects type="dynamic" — and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture — you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.
- `hook_report.STARTED_JOURNAL_BEFORE`: 0
- `hook_report.PLAYLIST_FETCHED`: False
- `hook_report.PLAYLIST_FETCH_ERROR`: 
- `hook_report.PLAYLIST_TEXT_SHA256`: 
- `hook_report.PLAYLIST_SEGMENT_COUNT`: 0
- `hook_report.PLAYLIST_MEDIA_SEQUENCE`: 
- `hook_report.HAS_ENDLIST`: False
- `hook_report.LIVE_SNAPSHOT`: False
- `hook_report.CLASSIFY_FROM_SERVICE`: dash_live_cannot
- `hook_report.ONE_SHOT_ONLY`: True
- `hook_report.REFRESH_LOOP`: False
- `hook_report.PRODUCTION_POLLING_LOOP`: False
- `hook_report.REQUEST_PUBLISHED`: False
- `hook_report.START_COUNT_DELTA`: 0
- `hook_report.STARTED_JOURNAL_AFTER`: 0
- `hook_report.AUTO_CAPTURE_ABSENT`: False
- `hook_report.ERR`: capture-refused
- `hook_report.CLASSIFY_AT_REFUSAL`: dash_live_cannot

#### hook report raw (verbatim)

```json
{
  "HOOK": "DvrSmoke/AutoSmokeDvr",
  "HOOK_REVISION": "TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason \u002B file/journal readback)",
  "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\c681f7070156457e83793d64d56f036c",
  "TEST_MODE_ENABLED": true,
  "INJECTED_SOURCE": "test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real \u2014 no new muxer, probe, download path, refresh loop or rolling DVR",
  "URL": "http://127.0.0.1:21979/dash/live.mpd",
  "VARIANT_ARG": "variant-dash",
  "STOP_ID_ARG": "",
  "STOP_REASON_ARG": "user_stop",
  "NORMALIZED_STOP_REASON": "user_stop",
  "HOST_WIRED": true,
  "MASTER_ENABLED": true,
  "CONFIG_VALID": true,
  "STORE_EXISTS": false,
  "HONEST_LIMITS_VERBATIM": "This is a ONE-SHOT capture of the current HLS playlist snapshot \u2014 NOT a true or rolling DVR. There is no rolling buffer, no playlist refresh/re-fetch loop, and no EXT-X-ENDLIST handling; capture covers only the finite segment list available when you start. Capture stops when that list is exhausted (a snapshot-exhaustion event, NOT a stream-end signal) or when you press Stop. Live DASH (dynamic MPD) is NOT supported \u2014 the shipped parser rejects type=\u0022dynamic\u0022 \u2014 and no new parser path or bypass is added. No new muxer, probe, download path or background polling is added: capture drives the existing HLS segment path and existing remuxing. No automatic capture \u2014 you must explicitly invoke it. No mid-capture switching; no capture after Gannet closes; non-live HLS playlists (with EXT-X-ENDLIST) are refused.",
  "STARTED_JOURNAL_BEFORE": 0,
  "PLAYLIST_FETCHED": false,
  "PLAYLIST_FETCH_ERROR": "",
  "PLAYLIST_TEXT_SHA256": "",
  "PLAYLIST_SEGMENT_COUNT": 0,
  "PLAYLIST_MEDIA_SEQUENCE": "",
  "HAS_ENDLIST": false,
  "LIVE_SNAPSHOT": false,
  "CLASSIFY_FROM_SERVICE": "dash_live_cannot",
  "ONE_SHOT_ONLY": true,
  "REFRESH_LOOP": false,
  "PRODUCTION_POLLING_LOOP": false,
  "REQUEST_PUBLISHED": false,
  "START_COUNT_DELTA": 0,
  "STARTED_JOURNAL_AFTER": 0,
  "AUTO_CAPTURE_ABSENT": false,
  "ERR": "capture-refused",
  "CLASSIFY_AT_REFUSAL": "dash_live_cannot"
}
```

#### persisted rows readback (verbatim)

- `persisted.persisted_rows`: []
- `persisted.persisted_row_label`: 

#### produced file readback (verbatim)

- `file.produced_file`: {"exists": false, "size": 0}
- `file.produced_file_probe`: {"exists": false}
- `file.produced_file_final_size`: 0

#### journal dvr.* rows (verbatim)

- `journal_dvr`: {"dvr.recording_started": [], "dvr.recording_stopped": [], "dvr.snapshot_exhausted": [], "dvr.config_changed": [], "dvr.flag_changed": [], "dvr.recovered": [], "dvr.invalid_store": []}

#### HTTP request counters (verbatim)

- `http_playlist_gets_at_report`: {"/dash/live.mpd": 0}
- `http_playlist_gets_after_3s_idle`: {"/dash/live.mpd": 0}

## Proven subset

- The exhaustion case served a LIVE playlist: HAS_ENDLIST=False, PLAYLIST_SEGMENT_COUNT=3, LIVE_SNAPSHOT=True, CLASSIFY_FROM_SERVICE='captured'. No ENDLIST was ever served or fabricated.
- Shipped StopCapture(id, DvrFacts.StopSnapshotExhausted) was invoked once AFTER the finite list was consumed (ROW_FINAL_STATE=Completed, produced 48,734-byte MP4); STOP_COUNT_DELTA=1, RESULT_STATUS='captured', RESULT_STOP_REASON='snapshot_exhausted'.
- Journal readback: dvr.snapshot_exhausted=1, dvr.recording_stopped=0, dvr.recording_started=1. Verbatim evidence_json = {"stop_reason":"snapshot_exhausted","endlist_signal":false,"stream_end_signal":false,"one_shot":true}; EVIDENCE_ENDLIST_SIGNAL=False and EVIDENCE_STREAM_END_SIGNAL=False measured from the DB. NO_FABRICATED_ENDLIST_OR_STREAM_END=True.
- NO refresh loop: HTTP GET count for /hls/live-a.m3u8 was 4 at report time (2 from the earlier DP-07 case + 2 from this case) and still 4 after a 3 s idle wait — no re-fetch/poll after the finite snapshot was consumed.
- Control: a playlist WITH #EXT-X-ENDLIST was refused (ERR=capture-refused, REQUEST_PUBLISHED=False, zero rows), proving read-only refusal rather than ENDLIST-driven capture.
- Control: a dynamic DASH MPD received ZERO HTTP requests and was refused as dash_live_cannot — no parser path/bypass and no fabricated stream-end.

## Scope notes

- v1 has no engine-side exhaustion detector; the host records the exhaustion event after the finite one-shot segment list is consumed. This is the shipped one-shot design, disclosed rather than represented as an infinite DVR.

## NOT PROVEN (exact blocker)

- `not_proven`: []
- `blocker`: None for DP-12; exhaustion is recorded as a change-only finite-list event with both end/stream signals explicitly false and no refresh loop.

## Reason (honest)

PASS: finite snapshot exhaustion is journaled via the shipped host with endlist_signal=false and stream_end_signal=false read back from the DB; HTTP counters prove no re-fetch after consumption and the controls prove refusal paths. NO self-acceptance; owner acceptance pending.

## Trigger disclosure

No DeskPet UI gesture was used. The TEST-MODE-ONLY --smoke-dvr-* switches drove the shipped composition root; they are inert unless --test-mode AND ProfileRoot.TestModeEnabled AND --smoke-dvr-report are present. Two production files were changed by this evidence package: src/Gannet.Shell/DvrSmoke.cs and src/Gannet.Shell/App.xaml.cs (one new switch). INJECTED_SOURCE is a source label, never a tier. NO self-acceptance; owner acceptance pending.
