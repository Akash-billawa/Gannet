# DP-91-08 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (Release Gannet.Shell.exe built from the UPDATED repository source to a temp -o output directory q91-shipped-rerun4 because user-owned production Gannet.Shell processes held in-place file locks; TEST-MODE-ONLY trigger; REAL locally-served DASH MPD / HLS master playlist stream content; File Info dialog driven through the SHIPPED OpenFileInfoDialog path so the fixed EagerStartHook is exercised; no harness-composed feature logic; selection driven through the shipped PickerService affordance)
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T13:08:01Z
- **artifact**: docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json
- **verdict**: PASS

## Claim
DP-08: real DASH manifest parsed by the SHIPPED read-only helper; audio/text tracks exposed with the fields actually present (AD-91-01).

## measured (verbatim from the shipped app's hook report)

### case: dash (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df)
- `DASH_MANIFEST_URI`: http://127.0.0.1:32086/dash/manifest.mpd
- `DASH_MANIFEST_SHA256`: CF8D0F74AE4388716CDCB1B904B154FDC17B9E0C69BBC6477DE36ED7E92698EC
- `DASH_PARSE_SUCCEEDED`: True
- `DASH_AUDIO_COUNT`: 2
- `DASH_TEXT_COUNT`: 1
- `DASH_AUDIO_TRACKS`: audio-en|audio|||125 kbps|True;audio-hi|audio|||62 kbps|False
- `DASH_TEXT_TRACKS`: text-en|subtitle|en|English|0 kbps|False
- `DASH_REASON`: dash-manifest
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "audio-en", "DashTextId": "text-en", "Url": "http://127.0.0.1:32086/dash/manifest.mpd", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker", "2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:07:57.7142021+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"kind\":\"Dash\",\"audio_count\":2,\"subtitle_count\":1,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:07:57.7180952+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"audio_id\":\"audio-en\",\"text_id\":\"text-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

### case: hls (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3)
- `DASH_MANIFEST_URI`: http://127.0.0.1:32086/dash/manifest.mpd
- `DASH_MANIFEST_SHA256`: CF8D0F74AE4388716CDCB1B904B154FDC17B9E0C69BBC6477DE36ED7E92698EC
- `DASH_PARSE_SUCCEEDED`: True
- `DASH_AUDIO_COUNT`: 2
- `DASH_TEXT_COUNT`: 1
- `DASH_AUDIO_TRACKS`: audio-en|audio|||125 kbps|True;audio-hi|audio|||62 kbps|False
- `DASH_TEXT_TRACKS`: text-en|subtitle|en|English|0 kbps|False
- `DASH_REASON`: dash-manifest
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "aud-en", "DashTextId": null, "Url": "http://127.0.0.1:32086/hls/master.m3u8", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker", "2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:08:00.1713651+00:00", "torrent_id": "master.m3u8", "evidence": "{\"kind\":\"Hls\",\"audio_count\":2,\"subtitle_count\":0,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:08:00.1732152+00:00", "torrent_id": "master.m3u8", "evidence": "{\"audio_id\":\"aud-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

## readback
- `source`: SHIPPED app's picker-report witness (both runs) + real served MPD SHA-256
- `composition`: shipped

## Reason (honest)
Real MPD (served over loopback, SHA CF8D0F74...98EC) parsed successfully: 2 audio tracks (audio-en 125 kbps IsDefault=True, audio-hi 62 kbps IsDefault=False) and 1 text track (text-en, language=en, label=English). DASH audio language/label are empty by design and are not claimed. Field-for-field match with the shipped parser's actual model.

## Trigger disclosure
No DeskPet UI gesture was used. The picker was driven in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-picker-report plus --smoke-picker-kind/--smoke-picker-dash-url/--smoke-picker-hls-url/--smoke-picker-audio-id/--smoke-picker-text-id/--smoke-picker-dash-audio-id), inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/VariantPickerSmoke.cs (new) and src/Gannet.Shell/App.xaml.cs (dispatch). The stream is a REAL locally-served DASH MPD / HLS master playlist (disclosed); the selection is the shipped user-affordance source 'picker'. For this fourth DP-07 recheck the hook observes the static VariantSelectionRequested edge, drives the SHIPPED OpenFileInfoDialog with eagerStart enabled, and reads back the held/deferred row state from the shipped row, downloads.json and store-audit.log with a 10-second post-selection observation window. The fixed EagerStartHook is thereby exercised. the fixed EagerStartHook is exercised. NO self-acceptance; owner acceptance pending.
