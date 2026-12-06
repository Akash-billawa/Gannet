# DP-91-10 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (Release Gannet.Shell.exe built from the UPDATED repository source to a temp -o output directory q91-shipped-rerun4 because user-owned production Gannet.Shell processes held in-place file locks; TEST-MODE-ONLY trigger; REAL locally-served DASH MPD / HLS master playlist stream content; File Info dialog driven through the SHIPPED OpenFileInfoDialog path so the fixed EagerStartHook is exercised; no harness-composed feature logic; selection driven through the shipped PickerService affordance)
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T13:08:01Z
- **artifact**: docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json
- **verdict**: PASS

## Claim
DP-10: real user-initiated selection written to persisted DownloadRow Dash*Id; independent readback confirms the exact ids.

## measured (verbatim from the shipped app's hook report)

### case: dash (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df)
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
- `PICKER_AUDIT_LINES`: 2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker ; 2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "audio-en", "DashTextId": "text-en", "Url": "http://127.0.0.1:32086/dash/manifest.mpd", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker", "2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:07:57.7142021+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"kind\":\"Dash\",\"audio_count\":2,\"subtitle_count\":1,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:07:57.7180952+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"audio_id\":\"audio-en\",\"text_id\":\"text-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

### case: hls (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3)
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
- `PICKER_AUDIT_LINES`: 2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker ; 2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "aud-en", "DashTextId": null, "Url": "http://127.0.0.1:32086/hls/master.m3u8", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker", "2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:08:00.1713651+00:00", "torrent_id": "master.m3u8", "evidence": "{\"kind\":\"Hls\",\"audio_count\":2,\"subtitle_count\":0,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:08:00.1732152+00:00", "torrent_id": "master.m3u8", "evidence": "{\"audio_id\":\"aud-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

## readback
- `source`: Independent harness readback of the shipped app's OWN downloads.json, store-audit.log and observer-journal.db from the disposable profile
- `composition`: shipped

## Reason (honest)
DASH run: selection source=picker, audio=audio-en, text=text-en; row readback DashAudioId=audio-en / DashTextId=text-en; downloads.json readback {DashAudioId:'audio-en', DashTextId:'text-en'}; audit 'picker: selection ... audio=audio-en text=text-en source=picker'; journal picker.variant_selected with the same ids. HLS run: audio=aud-en persisted in DashAudioId (DashTextId null because no in-plan HLS subtitle track exists — AD-91-06 reuse is by design, not fabricated). Selection is user-initiated only; no automatic selection (SELECTION_BEFORE_RECORD=none).

## Trigger disclosure
No DeskPet UI gesture was used. The picker was driven in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-picker-report plus --smoke-picker-kind/--smoke-picker-dash-url/--smoke-picker-hls-url/--smoke-picker-audio-id/--smoke-picker-text-id/--smoke-picker-dash-audio-id), inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/VariantPickerSmoke.cs (new) and src/Gannet.Shell/App.xaml.cs (dispatch). The stream is a REAL locally-served DASH MPD / HLS master playlist (disclosed); the selection is the shipped user-affordance source 'picker'. For this fourth DP-07 recheck the hook observes the static VariantSelectionRequested edge, drives the SHIPPED OpenFileInfoDialog with eagerStart enabled, and reads back the held/deferred row state from the shipped row, downloads.json and store-audit.log with a 10-second post-selection observation window. The fixed EagerStartHook is thereby exercised. the fixed EagerStartHook is exercised. NO self-acceptance; owner acceptance pending.
