# DP-92-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root: fresh Release build of the current repository source (Gannet.sln -c Release -> temp -o q92-shipped-r1, exe SHA 8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606) because a user-owned Gannet.Shell process was running; TEST-MODE-ONLY --test-mode --test-profile launched against disposable profiles only; REAL locally-served DASH MPD / HLS master+media playlists; REAL AAC-in-fMP4 media bytes from the shipped bundled ffmpeg; production profile %LOCALAPPDATA%\Gannet never opened. No process not started by this harness was stopped. Composition qualifier 'shipped' describes the BUILD and the INTAKE, not a claim that each DP passed.
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T17:35:09Z
- **artifact**: docs/evidence/TASK-0.92/integration/Q92-engine-proofs.json
- **verdict**: PASS

## Claim
DP-11: DRM-protected stream cannot be extracted -- shipped --smoke-dash-drm / --smoke-hls-drm path with a locally-served DRM-tagged manifest labelled INJECTED_SOURCE (a source, never a tier): real Error state, never a partial file, no bypass (AD-92-04).

## Scenarios included
dash_drm, hls_drm

## measured (verbatim from measured-r2.json)

### case: dash_drm (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6acbb26dcfe54d47b312a665dad13b38, app_pid 33332)

#### shipped DRM/control report (verbatim fields)
- `report.report.ITEMS`: 2
- `report.report.ROWS`: 2
- `report.report.STATES`: 3|5
- `report.report.NAMES`: dash-sample.mp4|dash-drm.mpd
- `report.report.TARGETS`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6acbb26dcfe54d47b312a665dad13b38\downloads\Videos\dash-sample.mp4|C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6acbb26dcfe54d47b312a665dad13b38\downloads\Videos\dash-drm.mpd
- `report.report.FILE_BYTES`: 24351|0
- `report.report.ROW_BYTES`: 49226|0
- `report.report.CATEGORIES`: Videos|Videos
- `report.report.REFERRERS`: |
- `report.report.STREAMTYPES`: dash|dash
- `report.report.DASH_VIDEO_IDS`: v720|v720
- `report.report.DASH_AUDIO_IDS`: audio-en|audio-en
- `report.report.DASH_TEXT_IDS`: |
- `report.report.STORE_DASH_VIDEO_IDS`: v720|v720
- `report.report.STORE_DASH_AUDIO_IDS`: audio-en|audio-en
- `report.report.STORE_DASH_TEXT_IDS`: |
- `report.report.STORE_COUNT`: 2
- `report.report.ERRORS`: |DRM-protected stream (not supported)
- `report.injected_source`: LOCALLY-SERVED DRM-TAGGED MANIFEST injected via the shipped --smoke-dash-drm switch. INJECTED_SOURCE is a source label, never a tier.
- `report.drm_url`: http://127.0.0.1:47171/dash-drm/manifest.mpd
- `report.persisted_rows`: [{"Url": "http://127.0.0.1:47171/dash/manifest.mpd", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6acbb26dcfe54d47b312a665dad13b38\\downloads\\Videos\\dash-sample.mp4", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6acbb26dcfe54d47b312a665dad13b38\\journal\\85d2ab0580284e83922344e7266f3691.state.json", "CycleId": "558f0aa6592d4629a84ad953b4bca52b", "FileName": "dash-sample.mp4", "TotalSize": 49226, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "[Video + Audio] Video stream from browser", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:34:55.7405099Z", "StartedUtc": "2026-11-22T17:34:55.7092982Z", "CompletedUtc": "2026-11-22T17:34:56.4081718Z", "ActiveMilliseconds": 364.9655, "State": 3, "Error": null, "StreamType": "dash", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "v720", "DashAudioId": "audio-en", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}, {"Url": "http://127.0.0.1:47171/dash-drm/manifest.mpd", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6acbb26dcfe54d47b312a665dad13b38\\downloads\\Videos\\dash-drm.mpd", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\6acbb26dcfe54d47b312a665dad13b38\\journal\\0ac0bb87641c4302af51f2c246ce506a.state.json", "CycleId": "ab580d45105d44e28587974e049f6a59", "FileName": "dash-drm.mpd", "TotalSize": 0, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "[Video + Audio] Video stream from browser", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:34:55.87635Z", "StartedUtc": "2026-11-22T17:34:55.8505773Z", "CompletedUtc": null, "ActiveMilliseconds": 23.6163, "State": 5, "Error": "DRM-protected stream (not supported)", "StreamType": "dash", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "v720", "DashAudioId": "audio-en", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]

### case: hls_drm (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d2ec003570524668b68a7415b2af0399, app_pid 49536)

#### shipped DRM/control report (verbatim fields)
- `report.report.ITEMS`: 2
- `report.report.ROWS`: 2
- `report.report.STATES`: 5|5
- `report.report.NAMES`: hls-sample.mp4|hls-drm.m3u8
- `report.report.TARGETS`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d2ec003570524668b68a7415b2af0399\downloads\Videos\hls-sample.mp4|C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\d2ec003570524668b68a7415b2af0399\downloads\Videos\hls-drm.m3u8
- `report.report.FILE_BYTES`: 0|0
- `report.report.ROW_BYTES`: 81861|0
- `report.report.CATEGORIES`: Videos|Videos
- `report.report.REFERRERS`: |
- `report.report.STREAMTYPES`: hls|hls
- `report.report.STORE_STREAMTYPES`: hls|hls
- `report.report.STORE_COUNT`: 2
- `report.report.ERRORS`: create video reader failed|DRM-protected stream (not supported)
- `report.injected_source`: LOCALLY-SERVED DRM-TAGGED MANIFEST injected via the shipped --smoke-hls-drm switch. INJECTED_SOURCE is a source label, never a tier.
- `report.drm_url`: http://127.0.0.1:47171/hls-drm/master.m3u8
- `report.persisted_rows`: [{"Url": "http://127.0.0.1:47171/hls/master.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d2ec003570524668b68a7415b2af0399\\downloads\\Videos\\hls-sample.mp4", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d2ec003570524668b68a7415b2af0399\\journal\\b5f748c953b44c4faf19480fde56a1be.state.json", "CycleId": "9808a394a3dd4ceca98e7eb35289592e", "FileName": "hls-sample.mp4", "TotalSize": 81861, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "[Video + Audio] Video stream from browser", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:35:00.7075451Z", "StartedUtc": "2026-11-22T17:35:00.6789299Z", "CompletedUtc": null, "ActiveMilliseconds": 522.991, "State": 5, "Error": "create video reader failed", "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}, {"Url": "http://127.0.0.1:47171/hls-drm/master.m3u8", "TargetPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d2ec003570524668b68a7415b2af0399\\downloads\\Videos\\hls-drm.m3u8", "JournalPath": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d2ec003570524668b68a7415b2af0399\\journal\\84507af06da7405c94657081600a2577.state.json", "CycleId": "2d32c4763aa84429af63c233b706510e", "FileName": "hls-drm.m3u8", "TotalSize": 0, "Connections": 8, "Category": "Videos", "Queue": "General", "SourceProject": "", "AllowOverwrite": false, "Description": "[Video + Audio] Video stream from browser", "ProxyProfile": "", "AuthUser": "", "AuthPass": "", "Referrer": "", "ParentUrl": "", "SourceUrl": "", "BrowserCookies": null, "UserAgent": "", "LastAttemptUtc": "2026-11-22T17:35:00.8168364Z", "StartedUtc": "2026-11-22T17:35:00.7918842Z", "CompletedUtc": null, "ActiveMilliseconds": 22.9149, "State": 5, "Error": "DRM-protected stream (not supported)", "StreamType": "hls", "TorrentPayloadIndex": null, "TorrentFileSelection": null, "TorrentRecoveryIntent": "RecoveryRequired", "PayloadCompleteAtUtc": null, "TorrentTrackers": null, "SeedingActive": false, "SeedingStopped": false, "PriorSessionUploadedBytes": 0, "PayloadCompletionNotifiedAtUtc": null, "IsPrivateTorrent": false, "TorrentInfoHash": "", "TorrentRemoveUnselectedFiles": false, "SeedExistingFiles": false, "TorrentAllFiles": null, "TorrentRootFolder": "", "Aria2Gid": "", "TorrentOverrides": null, "TorrentSelectedFiles": null, "DashVideoId": "", "DashAudioId": "", "DashTextId": "", "Held": false, "ManualPause": false, "IsDeferred": false, "ConnectionsUseGlobal": false, "SpeedLimitKbPerSec": null, "ShutdownOnComplete": false, "ShowCompletionDialog": null, "TorrentJobOptionsSnapshot": null}]

## Proven subset
- DASH: locally-served DRM-tagged MPD (SHA 2185c1d185a436c3406e8ca22029e303c0fd84194c59760f4166d750df0903bb; ContentProtection + cenc:pssh), injected via the shipped --smoke-dash-drm switch, produced row 'dash-drm.mpd' State=5 Error 'DRM-protected stream (not supported)', FILE_BYTES=0, ROW_BYTES=0.
- HLS: locally-served DRM-tagged media playlist (SHA 72d8c6bb90937577bc75cb017d31f82ddb892b2cff17d62dfd7e128bfae999d0; EXT-X-KEY METHOD=SAMPLE-AES, KEYFORMAT=com.apple.streamingkeydelivery), injected via the shipped --smoke-hls-drm switch, produced row 'hls-drm.m3u8' State=5 Error 'DRM-protected stream (not supported)', FILE_BYTES=0, ROW_BYTES=0.
- Never-partial: both DRM rows have FILE_BYTES=0; no bypass was attempted or claimed. The shipped refusal originates in DashManifest.cs:341 / HlsPlaylist.cs:192-202 via the shipped downloader exception, not in harness code.

## NOT PROVEN (exact blocker)
- `blocker`: None for DP-11. The INJECTED_SOURCE is the locally-served DRM manifest supplied to the shipped --smoke-*-drm switch, disclosed verbatim with SHA-256; INJECTED is a source label, never a tier. Note: the non-DRM control row in the HLS run also ended in Error ('create video reader failed') because the harness served fMP4 bytes under a .ts URL; that is a harness-content artifact of the control row and is irrelevant to the DRM row.

## Reason (honest)
PASS at REAL-ENGINE tier with composition qualifier 'shipped' and source label INJECTED_SOURCE. Both shipped DRM smoke paths produced a real Error state with zero-byte files exactly where the injected DRM-tagged content was consumed. NO self-acceptance; owner acceptance pending.

## Trigger disclosure
No DeskPet UI gesture was used. The shipped TEST-MODE-ONLY CLI switches (--smoke-audio-report/--smoke-audio-url/--smoke-audio-format/--smoke-audio-kind; --smoke-dash-report/--smoke-dash-url/--smoke-dash-video/--smoke-dash-audio/--smoke-dash-drm; --smoke-hls-report/--smoke-hls-url/--smoke-hls-drm) drove the shipped composition root. Inert unless --test-mode AND a validated disposable --test-profile are present. Production files touched BY THIS EVIDENCE PACKAGE: NONE. INJECTED_SOURCE labels a source, never a tier. NO self-acceptance; owner acceptance pending.
