# DP-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root of the freshly built source: Gannet.sln -c Release -> temp -o q93-shipped; Gannet.Shell.exe SHA256 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606 (launcher stub, unchanged), Gannet.Shell.dll SHA256 1d92d56d6b948ab15a81fd16f917be22f9c26cac001e56ca9c0becd753aeab24, Gannet.Core.dll SHA256 47fa1d0015af335d4ce6af2f1dc6abe0274fe012a687d92898ffef5558069b8c. TEST-MODE-ONLY --test-mode --test-profile launches against NEW disposable profiles only; the production profile %LOCALAPPDATA%\Gannet is never opened. REAL locally-served LIVE HLS media playlists (no #EXT-X-ENDLIST) with REAL MPEG-TS bytes from the shipped ffmpeg. Composition qualifier 'shipped' describes the build and the intake, not an assumption that each DP passed.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T18:57:38Z
- **artifact**: docs/evidence/TASK-0.93/integration/Q93-engine-proofs.json
- **verdict**: PASS

## Claim

DP-10: real output remuxing via the EXISTING DashMuxer.RemuxToMp4 / shipped HLS assembly — readback of the produced file; no new muxer.

## Scenarios included

dp07_user_stop, dp09_second_snapshot

## measured + readback (verbatim from measured.json)

### readback source

- `source`: SHIPPED app's own --smoke-dvr-* JSON witness + its own persisted downloads.json + journal/observer-journal.db dvr.* rows + produced-file bytes + bundled-ffmpeg probe + loopback HTTP request counters, read back by the harness from the disposable profiles. Cases: dp07_user_stop, dp09_second_snapshot.
- `composition`: shipped

### case: dp07_user_stop (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b, app_pid 31456, cli `--test-mode --test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b --smoke-dvr-report C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b\dvr-report.json --smoke-dvr-url http://127.0.0.1:21979/hls/live-a.m3u8 --smoke-dvr-variant variant-live-a --smoke-dvr-stop-reason user_stop`)

#### hook report + readback (verbatim fields)

