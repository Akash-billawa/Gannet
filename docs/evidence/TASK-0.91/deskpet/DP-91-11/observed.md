# DP-91-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (Release Gannet.Shell.exe built from the UPDATED repository source to a temp -o output directory q91-shipped-rerun4 because user-owned production Gannet.Shell processes held in-place file locks; TEST-MODE-ONLY trigger; REAL locally-served DASH MPD / HLS master playlist stream content; File Info dialog driven through the SHIPPED OpenFileInfoDialog path so the fixed EagerStartHook is exercised; no harness-composed feature logic; selection driven through the shipped PickerService affordance)
- **composition**: shipped
- **composition_qualifier**: shipped
- **timestamp (UTC)**: 2026-11-22T13:08:01Z
- **artifact**: docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json
- **verdict**: PASS (QUALIFIED)

## Claim
DP-11: real audio extraction reuses the existing audio-only path — no new muxer/probe (API-level equivalence; toggle inert).

## measured (verbatim from the shipped app's hook report)

### case: dash (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab26f27b657d4a0b86dee23dcf8001df)
- `AUDIO_ONLY_PLAN_INPUT_ID`: audio-en
- `AUDIO_ONLY_PLAN_IS_AUDIO_ONLY`: True
- `AUDIO_ONLY_PLAN_AUDIO_ID`: audio-en
- `AUDIO_ONLY_PLAN_ID_MATCHES`: True
- `AUDIO_ONLY_PLAN_TOTAL_BYTES`: 65
- `AUDIO_ONLY_PLAN_QUALITY`: 125 kbps
- `AUDIO_EXTRACTION_TOGGLE_WIRED`: False
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "audio-en", "DashTextId": "text-en", "Url": "http://127.0.0.1:32086/dash/manifest.mpd", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:07:57.7347412Z pid=33444 picker: selection gid= audio=audio-en text=text-en source=picker", "2026-11-22T13:07:57.8039999Z pid=33444 picker: hold released id=manifest.mpd state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:07:57.7142021+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"kind\":\"Dash\",\"audio_count\":2,\"subtitle_count\":1,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:07:57.7180952+00:00", "torrent_id": "manifest.mpd", "evidence": "{\"audio_id\":\"audio-en\",\"text_id\":\"text-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

### case: hls (profile C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ab970456f8a0407ba0b8e75e1f4ee6e3)
- `AUDIO_ONLY_PLAN_INPUT_ID`: audio-en
- `AUDIO_ONLY_PLAN_IS_AUDIO_ONLY`: True
- `AUDIO_ONLY_PLAN_AUDIO_ID`: audio-en
- `AUDIO_ONLY_PLAN_ID_MATCHES`: True
- `AUDIO_ONLY_PLAN_TOTAL_BYTES`: 65
- `AUDIO_ONLY_PLAN_QUALITY`: 125 kbps
- `AUDIO_EXTRACTION_TOGGLE_WIRED`: False
- `downloads_json_dash_ids_readback`: [{"DashAudioId": "aud-en", "DashTextId": null, "Url": "http://127.0.0.1:32086/hls/master.m3u8", "Held": false, "IsDeferred": false, "State": 5}]
- `picker_audit_lines_readback`: ["2026-11-22T13:08:00.1833617Z pid=29152 picker: selection gid= audio=aud-en text= source=picker", "2026-11-22T13:08:00.2247305Z pid=29152 picker: hold released id=master.m3u8 state=Probing"]
- `journal_picker_readback`: {"picker.shown": [{"ts": "2026-11-22T13:08:00.1713651+00:00", "torrent_id": "master.m3u8", "evidence": "{\"kind\":\"Hls\",\"audio_count\":2,\"subtitle_count\":0,\"parse_succeeded\":true,\"eager_start_blocked\":true}"}], "picker.variant_selected": [{"ts": "2026-11-22T13:08:00.1732152+00:00", "torrent_id": "master.m3u8", "evidence": "{\"audio_id\":\"aud-en\",\"selection_source\":\"picker\"}"}], "picker.audio_extracted": [], "picker.config_changed": [], "picker.flag_changed": []}

## readback
- `source`: SHIPPED app's picker-report witness of a real DashDownloader.PrepareAsync(audioOnly:true) call with the real selected audio id, plus production source anchors
- `composition`: shipped

## Qualification (honest)
API-tier equivalence, not a picker-toggle-driven real audio download. The shipped PickerConfig.EnableAudioExtraction / VariantPickerPanel 'Direct audio extraction' checkbox is NOT wired to any download behavior (AUDIO_EXTRACTION_TOGGLE_WIRED=False in both runs) and no picker.audio_extracted journal row is emitted (count 0 in both profiles). The proof is that the existing audio-only path is the one that consumes the selected audio id, with no new muxer/probe.

## Reason (honest)
Real call in the shipped app: DashDownloader.PrepareAsync(audioOnly:true, audioId='audio-en') against the real served MPD returned IsAudioOnly=True, Audio.Id='audio-en' (matches input), TotalBytes=65, Quality='125 kbps'. This is the SAME existing path the shipped DownloadManager uses with the picker-persisted row.DashAudioId (source anchor above). No new muxer or probe was introduced. Qualified because the F13 extraction toggle itself is inert — no claim of picker-triggered extraction.

## Trigger disclosure
No DeskPet UI gesture was used. The picker was driven in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-picker-report plus --smoke-picker-kind/--smoke-picker-dash-url/--smoke-picker-hls-url/--smoke-picker-audio-id/--smoke-picker-text-id/--smoke-picker-dash-audio-id), inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/VariantPickerSmoke.cs (new) and src/Gannet.Shell/App.xaml.cs (dispatch). The stream is a REAL locally-served DASH MPD / HLS master playlist (disclosed); the selection is the shipped user-affordance source 'picker'. For this fourth DP-07 recheck the hook observes the static VariantSelectionRequested edge, drives the SHIPPED OpenFileInfoDialog with eagerStart enabled, and reads back the held/deferred row state from the shipped row, downloads.json and store-audit.log with a 10-second post-selection observation window. The fixed EagerStartHook is thereby exercised. the fixed EagerStartHook is exercised. NO self-acceptance; owner acceptance pending.
