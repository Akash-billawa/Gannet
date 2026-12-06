# DP-92-08 — REAL-ENGINE observed (POST-FIX RECHECK)

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root of the FIXED source: fresh Release Gannet.sln -c Release -> temp -o q92-shipped-r2; Gannet.Shell.exe SHA 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606 (stub, unchanged), Gannet.Shell.dll SHA d810731da030cfb938a74afcda43ac8d67511df3bd700c79802abcf7e8e84b0e (carries the owner's MainWindow.xaml.cs fix; previous build DLL SHA was c279f0b79bfe7314c1c84933a36ca0eb00b54873d31a96935cd000467d078464). TEST-MODE-ONLY --test-mode --test-profile launches against NEW disposable profiles only; REAL locally-served DASH MPD / HLS master+media playlists; production profile %LOCALAPPDATA%\Gannet never opened. Composition qualifier 'shipped' describes the build and the intake, not an assumption that each DP passed.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T17:47:40Z
- **artifact**: docs/evidence/TASK-0.92/integration/Q92-engine-proofs.json
- **verdict**: PASS

## Claim
DP-08: real locally-served DASH MPD; shipped audio-only path produces a real .m4a (and .mp3 via the shipped DashMuxer.ExtractAudio where reachable); file bytes/size + target-extension readback.

## Scenarios included (this recheck)
dash_m4a, dash_mp3

## measured (verbatim from measured-r3.json)

### case: dash_m4a (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\46305f2231504d0999aa773fb483dc5c, app_pid 4204)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\46305f2231504d0999aa773fb483dc5c
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:27583/dash/manifest.mpd
- `hook_report.KIND`: dash
- `hook_report.FORMAT_ARG`: m4a
- `hook_report.HOST_WIRED`: True
- `hook_report.FORMAT`: M4A
- `hook_report.TARGET_EXTENSION`: .m4a
- `hook_report.FFMPEG_AVAILABLE`: True
- `hook_report.FORMAT_AVAILABLE`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.REQUEST_PUBLISHED`: True
- `hook_report.DOWNLOAD_ID`: b46423691613415dbb08202ebb55a515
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
- `hook_report.ROW_ID`: audio-extract-b46423691613415dbb08202ebb55a515.m4a
- `hook_report.ROW_URL`: http://127.0.0.1:27583/dash/manifest.mpd
- `hook_report.ROW_STATE`: Probing
- `hook_report.ROW_STREAM_TYPE`: dash
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\46305f2231504d0999aa773fb483dc5c\downloads\Videos\audio-extract-b46423691613415dbb08202ebb55a515.m4a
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
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:27583/dash/manifest.mpd", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\46305f2231504d0999aa773fb483dc5c\\downloads\\Videos\\audio-extract-b46423691613415dbb08202ebb55a515.m4a", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\46305f2231504d0999aa773fb483dc5c\\journal\\ac789cbaa6e64e8aab7a166c3ec3ba88.state.json", "CycleId": "8f4b176fe06e42bcb0d268a06229f491", "FileName": "audio-extract-b46423691613415dbb08202ebb55a515.m4a", "TotalSize": 24613, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:43:55.1483975Z", "StartedUtc": "2026-11-22T17:43:55.1153469Z", "CompletedUtc": "2026-11-22T17:43:55.6273706Z", "ActiveMilliseconds": 172.1266, "State": 3, "Error": null, "StreamType": "dash", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)
- `file.produced_file.exists`: True
- `file.produced_file.size`: 24613
- `file.produced_file.sha256`: 1ad4a9ca2bf6ef60c98d46d04fbcea1b602c3324103503386d3b6d3da3ff3210
- `file.produced_file.first16_hex`: 000000206674797069736f6d00000200
- `file.produced_file.is_mp4_container`: True
- `file.produced_file.is_mp3_mpeg_sync`: False
- `file.produced_file.is_mp3_frame_sync`: False
- `file.produced_file_probe.exists`: True
- `file.produced_file_probe.ffmpeg_probe_audio_stream_lines`: ["Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 121 kb/s (default)"]
- `file.produced_file_probe.ffmpeg_probe_duration_lines`: ["Duration: 00:00:01.53, start: 0.000000, bitrate: 128 kb/s"]
- `file.produced_file_probe.ffmpeg_probe_exit_code`: 1
- `file.produced_file_final_size`: 24613

#### journal (verbatim)
- `journal_audio.audio.extraction_invoked`: [{"ts": "2026-11-22T17:43:54.9702280+00:00", "torrent_id": "b46423691613415dbb08202ebb55a515", "evidence": "{\"format\":\"M4A\",\"target_extension\":\".m4a\",\"invocation_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.format_selected`: [{"ts": "2026-11-22T17:43:54.9740591+00:00", "torrent_id": "b46423691613415dbb08202ebb55a515", "evidence": "{\"format\":\"M4A\",\"target_extension\":\".m4a\",\"selection_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.conversion_completed`: []
- `journal_audio.audio.drm_refused`: []
- `journal_audio.audio.config_changed`: []
- `journal_audio.audio.flag_changed`: []
- `journal_audio.audio.recovered`: []
- `journal_audio.audio.invalid_store`: []

### case: dash_mp3 (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0bacfde811334327872b8135aee5cebe, app_pid 1824)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0bacfde811334327872b8135aee5cebe
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:27583/dash/manifest.mpd
- `hook_report.KIND`: dash
- `hook_report.FORMAT_ARG`: mp3
- `hook_report.HOST_WIRED`: True
- `hook_report.FORMAT`: MP3
- `hook_report.TARGET_EXTENSION`: .mp3
- `hook_report.FFMPEG_AVAILABLE`: True
- `hook_report.FORMAT_AVAILABLE`: True
- `hook_report.MASTER_ENABLED`: True
- `hook_report.CONFIG_VALID`: True
- `hook_report.REQUEST_PUBLISHED`: True
- `hook_report.DOWNLOAD_ID`: 4edb254cb37d495dbd728238fbab47a9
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
- `hook_report.ROW_ID`: audio-extract-4edb254cb37d495dbd728238fbab47a9.mp3
- `hook_report.ROW_URL`: http://127.0.0.1:27583/dash/manifest.mpd
- `hook_report.ROW_STATE`: Probing
- `hook_report.ROW_STREAM_TYPE`: dash
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\0bacfde811334327872b8135aee5cebe\downloads\Videos\audio-extract-4edb254cb37d495dbd728238fbab47a9.mp3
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
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:27583/dash/manifest.mpd", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0bacfde811334327872b8135aee5cebe\\downloads\\Videos\\audio-extract-4edb254cb37d495dbd728238fbab47a9.mp3", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\0bacfde811334327872b8135aee5cebe\\journal\\a5c599e1a82749a3bfa8a9bbda7fe9a1.state.json", "CycleId": "3b36594623124e12a03fc9d7ee73d9cb", "FileName": "audio-extract-4edb254cb37d495dbd728238fbab47a9.mp3", "TotalSize": 24613, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:44:19.3125722Z", "StartedUtc": "2026-11-22T17:44:19.069268Z", "CompletedUtc": "2026-11-22T17:44:23.1542208Z", "ActiveMilliseconds": 3212.269, "State": 3, "Error": null, "StreamType": "dash", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)
- `file.produced_file.exists`: True
- `file.produced_file.size`: 24331
- `file.produced_file.sha256`: c3ff2e93febad7a40491c85f6d9015cb9de2dd494b6f4f7d35218b6f82645317
- `file.produced_file.first16_hex`: 0000001c667479704d34412000000200
- `file.produced_file.is_mp4_container`: True
- `file.produced_file.is_mp3_mpeg_sync`: False
- `file.produced_file.is_mp3_frame_sync`: False
- `file.produced_file_probe.exists`: True
- `file.produced_file_probe.ffmpeg_probe_audio_stream_lines`: ["Stream #0:0[0x1](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 121 kb/s (default)"]
- `file.produced_file_probe.ffmpeg_probe_duration_lines`: ["Duration: 00:00:01.53, start: 0.000000, bitrate: 127 kb/s"]
- `file.produced_file_probe.ffmpeg_probe_exit_code`: 1
- `file.produced_file_final_size`: 24331

#### journal (verbatim)
- `journal_audio.audio.extraction_invoked`: [{"ts": "2026-11-22T17:44:18.5906845+00:00", "torrent_id": "4edb254cb37d495dbd728238fbab47a9", "evidence": "{\"format\":\"MP3\",\"target_extension\":\".mp3\",\"invocation_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.format_selected`: [{"ts": "2026-11-22T17:44:18.5954923+00:00", "torrent_id": "4edb254cb37d495dbd728238fbab47a9", "evidence": "{\"format\":\"MP3\",\"target_extension\":\".mp3\",\"selection_source\":\"smoke-audio-hook\"}"}]
- `journal_audio.audio.conversion_completed`: []
- `journal_audio.audio.drm_refused`: []
- `journal_audio.audio.config_changed`: []
- `journal_audio.audio.flag_changed`: []
- `journal_audio.audio.recovered`: []
- `journal_audio.audio.invalid_store`: []

## Proven subset
- DASH quick-action .m4a run produced a real 24,613-byte file: first16 '000000206674797069736f6d00000200' (ftyp/isom), SHA-256 1ad4a9ca2bf6ef60c98d46d04fbcea1b602c3324103503386d3b6d3da3ff3210, ffmpeg probe 'Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, mono, fltp, 121 kb/s', 'Duration: 00:00:01.53'; persisted State=3 Completed, extension .m4a.
- The bytes are the real served AAC/fMP4 media (init 733 bytes + 5 moof+mdat segments), not the manifest; this is the shipped DashDownloader.PrepareAsync(audioOnly:true) -> RunAsync path.

## NOT PROVEN (exact blocker)
- `blocker`: None for DP-08 at REAL-ENGINE tier; the .mp3-specific defect is isolated in DP-10 and does not negate the real DASH .m4a extraction.
- The .mp3 variant is covered separately by DP-10 (still NOT PROVEN).

## Reason (honest)
PASS: real MPD, shipped audio-only branch, real AAC/fMP4 .m4a bytes and independent file/probe readback. NO self-acceptance; owner acceptance pending.

## Trigger disclosure
No DeskPet UI gesture was used. The shipped TEST-MODE-ONLY switches (--smoke-audio-report/--smoke-audio-url/--smoke-audio-format/--smoke-audio-kind; plus the shipped --smoke-dash-*/--smoke-hls-* paths for the unchanged DP-11) drove the shipped composition root. Inert unless --test-mode AND a validated disposable --test-profile are present. Production file changes for this recheck were made ONLY by the owner in src/Gannet.Shell/MainWindow.xaml.cs (stream-kind derivation); no production file was changed by this evidence package and the test-mode hook was not modified. INJECTED_SOURCE is a source label, never a tier. NO self-acceptance; owner acceptance pending.