- `hook_report.HOOK`: DvrSmoke/AutoSmokeDvr
- `hook_report.HOOK_REVISION`: TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real — no new muxer, probe, download path, refresh loop or rolling DVR
- `hook_report.URL`: http://127.0.0.1:21979/hls/live-a.m3u8
- `hook_report.VARIANT_ARG`: variant-live-a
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
- `hook_report.DOWNLOAD_ID`: e654dc29f55043c3a57358b15ae2b148
- `hook_report.LAST_REQUEST_SOURCE`: smoke-dvr-hook
- `hook_report.REQUEST_VARIANT_ID`: variant-live-a
- `hook_report.WAIT_TICKS`: 1
- `hook_report.ROW_FOUND`: True
- `hook_report.ROW_ID`: dvr-e654dc29f55043c3a57358b15ae2b148.mp4
- `hook_report.ROW_URL`: http://127.0.0.1:21979/hls/live-a.m3u8
- `hook_report.ROW_STATE`: Running
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: variant-live-a
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b\downloads\Videos\dvr-e654dc29f55043c3a57358b15ae2b148.mp4
- `hook_report.TARGET_EXTENSION_READBACK`: .mp4
- `hook_report.TARGET_EXTENSION_OK`: True
- `hook_report.STREAM_TYPE_HLS_CONFIRMED`: True
- `hook_report.STOPPED_ID`: e654dc29f55043c3a57358b15ae2b148
- `hook_report.STOP_COUNT_DELTA`: 1
- `hook_report.RESULT_STATUS`: captured
- `hook_report.RESULT_STOP_REASON`: user_stop
- `hook_report.LAST_RESULT_STOP_REASON`: user_stop
- `hook_report.STOP_REASON_JOURNAL_ROWS`: 1
- `hook_report.FINAL_WAIT_TICKS`: 2
- `hook_report.ROW_FINAL_STATE`: Completed
- `hook_report.ROW_FINAL_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b\downloads\Videos\dvr-e654dc29f55043c3a57358b15ae2b148.mp4
- `hook_report.ROW_FINAL_EXTENSION`: .mp4
- `hook_report.ROW_FINAL_ERROR`: 
- `hook_report.PRODUCED_EXISTS`: True
- `hook_report.PRODUCED_SIZE`: 48734
- `hook_report.PRODUCED_SHA256`: 29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889
- `hook_report.PRODUCED_FIRST16_HEX`: 0000001c6674797069736f6d00000200
- `hook_report.PRODUCED_IS_MP4_FTYP`: True
- `hook_report.PRODUCED_IS_TS_SYNC`: False
- `hook_report.PRODUCED_TS_SYNC_FIRST_BYTE`: False
- `hook_report.JOURNAL_ROWS.dvr.recording_started`: 1
- `hook_report.JOURNAL_ROWS.dvr.recording_stopped`: 1
- `hook_report.JOURNAL_ROWS.dvr.snapshot_exhausted`: 0
- `hook_report.JOURNAL_ROWS.dvr.config_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.flag_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.recovered`: 0
- `hook_report.JOURNAL_ROWS.dvr.invalid_store`: 0
- `hook_report.JOURNAL_EMISSION_COUNT`: 2
- `hook_report.STOP_JOURNAL_KIND`: dvr.recording_stopped
- `hook_report.STOP_JOURNAL_EVIDENCE`: ["{\"stop_reason\":\"user_stop\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"]
- `hook_report.EVIDENCE_STOP_REASON`: user_stop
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
  "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\37c9a3efcdad4753b90ac9a1460d253b",
  "TEST_MODE_ENABLED": true,
  "INJECTED_SOURCE": "test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real \u2014 no new muxer, probe, download path, refresh loop or rolling DVR",
  "URL": "http://127.0.0.1:21979/hls/live-a.m3u8",
  "VARIANT_ARG": "variant-live-a",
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
  "DOWNLOAD_ID": "e654dc29f55043c3a57358b15ae2b148",
  "LAST_REQUEST_SOURCE": "smoke-dvr-hook",
  "REQUEST_VARIANT_ID": "variant-live-a",
  "WAIT_TICKS": 1,
  "ROW_FOUND": true,
  "ROW_ID": "dvr-e654dc29f55043c3a57358b15ae2b148.mp4",
  "ROW_URL": "http://127.0.0.1:21979/hls/live-a.m3u8",
  "ROW_STATE": "Running",
  "ROW_STREAM_TYPE": "hls",
  "ROW_CATEGORY": "Videos",
  "ROW_DASH_VIDEO_ID": "variant-live-a",
  "ROW_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\37c9a3efcdad4753b90ac9a1460d253b\\downloads\\Videos\\dvr-e654dc29f55043c3a57358b15ae2b148.mp4",
  "TARGET_EXTENSION_READBACK": ".mp4",
  "TARGET_EXTENSION_OK": true,
  "STREAM_TYPE_HLS_CONFIRMED": true,
  "STOPPED_ID": "e654dc29f55043c3a57358b15ae2b148",
  "STOP_COUNT_DELTA": 1,
  "RESULT_STATUS": "captured",
  "RESULT_STOP_REASON": "user_stop",
  "LAST_RESULT_STOP_REASON": "user_stop",
  "STOP_REASON_JOURNAL_ROWS": 1,
  "FINAL_WAIT_TICKS": 2,
  "ROW_FINAL_STATE": "Completed",
  "ROW_FINAL_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\37c9a3efcdad4753b90ac9a1460d253b\\downloads\\Videos\\dvr-e654dc29f55043c3a57358b15ae2b148.mp4",
  "ROW_FINAL_EXTENSION": ".mp4",
  "ROW_FINAL_ERROR": "",
  "PRODUCED_EXISTS": true,
  "PRODUCED_SIZE": 48734,
  "PRODUCED_SHA256": "29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889",
  "PRODUCED_FIRST16_HEX": "0000001c6674797069736f6d00000200",
  "PRODUCED_IS_MP4_FTYP": true,
  "PRODUCED_IS_TS_SYNC": false,
  "PRODUCED_TS_SYNC_FIRST_BYTE": false,
  "JOURNAL_ROWS": {
    "dvr.recording_started": 1,
    "dvr.recording_stopped": 1,
    "dvr.snapshot_exhausted": 0,
    "dvr.config_changed": 0,
    "dvr.flag_changed": 0,
    "dvr.recovered": 0,
    "dvr.invalid_store": 0
  },
  "JOURNAL_EMISSION_COUNT": 2,
  "STOP_JOURNAL_KIND": "dvr.recording_stopped",
  "STOP_JOURNAL_EVIDENCE": [
    "{\u0022stop_reason\u0022:\u0022user_stop\u0022,\u0022endlist_signal\u0022:false,\u0022stream_end_signal\u0022:false,\u0022one_shot\u0022:true}"
  ],
  "EVIDENCE_STOP_REASON": "user_stop",
  "EVIDENCE_ENDLIST_SIGNAL": false,
  "EVIDENCE_STREAM_END_SIGNAL": false,
  "EVIDENCE_ONE_SHOT": true,
  "NO_FABRICATED_ENDLIST_OR_STREAM_END": true,
  "DONE": 1
}
```

