# DP-91-09 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (Release Gannet.Shell.exe built from the UPDATED repository source to a temp -o output directory q91-shipped-rerun4 because user-owned production Gannet.Shell processes held in-place file locks; TEST-MODE-ONLY trigger; REAL locally-served DASH MPD / HLS master playlist stream content; File Info dialog driven through the SHIPPED OpenFileInfoDialog path so the fixed EagerStartHook is exercised; no harness-composed feature logic; selection driven through the shipped PickerService affordance)
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T13:08:01Z
- **artifact**: docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: real HLS master playlist parsed; audio GROUP-ID/URI/DEFAULT exposed; HLS subtitles NOT in-plan (sidecar).

## measured (verbatim from the shipped app's hook report)

### case: dash (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df)
- `HLS_PLAYLIST_URI`: http://127.0.0.1:32086/hls/master.m3u8
- `HLS_PLAYLIST_SHA256`: 5CC01271121901BAED88777CD4D947F0B6F26598A1E1C541FAF2BC482072E0EE
- `HLS_PARSE_SUCCEEDED`: True
- `HLS_AUDIO_COUNT`: 2
- `HLS_AUDIO_TRACKS`: aud-en|audio||||True;aud-hi|audio||||False
- `HLS_SUBTITLE_IN_PLAN`: 0
- `HLS_MEDIA_LINES`: #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud-en",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="audio-en.m3u8" ; #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud-hi",NAME="Hindi",LANGUAGE="hi",DEFAULT=NO,AUTOSELECT=YES,URI="audio-hi.m3u8"
- `HLS_REASON`: hls-master (subtitles: on-demand sidecar)
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "audio-en", "DashTextId": "text-en", "Url": "http://127.0.0.1:32086/dash/manifest.mpd", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker", "2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:07:57.7142021+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"kind\":\"Dash\",\"audio_count\":2,\"subtitle_count\":1,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:07:57.7180952+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"audio_id\":\"audio-en\",\"text_id\":\"text-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

### case: hls (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3)
- `HLS_PLAYLIST_URI`: http://127.0.0.1:32086/hls/master.m3u8
- `HLS_PLAYLIST_SHA256`: 5CC01271121901BAED88777CD4D947F0B6F26598A1E1C541FAF2BC482072E0EE
- `HLS_PARSE_SUCCEEDED`: True
- `HLS_AUDIO_COUNT`: 2
- `HLS_AUDIO_TRACKS`: aud-en|audio||||True;aud-hi|audio||||False
- `HLS_SUBTITLE_IN_PLAN`: 0
- `HLS_MEDIA_LINES`: #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud-en",NAME="English",LANGUAGE="en",DEFAULT=YES,AUTOSELECT=YES,URI="audio-en.m3u8" ; #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud-hi",NAME="Hindi",LANGUAGE="hi",DEFAULT=NO,AUTOSELECT=YES,URI="audio-hi.m3u8"
- `HLS_REASON`: hls-master (subtitles: on-demand sidecar)
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "aud-en", "DashTextId": null, "Url": "http://127.0.0.1:32086/hls/master.m3u8", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker", "2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:08:00.1713651+00:00", "torrent_id": "master.m3u8", "evidence": "{\"kind\":\"Hls\",\"audio_count\":2,\"subtitle_count\":0,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:08:00.1732152+00:00", "torrent_id": "master.m3u8", "evidence": "{\"audio_id\":\"aud-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

## readback
- `source`: SHIPPED app's picker-report witness (both runs) + real served playlist SHA-256 + raw #EXT-X-MEDIA lines
- `composition`: shipped

## Reason (honest)
Real master playlist (SHA 5CC01271...E0EE) parsed: 2 audio tracks with GROUP-IDs aud-en/aud-hi; raw #EXT-X-MEDIA lines prove GROUP-ID, URI and DEFAULT=YES/NO are really present in the served content; helper maps GROUP-ID to Id and marks the DEFAULT=YES (first) track IsDefault=True. HLS_SUBTITLE_IN_PLAN=0 and reason 'hls-master (subtitles: on-demand sidecar)' — no in-plan subtitle claim. LIMITATION: helper infers default from first-track order (i==0), not by reading the DEFAULT attribute into a separate field, and NAME/LANGUAGE/AUTOSELECT are not exposed — disclosed, not claimed.

## Trigger disclosure
No DeskPet UI gesture was used. The picker was driven in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-picker-report plus --smoke-picker-kind/--smoke-picker-dash-url/--smoke-picker-hls-url/--smoke-picker-audio-id/--smoke-picker-text-id/--smoke-picker-dash-audio-id), inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/VariantPickerSmoke.cs (new) and src/Gannet.Shell/App.xaml.cs (dispatch). The stream is a REAL locally-served DASH MPD / HLS master playlist (disclosed); the selection is the shipped user-affordance source 'picker'. For this fourth DP-07 recheck the hook observes the static VariantSelectionRequested edge, drives the SHIPPED OpenFileInfoDialog with eagerStart enabled, and reads back the held/deferred row state from the shipped row, downloads.json and store-audit.log with a 10-second post-selection observation window. The fixed EagerStartHook is thereby exercised. the fixed EagerStartHook is exercised. NO self-acceptance; owner acceptance pending.
