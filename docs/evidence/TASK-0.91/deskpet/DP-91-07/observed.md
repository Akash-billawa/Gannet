# DP-91-07 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (Release Gannet.Shell.exe built from the UPDATED repository source to a temp -o output directory q91-shipped-rerun4 because user-owned production Gannet.Shell processes held in-place file locks; TEST-MODE-ONLY trigger; REAL locally-served DASH MPD / HLS master playlist stream content; File Info dialog driven through the SHIPPED OpenFileInfoDialog path so the fixed EagerStartHook is exercised; no harness-composed feature logic; selection driven through the shipped PickerService affordance)
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T13:08:01Z
- **artifact**: docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json
- **verdict**: PASS

## Claim
DP-07 (GOV-83-03/G14, load-bearing) — FOURTH RECHECK AFTER PRODUCTION FIXES: shipped app + real locally-served DASH/HLS stream; clause (a) publisher in the File Info flow; clause (b) confirmed row Paused/held before selection (not Running) and started after the selection/default releases the hold; user selection recorded; real pipeline driven via Dash*Id fields (persisted-row readback + hook audit).

## measured (verbatim from the shipped app's hook report)

### case: dash (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df)
- `PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df
- `TEST_MODE_ENABLED`: True
- `HOST_WIRED`: True
- `SCENARIO_ARG`: dash
- `FILEINFO_PUBLISHER_SOURCE_ANCHOR`: MainWindow.xaml.cs:3878-3894 RunFileInfoResult -> VariantSelectionRequested.Invoke(result.Url,request) BEFORE AddDownloadAsync; :3618-3636 EagerStartHook returns null for .mpd/.m3u8 when picker enabled; :3882-3906 pickerPending -> Deferred=!startNow||pickerPending; DownloadManager.cs:121-123/146 VariantHoldReleaseHook, :4028-4039 ReleaseVariantHoldRow clears IsHeld/IsDeferred + Resume; VariantPickerHost.cs:45/62 release on default/selection
- `FILEINFO_PUBLISHED_REQUEST_COUNT`: 1
- `FILEINFO_PUBLISHED_REQUEST_DETAILS`: published_id=http://127.0.0.1:32086/dash/manifest.mpd;download_id=http://127.0.0.1:32086/dash/manifest.mpd;kind=Dash;eager_blocked=True;reason=file-info-pre-download
- `EAGER_ROW_COUNT_AT_PUBLISH`: 0
- `EAGER_ROW_STATES_AT_PUBLISH`: 
- `EAGER_ROW_SUPPRESSED_AT_PUBLISH`: True
- `WAIT_TICKS`: 1
- `ROW_COUNT`: 1
- `ROW_ID`: manifest.mpd
- `ROW_URL`: http://127.0.0.1:32086/dash/manifest.mpd
- `ROW_STATE_BEFORE_PICKER`: Paused
- `PICKER_REQUESTED`: True
- `REQUEST_COUNT_DELTA`: 1
- `EAGER_START_BLOCKED_FLAG`: True
- `ROW_STATE_AFTER_SHOW`: Paused
- `EAGER_START_SUPPRESSED`: True
- `SELECTION_BEFORE_RECORD`: none
- `SELECTION_SOURCE`: picker
- `SELECTION_AUDIO_ID`: audio-en
- `SELECTION_TEXT_ID`: text-en
- `SELECTION_COUNT`: 1
- `JOURNAL_EMISSION_DELTA`: 2
- `ROW_DASH_AUDIO_ID_READBACK`: audio-en
- `ROW_DASH_TEXT_ID_READBACK`: text-en
- `DOWNLOADS_JSON`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df\downloads.json
- `DOWNLOADS_JSON_EXISTS`: True
- `PERSISTED_AUDIO_ID_FIELD_PRESENT`: True
- `PERSISTED_TEXT_ID_FIELD_PRESENT`: True
- `PERSISTED_HELD_FIELD_PRESENT`: True
- `PERSISTED_DEFERRED_FIELD_PRESENT`: True
- `ROW_IS_HELD_BEFORE`: True
- `ROW_IS_DEFERRED_BEFORE`: False
- `CONFIRMED_ROW_HELD_BEFORE_SELECTION`: True
- `RELEASE_WAIT_TICKS`: 0
- `ROW_STATE_AFTER_RELEASE`: Probing
- `ROW_IS_HELD_AFTER_RELEASE`: False
- `ROW_IS_DEFERRED_AFTER_RELEASE`: False
- `HOLD_RELEASED`: True
- `ROW_STARTED_AFTER_RELEASE`: True
- `HOLD_RELEASE_AUDIT_LINES`: 2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing
- `PICKER_AUDIT_LINES`: 2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker ; 2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing
- `DONE`: 1
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "audio-en", "DashTextId": "text-en", "Url": "http://127.0.0.1:32086/dash/manifest.mpd", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker", "2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:07:57.7142021+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"kind\":\"Dash\",\"audio_count\":2,\"subtitle_count\":1,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:07:57.7180952+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"audio_id\":\"audio-en\",\"text_id\":\"text-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

### case: hls (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3)
- `PROFILE_ROOT`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3
- `TEST_MODE_ENABLED`: True
- `HOST_WIRED`: True
- `SCENARIO_ARG`: hls
- `FILEINFO_PUBLISHER_SOURCE_ANCHOR`: MainWindow.xaml.cs:3878-3894 RunFileInfoResult -> VariantSelectionRequested.Invoke(result.Url,request) BEFORE AddDownloadAsync; :3618-3636 EagerStartHook returns null for .mpd/.m3u8 when picker enabled; :3882-3906 pickerPending -> Deferred=!startNow||pickerPending; DownloadManager.cs:121-123/146 VariantHoldReleaseHook, :4028-4039 ReleaseVariantHoldRow clears IsHeld/IsDeferred + Resume; VariantPickerHost.cs:45/62 release on default/selection
- `FILEINFO_PUBLISHED_REQUEST_COUNT`: 1
- `FILEINFO_PUBLISHED_REQUEST_DETAILS`: published_id=http://127.0.0.1:32086/hls/master.m3u8;download_id=http://127.0.0.1:32086/hls/master.m3u8;kind=Dash;eager_blocked=True;reason=file-info-pre-download
- `EAGER_ROW_COUNT_AT_PUBLISH`: 0
- `EAGER_ROW_STATES_AT_PUBLISH`: 
- `EAGER_ROW_SUPPRESSED_AT_PUBLISH`: True
- `WAIT_TICKS`: 1
- `ROW_COUNT`: 1
- `ROW_ID`: master.m3u8
- `ROW_URL`: http://127.0.0.1:32086/hls/master.m3u8
- `ROW_STATE_BEFORE_PICKER`: Paused
- `PICKER_REQUESTED`: True
- `REQUEST_COUNT_DELTA`: 1
- `EAGER_START_BLOCKED_FLAG`: True
- `ROW_STATE_AFTER_SHOW`: Paused
- `EAGER_START_SUPPRESSED`: True
- `SELECTION_BEFORE_RECORD`: none
- `SELECTION_SOURCE`: picker
- `SELECTION_AUDIO_ID`: aud-en
- `SELECTION_TEXT_ID`: 
- `SELECTION_COUNT`: 1
- `JOURNAL_EMISSION_DELTA`: 2
- `ROW_DASH_AUDIO_ID_READBACK`: aud-en
- `ROW_DASH_TEXT_ID_READBACK`: 
- `DOWNLOADS_JSON`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3\downloads.json
- `DOWNLOADS_JSON_EXISTS`: True
- `PERSISTED_AUDIO_ID_FIELD_PRESENT`: True
- `PERSISTED_TEXT_ID_FIELD_PRESENT`: True
- `PERSISTED_HELD_FIELD_PRESENT`: True
- `PERSISTED_DEFERRED_FIELD_PRESENT`: True
- `ROW_IS_HELD_BEFORE`: True
- `ROW_IS_DEFERRED_BEFORE`: False
- `CONFIRMED_ROW_HELD_BEFORE_SELECTION`: True
- `RELEASE_WAIT_TICKS`: 0
- `ROW_STATE_AFTER_RELEASE`: Probing
- `ROW_IS_HELD_AFTER_RELEASE`: False
- `ROW_IS_DEFERRED_AFTER_RELEASE`: False
- `HOLD_RELEASED`: True
- `ROW_STARTED_AFTER_RELEASE`: True
- `HOLD_RELEASE_AUDIT_LINES`: 2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing
- `PICKER_AUDIT_LINES`: 2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker ; 2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing
- `DONE`: 1
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "aud-en", "DashTextId": null, "Url": "http://127.0.0.1:32086/hls/master.m3u8", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker", "2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:08:00.1713651+00:00", "torrent_id": "master.m3u8", "evidence": "{\"kind\":\"Hls\",\"audio_count\":2,\"subtitle_count\":0,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:08:00.1732152+00:00", "torrent_id": "master.m3u8", "evidence": "{\"audio_id\":\"aud-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

## readback
- `source`: SHIPPED app's OWN picker-report witness + its OWN persisted downloads.json + store-audit.log + journal/observer-journal.db picker.* rows, read back by the harness from the disposable profile
- `composition`: shipped

## Proven subset
- SHIPPED composition root created the real VariantPickerHost (HOST_WIRED=True, TEST_MODE_ENABLED=True).
- CLAUSE (a) PROVEN: the File Info flow PUBLISHES the picker request. Source anchor MainWindow.xaml.cs:3878-3894; runtime FILEINFO_PUBLISHED_REQUEST_COUNT=1 in BOTH runs with published_id/download_id equal to the real stream URL, eager_blocked=True, reason='file-info-pre-download'.
- CLAUSE (b) BEFORE-SELECTION MET: the fixed EagerStartHook suppresses the provisional eager row (EAGER_ROW_COUNT_AT_PUBLISH=0, EAGER_ROW_SUPPRESSED_AT_PUBLISH=True) and the CONFIRMED row is held/paused before selection (ROW_STATE_BEFORE_PICKER=Paused, ROW_IS_HELD_BEFORE=True, ROW_IS_DEFERRED_BEFORE=False, CONFIRMED_ROW_HELD_BEFORE_SELECTION=True, EAGER_START_SUPPRESSED=True) in BOTH runs.
- CLAUSE (b) AFTER-SELECTION MET: HOLD_RELEASED=True with IsHeld=false / IsDeferred=false readback, the shipped audit row 'picker: hold released id=... state=Probing', and the row is started (ROW_STATE_AFTER_RELEASE=Probing, ROW_STARTED_AFTER_RELEASE=True, RELEASE_WAIT_TICKS=0) in BOTH runs.
- Real stream added through the SHIPPED OpenFileInfoDialog -> RunFileInfoResult path and a real DownloadRow observed (ROW_ID=manifest.mpd / master.m3u8, ROW_URL = the real loopback stream URL).
- Real picker request semantics (PICKER_REQUESTED=True, REQUEST_COUNT_DELTA=1, EAGER_START_BLOCKED_FLAG=True, journal picker.shown with eager_start_blocked=true).
- NO automatic selection: SELECTION_BEFORE_RECORD=none for both runs.
- Real user-affordance selection recorded via the shipped PickerService.RecordSelection(source='picker') (SELECTION_SOURCE=picker, SELECTION_COUNT=1, journal picker.variant_selected).
- Selection drove the shipped Dash*Id persistence: row readback audio-en/text-en (DASH) and aud-en (HLS); downloads.json readback confirms the same; store-audit.log 'picker: selection' lines; journal evidence.

## NOT PROVEN (exact blocker)
- `blocker`: None remaining: both DP-07 clauses were measured true in both DASH and HLS runs of this fourth recheck.

## Reason (honest)
Fourth DP-07 recheck: BOTH clauses are genuinely PROVEN from the shipped app's own readback. (a) The File Info flow publishes VariantSelectionRequested (source anchor + runtime count=1 in both runs). (b) Before selection the CONFIRMED row is Paused with IsHeld=true / IsDeferred=false (CONFIRMED_ROW_HELD_BEFORE_SELECTION=True, EAGER_START_SUPPRESSED=True), not Running and not Queued; after the user-affordance selection/default the hold is released and the row is started (ROW_STATE_AFTER_RELEASE=Probing, ROW_STARTED_AFTER_RELEASE=True, audit 'picker: hold released ... state=Probing', persisted Held=false/IsDeferred=false). No automatic selection (SELECTION_BEFORE_RECORD=none); selection persisted to DashAudioId/DashTextId. DP-07 is therefore PASS at REAL-ENGINE tier with composition qualifier 'shipped'. NO self-acceptance; owner acceptance pending.

## Trigger disclosure
No DeskPet UI gesture was used. The picker was driven in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-picker-report plus --smoke-picker-kind/--smoke-picker-dash-url/--smoke-picker-hls-url/--smoke-picker-audio-id/--smoke-picker-text-id/--smoke-picker-dash-audio-id), inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/VariantPickerSmoke.cs (new) and src/Gannet.Shell/App.xaml.cs (dispatch). The stream is a REAL locally-served DASH MPD / HLS master playlist (disclosed); the selection is the shipped user-affordance source 'picker'. For this fourth DP-07 recheck the hook observes the static VariantSelectionRequested edge, drives the SHIPPED OpenFileInfoDialog with eagerStart enabled, and reads back the held/deferred row state from the shipped row, downloads.json and store-audit.log with a 10-second post-selection observation window. The fixed EagerStartHook is thereby exercised. the fixed EagerStartHook is exercised. NO self-acceptance; owner acceptance pending.