#### persisted rows readback (verbatim)

- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:21979/hls/live-a.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\37c9a3efcdad4753b90ac9a1460d253b\\downloads\\Videos\\dvr-e654dc29f55043c3a57358b15ae2b148.mp4", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\37c9a3efcdad4753b90ac9a1460d253b\\journal\\283ed8f0a71d46f2bf8821d4a272ffc1.state.json", "CycleId": "13687790ec3b4992a6b6f161b19d0f2c", "FileName": "dvr-e654dc29f55043c3a57358b15ae2b148.mp4", "TotalSize": 59220, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "DVR", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T18:53:10.8580509Z", "StartedUtc": "2026-11-22T18:53:10.8384973Z", "CompletedUtc": "2026-11-22T18:53:11.0914759Z", "ActiveMilliseconds": 174.47, "State": 3, "Error": null, "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "variant-live-a", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)

- `file.produced_file`: {"exists": true, "size": 48734, "sha256": "29830649d89c68703941389ba74306a3f87605ac2af5cdef9013d48e6371d889", "first16_hex": "0000001c6674797069736f6d00000200", "is_mp4_container": true, "is_ts_sync": false}
- `file.produced_file_probe`: {"exists": true, "ffmpeg_probe_stream_lines": ["Duration: 00:00:03.13, start: 0.000000, bitrate: 124 kb/s", "Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 120 kb/s (default)"], "ffmpeg_probe_exit_code": 1}
- `file.produced_file_final_size`: 48734

#### journal dvr.* rows (verbatim)

- `journal_dvr`: {"dvr.recording_started": [{"ts": "2026-11-22T18:53:10.7628626+00:00", "torrent_id": "e654dc29f55043c3a57358b15ae2b148", "actor": "user", "evidence": "{\"url\":\"http://[REDACTED-IP]:21979/hls/live-a.m3u8\",\"variant_id\":\"variant-live-a\",\"one_shot_snapshot\":true,\"refresh_loop\":false,\"new_download_path\":false,\"source\":\"smoke-dvr-hook\"}"}], "dvr.recording_stopped": [{"ts": "2026-11-22T18:53:10.9754712+00:00", "torrent_id": "e654dc29f55043c3a57358b15ae2b148", "actor": "user", "evidence": "{\"stop_reason\":\"user_stop\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"}], "dvr.snapshot_exhausted": [], "dvr.config_changed": [], "dvr.flag_changed": [], "dvr.recovered": [], "dvr.invalid_store": []}

#### HTTP request counters (verbatim)

- `http_playlist_gets_at_report`: {"/hls/live-a.m3u8": 2}
- `http_playlist_gets_after_3s_idle`: {"/hls/live-a.m3u8": 2}

### case: dp09_second_snapshot (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd, app_pid 35448, cli `--test-mode --test-profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd --smoke-dvr-report C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd\dvr-report.json --smoke-dvr-url http://127.0.0.1:21979/hls/live-b.m3u8 --smoke-dvr-variant variant-live-b --smoke-dvr-stop-reason user_stop`)

#### hook report + readback (verbatim fields)

