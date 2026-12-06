# DP-92-10 — REAL-ENGINE observed (AD-92-05 RECHECK)

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root of the AD-92-05-fixed source: fresh Release Gannet.sln -c Release -> temp -o q92-shipped-r3; Gannet.Shell.exe SHA 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606 (launcher stub, unchanged), Gannet.Shell.dll SHA 6a973c6bdedeadad18b8fb361779f216e1bd966221a680f6e6bf39ebfe178666 (carries the AD-92-05 Core-engine fix; previous build DLL SHA was d810731da030cfb938a74afcda43ac8d67511df3bd700c79802abcf7e8e84b0e). TEST-MODE-ONLY --test-mode --test-profile launches against NEW disposable profiles only; REAL locally-served DASH MPD / HLS master+media playlists; production profile %LOCALAPPDATA%\Gannet never opened. Composition qualifier 'shipped' describes the build and the intake.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T18:04:07Z
- **artifact**: docs/evidence/TASK-0.92/integration/Q92-engine-proofs.json
- **verdict**: PASS (QUALIFIED)

## Claim
DP-10: .mp3 target actually goes through the EXISTING shipped DashMuxer.ExtractAudio path, no new converter; file readback + journal; honest m4a-bytes-to-.mp3 limitation where ffmpeg is absent.

## Scenarios included (this recheck)
dash_mp3, hls_mp3

## measured (verbatim from measured-r4.json)

### case: dash_mp3 (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\fc55eeaac5b84eee92a185af4a344bff, app_pid 30880)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\fc55eeaac5b84eee92a185af4a344bff
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:1764/dash/manifest.mpd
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
- `hook_report.DOWNLOAD_ID`: 89d9c118d6884c07b5bf5dda47064d02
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
- `hook_report.ROW_ID`: audio-extract-89d9c118d6884c07b5bf5dda47064d02.mp3
- `hook_report.ROW_URL`: http://127.0.0.1:1764/dash/manifest.mpd
- `hook_report.ROW_STATE`: Probing
- `hook_report.ROW_STREAM_TYPE`: dash
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\fc55eeaac5b84eee92a185af4a344bff\downloads\Videos\audio-extract-89d9c118d6884c07b5bf5dda47064d02.mp3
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
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:1764/dash/manifest.mpd", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\fc55eeaac5b84eee92a185af4a344bff\\downloads\\Videos\\audio-extract-89d9c118d6884c07b5bf5dda47064d02.mp3", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\fc55eeaac5b84eee92a185af4a344bff\\journal\\bded182347224eb8871888d853ce1aa0.state.json", "CycleId": "a0299e25329348e792c8319a55396fad", "FileName": "audio-extract-89d9c118d6884c07b5bf5dda47064d02.mp3", "TotalSize": 24613, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T18:03:55.768375Z", "StartedUtc": "2026-11-22T18:03:55.7228277Z", "CompletedUtc": "2026-11-22T18:03:56.2548094Z", "ActiveMilliseconds": 247.3225, "State": 3, "Error": null, "StreamType": "dash", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)
- `file.produced_file.exists`: True
- `file.produced_file.size`: 8552
- `file.produced_file.sha256`: 55a72521dffac5a3f01992986f58da280e78f788bb53df0aec6ad91224d9d1f2
- `file.produced_file.first16_hex`: 49443304000000000023545353450000
- `file.produced_file.is_mp4_container`: False
- `file.produced_file.is_mp3_mpeg_sync`: True
- `file.produced_file.is_mp3_frame_sync`: False
- `file.produced_file_probe.exists`: True
- `file.produced_file_probe.ffmpeg_probe_audio_stream_lines`: ["Stream #0:0: Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 43 kb/s, start 0.025057"]
- `file.produced_file_probe.ffmpeg_probe_duration_lines`: ["Duration: 00:00:01.53, start: 0.025057, bitrate: 44 kb/s"]
- `file.produced_file_probe.ffmpeg_probe_exit_code`: 1
- `file.produced_file_final_size`: 8552

### case: hls_mp3 (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\2fb8ef1d3d534882a6e8489f26c7d146, app_pid 7612)

