# DP-92-09 — REAL-ENGINE observed (POST-FIX RECHECK)

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root of the FIXED source: fresh Release Gannet.sln -c Release -> temp -o q92-shipped-r2; Gannet.Shell.exe SHA 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606 (stub, unchanged), Gannet.Shell.dll SHA d810731da030cfb938a74afcda43ac8d67511df3bd700c79802abcf7e8e84b0e (carries the owner's MainWindow.xaml.cs fix; previous build DLL SHA was c279f0b79bfe7314c1c84933a36ca0eb00b54873d31a96935cd000467d078464). TEST-MODE-ONLY --test-mode --test-profile launches against NEW disposable profiles only; REAL locally-served DASH MPD / HLS master+media playlists; production profile %LOCALAPPDATA%\Gannet never opened. Composition qualifier 'shipped' describes the build and the intake, not an assumption that each DP passed.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T17:47:40Z
- **artifact**: docs/evidence/TASK-0.92/integration/Q92-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: real locally-served HLS master/media playlists; shipped audio-only path produces a real audio file.

## Scenarios included (this recheck)
hls_m4a, hls_mp3

## measured (verbatim from measured-r3.json)

### case: hls_m4a (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\daf1824c05c845eebc97fa946134bb4a, app_pid 19484)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\daf1824c05c845eebc97fa946134bb4a
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:27583/hls/master.m3u8
- `hook_report.KIND`: hls
- `hook_report.FORMAT_ARG`: m4a
- `hook_report.HOST_WIRED`: True
- `hook_report.FORMAT`: M4A
- `hook_report.TARGET_EXTENSION`: .m4a
- `hook_report.FFMPEG_AVAILABLE`: True
- `hook_report.FORMAT_AVAILABLE`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.REQUEST_PUBLISHED`: True
- `hook_report.DOWNLOAD_ID`: 9a5f66271a984a01823e46835ff304e0
- `hook_report.LAST_REQUEST_SOURCE`: smoke-audio-hook
- `hook_report.SELECTION_STATUS`: selected
- `hook_report.SELECTION_TARGET_EXTENSION`: .m4a
- `hook_report.LAST_SELECTION_SOURCE`: smoke-audio-hook
- `hook_report.INVOCATION_COUNT`: 1
- `hook_report.SELECTION_COUNT`: 1
- `hook_report.INVOCATION_COUNT_DELTA`: 1
- `hook_report.SELECTION_COUNT_DELTA`: 1
- `hook_report.WAIT_TICKS`: 1
- `hook_report.ROW_FOUND`: True
- `hook_report.ROW_ID`: audio-extract-9a5f66271a984a01823e46835ff304e0.m4a
- `hook_report.ROW_URL`: http://127.0.0.1:27583/hls/master.m3u8
- `hook_report.ROW_STATE`: Running
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\daf1824c05c845eebc97fa946134bb4a\downloads\Videos\audio-extract-9a5f66271a984a01823e46835ff304e0.m4a
- `hook_report.TARGET_EXTENSION_READBACK`: .m4a
- `hook_report.TARGET_EXTENSION_MATCHES`: True
- `hook_report.AUDIO_ONLY_STATE_CONFIRMED`: True
- `hook_report.JOURNAL_ROWS.audio.extraction_invoked`: 1
- `hook_report.JOURNAL_ROWS.audio.format_selected`: 1
- `hook_report.JOURNAL_ROWS.audio.conversion_completed`: 0
- `hook_report.JOURNAL_ROWS.audio.drm_refused`: 0
- `hook_report.JOURNAL_ROWS.audio.config_changed`: 0
- `hook_report.JOURNAL_ROWS.audio.flag_changed`: 0
- `hook_report.JOURNAL_ROWS.audio.recovered`: 0
- `hook_report.JOURNAL_ROWS.audio.invalid_store`: 0
- `hook_report.DONE`: 1

#### persisted row readback (verbatim)
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:27583/hls/master.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\daf1824c05c845eebc97fa946134bb4a\\downloads\\Videos\\audio-extract-9a5f66271a984a01823e46835ff304e0.m4a", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\daf1824c05c845eebc97fa946134bb4a\\journal\\9748a60c8dfc44029049916dc11a1aaa.state.json", "CycleId": "b6e67c5d4caa4ac7b92747ced571fe64", "FileName": "audio-extract-9a5f66271a984a01823e46835ff304e0.m4a", "TotalSize": 41297, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:44:28.8944092Z", "StartedUtc": "2026-11-22T17:44:28.8311315Z", "CompletedUtc": "2026-11-22T17:44:29.1042099Z", "ActiveMilliseconds": 179.4037, "State": 3, "Error": null, "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)
- `file.produced_file.exists`: True
- `file.produced_file.size`: 41297
- `file.produced_file.sha256`: 5e2b600f7b458337f6ba0612eda35ad17437a0b8b4c79af71eb98356603ab11f
- `file.produced_file.first16_hex`: 000000206674797069736f6d00000200
- `file.produced_file.is_mp4_container`: True
- `file.produced_file.is_mp3_mpeg_sync`: False
- `file.produced_file.is_mp3_frame_sync`: False
- `file.produced_file_probe.exists`: True
- `file.produced_file_probe.ffmpeg_probe_audio_stream_lines`: ["Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 125 kb/s (default)"]
- `file.produced_file_probe.ffmpeg_probe_duration_lines`: ["Duration: 00:00:02.52, start: 0.000000, bitrate: 130 kb/s"]
- `file.produced_file_probe.ffmpeg_probe_exit_code`: 1
- `file.produced_file_final_size`: 41297

#### journal (verbatim)
- `journal_audio.audio.extraction_invoked`: [{"ts": "2026-11-22T17:44:28.7522782+00:00", "torrent_id": "9a5f66271a984a01823e46835ff304e0", "evidence": "{\"format\":\"M4A\",\"target_extension\":\".m4a\",\"invocation_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.format_selected`: [{"ts": "2026-11-22T17:44:28.7539250+00:00", "torrent_id": "9a5f66271a984a01823e46835ff304e0", "evidence": "{\"format\":\"M4A\",\"target_extension\":\".m4a\",\"selection_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.conversion_completed`: []
- `journal_audio.audio.drm_refused`: []
- `journal_audio.audio.config_changed`: []
- `journal_audio.audio.flag_changed`: []
- `journal_audio.audio.recovered`: []
- `journal_audio.audio.invalid_store`: []

### case: hls_mp3 (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0dbae08d35a64ded9cb8f4a85f51f8ff, app_pid 3580)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0dbae08d35a64ded9cb8f4a85f51f8ff
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:27583/hls/master.m3u8
- `hook_report.KIND`: hls
- `hook_report.FORMAT_ARG`: mp3
- `hook_report.HOST_WIRED`: True
- `hook_report.FORMAT`: MP3
- `hook_report.TARGET_EXTENSION`: .mp3
- `hook_report.FFMPEG_AVAILABLE`: True
- `hook_report.FORMAT_AVAILABLE`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.REQUEST_PUBLISHED`: True
- `hook_report.DOWNLOAD_ID`: f161d2e55f9b43b0a21d103e4959287a
- `hook_report.LAST_REQUEST_SOURCE`: smoke-audio-hook
- `hook_report.SELECTION_STATUS`: selected
- `hook_report.SELECTION_TARGET_EXTENSION`: .mp3
- `hook_report.LAST_SELECTION_SOURCE`: smoke-audio-hook
- `hook_report.INVOCATION_COUNT`: 1
- `hook_report.SELECTION_COUNT`: 1
- `hook_report.INVOCATION_COUNT_DELTA`: 1
- `hook_report.SELECTION_COUNT_DELTA`: 1
- `hook_report.WAIT_TICKS`: 1
- `hook_report.ROW_FOUND`: True
- `hook_report.ROW_ID`: audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3
- `hook_report.ROW_URL`: http://127.0.0.1:27583/hls/master.m3u8
- `hook_report.ROW_STATE`: Probing
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0dbae08d35a64ded9cb8f4a85f51f8ff\downloads\Videos\audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3
- `hook_report.TARGET_EXTENSION_READBACK`: .mp3
- `hook_report.TARGET_EXTENSION_MATCHES`: True
- `hook_report.AUDIO_ONLY_STATE_CONFIRMED`: True
- `hook_report.JOURNAL_ROWS.audio.extraction_invoked`: 1
- `hook_report.JOURNAL_ROWS.audio.format_selected`: 1
- `hook_report.JOURNAL_ROWS.audio.conversion_completed`: 0
- `hook_report.JOURNAL_ROWS.audio.drm_refused`: 0
- `hook_report.JOURNAL_ROWS.audio.config_changed`: 0
- `hook_report.JOURNAL_ROWS.audio.flag_changed`: 0
- `hook_report.JOURNAL_ROWS.audio.recovered`: 0
- `hook_report.JOURNAL_ROWS.audio.invalid_store`: 0
- `hook_report.DONE`: 1

#### persisted row readback (verbatim)
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:27583/hls/master.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0dbae08d35a64ded9cb8f4a85f51f8ff\\downloads\\Videos\\audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0dbae08d35a64ded9cb8f4a85f51f8ff\\journal\\56d6656a0d3849608181eae8a24fee1e.state.json", "CycleId": "f2c03ddafeb944f5a4507ef946bdfc86", "FileName": "audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3", "TotalSize": 41297, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:44:38.2626937Z", "StartedUtc": "2026-11-22T17:44:38.2287627Z", "CompletedUtc": null, "ActiveMilliseconds": 386.17, "State": 5, "Error": "FFmpeg audio extraction failed (exit -22): [AVFormatContext @ 00000299e5e01d00] Unable to choose an output format for 'C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0dbae08d35a64ded9cb8f4a85f51f8ff\\downloads\\Videos\\audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3.part'; use a standard extension for the filename or specify the format manually.\r\n[out#0 @ 00000299e5da5440] Error initializing the muxer for C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0dbae08d35a64ded9cb8f4a85f51f8ff\\downloads\\Videos\\audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3.part: Invalid argument\r\nError opening output file C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0dbae08d35a64ded9cb8f4a85f51f8ff\\downloads\\Videos\\audio-extract-f161d2e55f9b43b0a21d103e4959287a.mp3.part.\r\nError opening output files: Invalid argument", "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Error

#### produced file readback (verbatim)
- `file.produced_file.exists`: False
- `file.produced_file.size`: 0
- `file.produced_file_probe.exists`: False
- `file.produced_file_final_size`: 0

#### journal (verbatim)
- `journal_audio.audio.extraction_invoked`: [{"ts": "2026-11-22T17:44:38.0786514+00:00", "torrent_id": "f161d2e55f9b43b0a21d103e4959287a", "evidence": "{\"format\":\"MP3\",\"target_extension\":\".mp3\",\"invocation_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.format_selected`: [{"ts": "2026-11-22T17:44:38.0829284+00:00", "torrent_id": "f161d2e55f9b43b0a21d103e4959287a", "evidence": "{\"format\":\"MP3\",\"target_extension\":\".mp3\",\"selection_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.conversion_completed`: []
- `journal_audio.audio.drm_refused`: []
- `journal_audio.audio.config_changed`: []
- `journal_audio.audio.flag_changed`: []
- `journal_audio.audio.recovered`: []
- `journal_audio.audio.invalid_store`: []

## Proven subset
- HLS quick-action .m4a run produced a real 41,297-byte file: first16 '000000206674797069736f6d00000200' (ftyp/isom), SHA-256 5e2b600f7b458337f6ba0612eda35ad17437a0b8b4c79af71eb98356603ab11f, ffmpeg probe 'Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 125 kb/s', 'Duration: 00:00:02.52'; persisted State=3 Completed, extension .m4a.
- The produced bytes are NOT the served master playlist (SHA f0550bac...4302, 371 bytes) -- the previous run's failure is closed; ROW_STREAM_TYPE='hls' and the shipped HlsDownloader audioOnly branch produced the file.

## NOT PROVEN (exact blocker)
- `blocker`: None for DP-09 at REAL-ENGINE tier; the .mp3-specific defect is isolated in DP-10.
- The .mp3 variant is covered separately by DP-10 (still NOT PROVEN).

## Reason (honest)
PASS: real HLS master/media playlists, shipped audio-only branch, real AAC/fMP4 .m4a bytes and independent file/probe readback. NO self-acceptance; owner acceptance pending.

## Trigger disclosure
No DeskPet UI gesture was used. The shipped TEST-MODE-ONLY switches (--smoke-audio-report/--smoke-audio-url/--smoke-audio-format/--smoke-audio-kind; plus the shipped --smoke-dash-*/--smoke-hls-* paths for the unchanged DP-11) drove the shipped composition root. Inert unless --test-mode AND a validated disposable --test-profile are present. Production file changes for this recheck were made ONLY by the owner in src/Gannet.Shell/MainWindow.xaml.cs (stream-kind derivation); no production file was changed by this evidence package and the test-mode hook was not modified. INJECTED_SOURCE is a source label, never a tier. NO self-acceptance; owner acceptance pending.