- `hook_report.HOOK`: DvrSmoke/AutoSmokeDvr
- `hook_report.HOOK_REVISION`: TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real — no new muxer, probe, download path, refresh loop or rolling DVR
- `hook_report.URL`: http://127.0.0.1:21979/hls/live-b.m3u8
- `hook_report.VARIANT_ARG`: variant-live-b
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
- `hook_report.PLAYLIST_TEXT_SHA256`: a9776a66d763975868e1e8e7835d92aa71f160f89480051c41533d8d22f1a83e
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
- `hook_report.DOWNLOAD_ID`: e2dea0d016c64c5ea58b55211b0d6871
- `hook_report.LAST_REQUEST_SOURCE`: smoke-dvr-hook
- `hook_report.REQUEST_VARIANT_ID`: variant-live-b
- `hook_report.WAIT_TICKS`: 1
- `hook_report.ROW_FOUND`: True
- `hook_report.ROW_ID`: dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4
- `hook_report.ROW_URL`: http://127.0.0.1:21979/hls/live-b.m3u8
- `hook_report.ROW_STATE`: Running
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: variant-live-b
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd\downloads\Videos\dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4
- `hook_report.TARGET_EXTENSION_READBACK`: .mp4
- `hook_report.TARGET_EXTENSION_OK`: True
- `hook_report.STREAM_TYPE_HLS_CONFIRMED`: True
- `hook_report.STOPPED_ID`: e2dea0d016c64c5ea58b55211b0d6871
- `hook_report.STOP_COUNT_DELTA`: 1
- `hook_report.RESULT_STATUS`: captured
- `hook_report.RESULT_STOP_REASON`: user_stop
- `hook_report.LAST_RESULT_STOP_REASON`: user_stop
- `hook_report.STOP_REASON_JOURNAL_ROWS`: 1
- `hook_report.FINAL_WAIT_TICKS`: 1
- `hook_report.ROW_FINAL_STATE`: Completed
- `hook_report.ROW_FINAL_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd\downloads\Videos\dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4
- `hook_report.ROW_FINAL_EXTENSION`: .mp4
- `hook_report.ROW_FINAL_ERROR`: 
- `hook_report.PRODUCED_EXISTS`: True
- `hook_report.PRODUCED_SIZE`: 49265
- `hook_report.PRODUCED_SHA256`: 09273ced820a81533d14c2cc4e57ed9e7ad3a00b3e02c5c8ef95eae7532ccbca
- `hook_report.PRODUCED_FIRST16_HEX`: 0000001c6674797069736f6d00000200
- `hook_report.PRODUCED_IS_MP4_FTYP`: True
- `hook_report.PRODUCED_IS_TS_SYNC`: False
- `hook_report.PRODUCED_TS_SYNC_FIRST_BYTE`: False
- `hook_report.JOURNAL_ROWS.dvr.recording_started`: 1
- `hook_report.JOURNAL_ROWS.dvr.recording_stopped`: 1
- `hook_report.JOURNAL_ROWS.dvr.snapshot_exhausted`: 0
- `hook_report.JOURNAL_ROWS.dvr.config_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.flag_changed`: 0
- `hook_report.JOURNAL_ROWS.dvr.recovered`: 0
- `hook_report.JOURNAL_ROWS.dvr.invalid_store`: 0
- `hook_report.JOURNAL_EMISSION_COUNT`: 2
- `hook_report.STOP_JOURNAL_KIND`: dvr.recording_stopped
- `hook_report.STOP_JOURNAL_EVIDENCE`: ["{\"stop_reason\":\"user_stop\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"]
- `hook_report.EVIDENCE_STOP_REASON`: user_stop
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
  "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\1e8ae5f164594b2394fcca2161d4adcd",
  "TEST_MODE_ENABLED": true,
  "INJECTED_SOURCE": "test-mode injected live HLS playlist URL via --smoke-dvr-url (real locally-served one-shot HLS fixture); one read-only playlist fetch, host/AddDownloadAsync/row/journal readback are real \u2014 no new muxer, probe, download path, refresh loop or rolling DVR",
  "URL": "http://127.0.0.1:21979/hls/live-b.m3u8",
  "VARIANT_ARG": "variant-live-b",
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
  "PLAYLIST_TEXT_SHA256": "a9776a66d763975868e1e8e7835d92aa71f160f89480051c41533d8d22f1a83e",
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
  "DOWNLOAD_ID": "e2dea0d016c64c5ea58b55211b0d6871",
  "LAST_REQUEST_SOURCE": "smoke-dvr-hook",
  "REQUEST_VARIANT_ID": "variant-live-b",
  "WAIT_TICKS": 1,
  "ROW_FOUND": true,
  "ROW_ID": "dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4",
  "ROW_URL": "http://127.0.0.1:21979/hls/live-b.m3u8",
  "ROW_STATE": "Running",
  "ROW_STREAM_TYPE": "hls",
  "ROW_CATEGORY": "Videos",
  "ROW_DASH_VIDEO_ID": "variant-live-b",
  "ROW_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\1e8ae5f164594b2394fcca2161d4adcd\\downloads\\Videos\\dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4",
  "TARGET_EXTENSION_READBACK": ".mp4",
  "TARGET_EXTENSION_OK": true,
  "STREAM_TYPE_HLS_CONFIRMED": true,
  "STOPPED_ID": "e2dea0d016c64c5ea58b55211b0d6871",
  "STOP_COUNT_DELTA": 1,
  "RESULT_STATUS": "captured",
  "RESULT_STOP_REASON": "user_stop",
  "LAST_RESULT_STOP_REASON": "user_stop",
  "STOP_REASON_JOURNAL_ROWS": 1,
  "FINAL_WAIT_TICKS": 1,
  "ROW_FINAL_STATE": "Completed",
  "ROW_FINAL_TARGET_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\1e8ae5f164594b2394fcca2161d4adcd\\downloads\\Videos\\dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4",
  "ROW_FINAL_EXTENSION": ".mp4",
  "ROW_FINAL_ERROR": "",
  "PRODUCED_EXISTS": true,
  "PRODUCED_SIZE": 49265,
  "PRODUCED_SHA256": "09273ced820a81533d14c2cc4e57ed9e7ad3a00b3e02c5c8ef95eae7532ccbca",
  "PRODUCED_FIRST16_HEX": "0000001c6674797069736f6d00000200",
  "PRODUCED_IS_MP4_FTYP": true,
  "PRODUCED_IS_TS_SYNC": false,
  "PRODUCED_TS_SYNC_FIRST_BYTE": false,
  "JOURNAL_ROWS": {
    "dvr.recording_started": 1,
    "dvr.recording_stopped": 1,
    "dvr.snapshot_exhausted": 0,
    "dvr.config_changed": 0,
    "dvr.flag_changed": 0,
    "dvr.recovered": 0,
    "dvr.invalid_store": 0
  },
  "JOURNAL_EMISSION_COUNT": 2,
  "STOP_JOURNAL_KIND": "dvr.recording_stopped",
  "STOP_JOURNAL_EVIDENCE": [
    "{\u0022stop_reason\u0022:\u0022user_stop\u0022,\u0022endlist_signal\u0022:false,\u0022stream_end_signal\u0022:false,\u0022one_shot\u0022:true}"
  ],
  "EVIDENCE_STOP_REASON": "user_stop",
  "EVIDENCE_ENDLIST_SIGNAL": false,
  "EVIDENCE_STREAM_END_SIGNAL": false,
  "EVIDENCE_ONE_SHOT": true,
  "NO_FABRICATED_ENDLIST_OR_STREAM_END": true,
  "DONE": 1
}
```