#### hook_report + readback (verbatim fields)
- `hook_report.HOOK`: AudioExtractSmoke/AutoSmokeAudio
- `hook_report.PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\2fb8ef1d3d534882a6e8489f26c7d146
- `hook_report.TEST_MODE_ENABLED`: True
- `hook_report.INJECTED_SOURCE`: test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path
- `hook_report.URL`: http://127.0.0.1:1764/hls/master.m3u8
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
- `hook_report.DOWNLOAD_ID`: 015fb20c3c0744279c16e6e9db6a740e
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
- `hook_report.ROW_ID`: audio-extract-015fb20c3c0744279c16e6e9db6a740e.mp3
- `hook_report.ROW_URL`: http://127.0.0.1:1764/hls/master.m3u8
- `hook_report.ROW_STATE`: Running
- `hook_report.ROW_STREAM_TYPE`: hls
- `hook_report.ROW_CATEGORY`: Videos
- `hook_report.ROW_DASH_VIDEO_ID`: audio
- `hook_report.ROW_DASH_AUDIO_ID`: 
- `hook_report.ROW_TARGET_PATH`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\2fb8ef1d3d534882a6e8489f26c7d146\downloads\Videos\audio-extract-015fb20c3c0744279c16e6e9db6a740e.mp3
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
- `persisted.persisted_rows`: [{"Url": "http://127.0.0.1:1764/hls/master.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2fb8ef1d3d534882a6e8489f26c7d146\\downloads\\Videos\\audio-extract-015fb20c3c0744279c16e6e9db6a740e.mp3", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2fb8ef1d3d534882a6e8489f26c7d146\\journal\\b0b3fc1c415d49e39be7af8837974ee2.state.json", "CycleId": "32218fe73d9f4ee9b33e7cf3a9f434c5", "FileName": "audio-extract-015fb20c3c0744279c16e6e9db6a740e.mp3", "TotalSize": 41297, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "Music", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T18:04:03.6062129Z", "StartedUtc": "2026-11-22T18:04:03.5839777Z", "CompletedUtc": "2026-11-22T18:04:03.927973Z", "ActiveMilliseconds": 241.5174, "State": 3, "Error": null, "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "audio", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]
- `persisted.persisted_row_label`: Completed

#### produced file readback (verbatim)
- `file.produced_file.exists`: True
- `file.produced_file.size`: 12998
- `file.produced_file.sha256`: 65148b5f61beb8e93dc139798bb573a0419dc54195f2daf4f5ba05ea39fe445a
- `file.produced_file.first16_hex`: 49443304000000000023545353450000
- `file.produced_file.is_mp4_container`: False
- `file.produced_file.is_mp3_mpeg_sync`: True
- `file.produced_file.is_mp3_frame_sync`: False
- `file.produced_file_probe.exists`: True
- `file.produced_file_probe.ffmpeg_probe_audio_stream_lines`: ["Stream #0:0: Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 40 kb/s, start 0.025057"]
- `file.produced_file_probe.ffmpeg_probe_duration_lines`: ["Duration: 00:00:02.53, start: 0.025057, bitrate: 41 kb/s"]
- `file.produced_file_probe.ffmpeg_probe_exit_code`: 1
- `file.produced_file_final_size`: 12998

## Proven subset
- DASH .mp3: row State=3 Completed, 8,552 bytes, first16 '49443304000000000023545353450000' (ID3v2 -> real MP3, NOT ftyp M4A), SHA-256 55a72521dffac5a3f01992986f58da280e78f788bb53df0aec6ad91224d9d1f2, ffmpeg probe 'Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 43 kb/s', Duration 00:00:01.53.
- HLS .mp3: row State=3 Completed, 12,998 bytes, ID3 header, SHA-256 65148b5f61beb8e93dc139798bb573a0419dc54195f2daf4f5ba05ea39fe445a, ffmpeg probe 'Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 40 kb/s', Duration 00:00:02.53; NO ffmpeg exit -22.
- Both runs: FFMPEG_AVAILABLE=True, FORMAT_AVAILABLE=True, ROW_STREAM_TYPE='dash'/'hls', DashVideoId='audio', TARGET_EXTENSION_READBACK='.mp3', TARGET_EXTENSION_MATCHES=True, INVOCATION_COUNT_DELTA=1, SELECTION_COUNT_DELTA=1, LAST_REQUEST_SOURCE='smoke-audio-hook', audio.extraction_invoked=1 and audio.format_selected=1 (attribution intact), no auto-extraction.
- No new converter: OWNER AD-92-05 FIX (minimal, SHIPPED path, no new muxer/probe/API/flag): src/Gannet.Core/Engine/DashDownloader.cs:100-107 -- the audio-only temp target now carries the FINAL target extension ('output.mp3' when the target ends .mp3, else 'output.m4a'), so the UNCHANGED shipped call at :152-154 hands DashMuxer.ExtractAudio an .mp3 output path and its existing libmp3lame branch (DashMuxer.cs:162,178-184) is selected; the final move at :154 is unchanged. src/Gannet.Core/Engine/HlsDownloader.cs:179-188 -- the converter now writes a real '.mp3' temp (audio_converted.mp3 in the work directory) via the SHIPPED DashMuxer.ExtractAudio and then File.Move's it to the standard '<target>.part' temp consumed by the unchanged final move at :228. (Adjudication suggested editing :150; the owner used the converter call site for the same outcome; disclosed in spec-freeze.txt/ledger.)

## Qualification / non-blocking gap
- `journal_gap`: NON-BLOCKING OBSERVABILITY GAP (disclosed): audio.conversion_completed count = 0 in BOTH fresh profiles. That journal kind is emitted only by AudioExtractService.RecordConversionCompleted (src/Gannet.Core/AudioExtract/AudioExtractService.cs:133-145), which the SHIPPED download path does not call; the AD-92-05 fix did not add a journal call. Therefore a literal runtime journal row carrying 'new_converter=false' does not exist. 'No new converter' is established instead by (a) byte-level proof of real MP3 output, (b) the unchanged shipped conversion call sites DashDownloader.cs:152-154 / HlsDownloader.cs:179-188 -> DashMuxer.ExtractAudio, (c) the fix touching only temp filenames, and (d) no production file changed by this evidence package. This is a QUALIFICATION on the journal sub-clause, NOT a fabrication of a row.
- The literal runtime journal row 'audio.conversion_completed' with new_converter=false is absent (count=0 in both profiles) — NON-BLOCKING OBSERVABILITY GAP (disclosed): audio.conversion_completed count = 0 in BOTH fresh profiles. That journal kind is emitted only by AudioExtractService.RecordConversionCompleted (src/Gannet.Core/AudioExtract/AudioExtractService.cs:133-145), which the SHIPPED download path does not call; the AD-92-05 fix did not add a journal call. Therefore a literal runtime journal row carrying 'new_converter=false' does not exist. 'No new converter' is established instead by (a) byte-level proof of real MP3 output, (b) the unchanged shipped conversion call sites DashDownloader.cs:152-154 / HlsDownloader.cs:179-188 -> DashMuxer.ExtractAudio, (c) the fix touching only temp filenames, and (d) no production file changed by this evidence package. This is a QUALIFICATION on the journal sub-clause, NOT a fabrication of a row.

## Reason (honest)
PASS (QUALIFIED) at REAL-ENGINE tier with composition qualifier 'shipped'. The AD-92-05 fix makes the UNCHANGED shipped DashMuxer.ExtractAudio/libmp3lame path actually produce real MP3 bytes for both DASH and HLS .mp3 targets; both rows are Completed, FFMPEG_AVAILABLE=True, format attribution and no-auto-extraction are intact, and no new converter/probe/API/flag was introduced. QUALIFIED solely because the shipped download path still emits no runtime audio.conversion_completed journal row, so 'new_converter=false' is evidenced by source anchors + byte-level MP3 proof rather than that journal row. NO self-acceptance; owner acceptance pending.

## Trigger disclosure
No DeskPet UI gesture was used. The shipped TEST-MODE-ONLY --smoke-audio-report/--smoke-audio-url/--smoke-audio-format/--smoke-audio-kind switches drove the shipped composition root; inert unless --test-mode AND a validated disposable --test-profile are present. Production fixes for this recheck were made ONLY by the owner (DashDownloader.cs:100-107, HlsDownloader.cs:179-188, spec v1.2); no production file was changed by this evidence package and the test-mode hook was not modified. INJECTED_SOURCE is a source label, never a tier. NO self-acceptance; owner acceptance pending.