#### persisted rows readback (verbatim)

- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:21979/hls/live-b.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\1e8ae5f164594b2394fcca2161d4adcd\\downloads\\Videos\\dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\1e8ae5f164594b2394fcca2161d4adcd\\journal\\0ddd4918998547d4bdfd5ca2e2718a94.state.json", "CycleId": "33c27f13e4b64a1c8b47c8f9a01e5631", "FileName": "dvr-e2dea0d016c64c5ea58b55211b0d6871.mp4", "TotalSize": 59220, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "DVR", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T18:53:16.8018146Z", "StartedUtc": "2026-11-22T18:53:16.785425Z", "CompletedUtc": "2026-11-22T18:53:17.0236776Z", "ActiveMilliseconds": 173.4629, "State": 3, "Error": null, "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "variant-live-b", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)

- `file.produced_file`: {"exists": true, "size": 49265, "sha256": "09273ced820a81533d14c2cc4e57ed9e7ad3a00b3e02c5c8ef95eae7532ccbca", "first16_hex": "0000001c6674797069736f6d00000200", "is_mp4_container": true, "is_ts_sync": false}
- `file.produced_file_probe`: {"exists": true, "ffmpeg_probe_stream_lines": ["Duration: 00:00:03.13, start: 0.000000, bitrate: 125 kb/s", "Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 121 kb/s (default)"], "ffmpeg_probe_exit_code": 1}
- `file.produced_file_final_size`: 49265

#### journal dvr.* rows (verbatim)

- `journal_dvr`: {"dvr.recording_started": [{"ts": "2026-11-22T18:53:16.7200550+00:00", "torrent_id": "e2dea0d016c64c5ea58b55211b0d6871", "actor": "user", "evidence": "{\"url\":\"http://[REDACTED-IP]:21979/hls/live-b.m3u8\",\"variant_id\":\"variant-live-b\",\"one_shot_snapshot\":true,\"refresh_loop\":false,\"new_download_path\":false,\"source\":\"smoke-dvr-hook\"}"}], "dvr.recording_stopped": [{"ts": "2026-11-22T18:53:16.9255946+00:00", "torrent_id": "e2dea0d016c64c5ea58b55211b0d6871", "actor": "user", "evidence": "{\"stop_reason\":\"user_stop\",\"endlist_signal\":false,\"stream_end_signal\":false,\"one_shot\":true}"}], "dvr.snapshot_exhausted": [], "dvr.config_changed": [], "dvr.flag_changed": [], "dvr.recovered": [], "dvr.invalid_store": []}

#### HTTP request counters (verbatim)

- `http_playlist_gets_at_report`: {"/hls/live-b.m3u8": 2}
- `http_playlist_gets_after_3s_idle`: {"/hls/live-b.m3u8": 2}

## Proven subset

- The DVR row's .ts override is normalised by the shipped EnsureTargetExtension(DownloadManager.cs:3338-3372) to '.mp4' because MediaPanelAllowTs/CanRemuxToMp4 prefer MP4; measured ROW_FINAL_EXTENSION='.mp4' and persisted FileName end in '.mp4'. HlsDownloader.RunAsync then takes the existing tsToMp4 branch (HlsDownloader.cs:197-206) calling DashMuxer.RemuxToMp4 — no new muxer.
- Produced bytes are a real ISO-BMFF file, not a renamed TS: first16_hex '0000001c6674797069736f6d00000200' (ftyp/isom) in both cases; IS_MP4_FTYP=True; ffmpeg probe reports 'Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono' with real 3.13 s duration and per-case bitrates 120/121 kb/s.
- Harness preflight independently remuxed the same concatenated TS fixture with the shipped ffmpeg (exit_code=0, ftyp output), confirming the media shape the shipped RemuxToMp4 consumes is real and remuxable.
- Raw TS segment sizes/hashes and the produced MP4 SHA are recorded in the raw witnesses; no partial-file claim (persisted Error=None, State=3).

## Scope notes

- The v1 DVR target begins as '.ts'; the shipped EnsureTargetExtension step selects '.mp4' when the bundled ffmpeg is present. The measured final target is '.mp4', so the existing RemuxToMp4 branch is genuinely exercised.

## NOT PROVEN (exact blocker)

- `not_proven`: []
- `blocker`: None for DP-10; real remuxed MP4 bytes were produced and read back via the shipped remuxer.

## Reason (honest)

PASS: the produced file is a real remuxed MP4 with ftyp magic and a real AAC stream, generated by the shipped HlsDownloader/DashMuxer path. NO self-acceptance; owner acceptance pending.

## Trigger disclosure

No DeskPet UI gesture was used. The TEST-MODE-ONLY --smoke-dvr-* switches drove the shipped composition root; they are inert unless --test-mode AND ProfileRoot.TestModeEnabled AND --smoke-dvr-report are present. Two production files were changed by this evidence package: src/Gannet.Shell/DvrSmoke.cs and src/Gannet.Shell/App.xaml.cs (one new switch). INJECTED_SOURCE is a source label, never a tier. NO self-acceptance; owner acceptance pending.
