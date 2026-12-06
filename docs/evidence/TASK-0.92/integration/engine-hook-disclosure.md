# TASK 0.92 — REAL-ENGINE trigger / harness disclosure (AD-92-05 DP-10 recheck)

No self-acceptance. These are measured evidence artifacts only; owner acceptance is pending.

## Outcome

CR-92-05 was raised on the DP-10 finding; Qwen APPROVED Option 1 → **AD-92-05** (minimal fix to the SHIPPED path, no new muxer/probe/API/flag; 0.92 remains UI-only). The owner applied the fix and a **fresh Release build** was re-run for the two `.mp3` scenarios only. DP-10 is now **PASS (QUALIFIED)**; all other verdicts are unchanged.

| DP | Verdict | Source |
|---|---|---|
| DP-07 (load-bearing) | **PASS** | unchanged (post-stream-kind-fix run) |
| DP-08 | **PASS** | unchanged |
| DP-09 | **PASS** | unchanged |
| DP-10 | **PASS (QUALIFIED)** | this AD-92-05 recheck |
| DP-11 (DRM) | **PASS** | unchanged, not re-run |
| **Overall** | **PASS** | 4 unqualified + 1 qualified pass, 0 NOT PROVEN |

The QUALIFICATION is non-blocking and disclosed: the shipped download path still emits no runtime `audio.conversion_completed` journal row (count = 0 in both profiles), so the literal `new_converter=false` journal sub-clause is evidenced by source anchors and byte-level MP3 proof instead of a journal row. No row was invented.

## Production files touched

- **By the owner, AD-92-05:**
  - `src/Gannet.Core/Engine/DashDownloader.cs:100-107` — the audio-only temp target now carries the FINAL target extension (`output.mp3` when the target ends `.mp3`, else `output.m4a`). The existing shipped `:152-154` `DashMuxer.ExtractAudio` call and final move are unchanged, so the shipped libmp3lame branch (`DashMuxer.cs:162,178-184`) is now selected.
  - `src/Gannet.Core/Engine/HlsDownloader.cs:179-188` — the converter writes a real `.mp3` temp (`audio_converted.mp3` in the work directory) via the SHIPPED `DashMuxer.ExtractAudio`, then `File.Move`s it to the standard `<target>.part` temp consumed by the unchanged final move at `:228`. (Adjudication suggested editing `:150`; the owner used the converter call site for the same outcome — disclosed in `spec-freeze.txt`/ledger.)
  - Spec re-frozen **v1.2**, SHA `0FD06B2284E306CC176863B60E6B7FFAA1F674647C5418F537772B41F2E56843` (B3/B9, §2.3, §2.5, R-92-18 corrected).
  - Earlier recheck fix (still in force): `src/Gannet.Shell/MainWindow.xaml.cs:4887-4904` — stream kind derived from the request URL.
- **By this evidence package: NONE.** No source file was edited, added or deleted. The TEST-MODE-ONLY `AudioExtractSmoke.cs` / `App.xaml.cs` switches were used **unchanged**; read-only `git status` confirmed no `src/` edits by this package. All writes are inside `docs/evidence/TASK-0.92/`.

## AD-92-05 recheck build

- `C:\Users\Akash\AppData\Local\Temp\opencode\q92-shipped-r3\` via `dotnet build C:\REA\Gannet\Gannet.sln -c Release -o <dir>` — **0 errors** (warnings are pre-existing nullable/file-lock retries; no process not started by this harness was stopped).
- `Gannet.Shell.exe` SHA-256 `8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606` (launcher stub, unchanged).
- `Gannet.Shell.dll` SHA-256 **`6a973c6bdedeadad18b8fb361779f216e1bd966221a680f6e6bf39ebfe178666`** — carries the AD-92-05 Core fix; prior builds: `d810731d…40e` (stream-kind fix), `c279f0b7…464` (pre-fix baseline). The DLL hash chain is the objective proof that each recheck compiled the updated source.
- Bundled `ffmpeg.exe` copied by the build next to the exe (so `DashMuxer.FindFfmpegPath()` resolves the shipped converter; `FFMPEG_AVAILABLE=True` measured in both runs).
- Disk note: my own obsolete disposable build `q92-shipped-r1` and a partial `q92-shipped-r3` were removed to make room for this build; no user-owned artifact was deleted.

## Exact CLI switches (verbatim from `measured-r4.json`)

```
Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-url http://127.0.0.1:<port>/dash/manifest.mpd \
  --smoke-dir <disposable-root>\downloads \
  --smoke-audio-report <disposable-root>\audio-report.json \
  --smoke-audio-url http://127.0.0.1:<port>/dash/manifest.mpd \
  --smoke-audio-format mp3 --smoke-audio-kind dash

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-url http://127.0.0.1:<port>/hls/master.m3u8 \
  --smoke-dir <disposable-root>\downloads \
  --smoke-audio-report <disposable-root>\audio-report.json \
  --smoke-audio-url http://127.0.0.1:<port>/hls/master.m3u8 \
  --smoke-audio-format mp3 --smoke-audio-kind hls
```

Full command lines, PIDs, reports and readback are in `deskpet/raw/scenario-dash-mp3.json` and `scenario-hls-mp3.json`. Only these two scenarios were re-run; DP-11's shipped `--smoke-dash-drm` / `--smoke-hls-drm` witnesses were not touched.

## Fresh disposable profiles (AD-92-05 recheck)

Created with the `mkprofile` helper; `%LOCALAPPDATA%\Gannet` never opened.

| Scenario | Profile root |
|---|---|
| dash_mp3 | `fc55eeaac5b84eee92a185af4a344bff` |
| hls_mp3 | `2fb8ef1d3d534882a6e8489f26c7d146` |

## Measured DP-10 results (verbatim)

| Field | DASH `.mp3` | HLS `.mp3` |
|---|---|---|
| `ROW_STREAM_TYPE` | `dash` | `hls` |
| `ROW_DASH_VIDEO_ID` / extension | `audio` / `.mp3` | `audio` / `.mp3` |
| Persisted `State` | `3` (Completed), no Error | `3` (Completed), no Error |
| Produced bytes | 8,552 | 12,998 |
| SHA-256 | `55a72521dffac5a3f01992986f58da280e78f788bb53df0aec6ad91224d9d1f2` | `65148b5f61beb8e93dc139798bb573a0419dc54195f2daf4f5ba05ea39fe445a` |
| first16 | `49443304000000000023545353450000` (ID3 → real MP3) | same ID3 header |
| ffmpeg probe | `Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 43 kb/s` | `Audio: mp3 (mp3float), 44100 Hz, mono, fltp, 40 kb/s` |
| `FFMPEG_AVAILABLE` | True | True |
| `audio.extraction_invoked` / `audio.format_selected` | 1 / 1 | 1 / 1 |
| `audio.conversion_completed` | 0 (disclosed gap) | 0 (disclosed gap) |

No `ftyp M4A ` bytes and no `ffmpeg exit -22` remain; both previous failure modes are closed by the owner's fix. No new converter was introduced — the conversion still runs through the shipped `DashMuxer.ExtractAudio`.

## Harness and stream source (unchanged disclosure)

- Disposable harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q92-engine-harness\` (`harness_r4.py`, `generate_evidence_r4.py`, `measured-r4.json`; earlier `measured.json`/`measured-r2.json`/`measured-r3.json` preserved).
- REAL DASH MPD + REAL HLS master/media playlists served over loopback HTTP (SHA-256 recorded in each raw witness). Media bytes are REAL AAC-in-fMP4 produced by the shipped bundled ffmpeg from a synthetic 440 Hz sine tone; synthetic **content** is disclosed. `INJECTED_SOURCE` is a source label, never a tier.
- Readback is exclusively of the shipped app's own artifacts (smoke reports, `downloads.json`, journal, produced-file bytes/ffmpeg probe). Only process trees started by this harness were stopped.

## Artifacts updated in this recheck

- `docs/evidence/TASK-0.92/integration/Q92-engine-proofs.json` — DP-10 `PASS (QUALIFIED)`; DP-07/08/09/11 blocks unchanged; overall **PASS**; spec v1.2 recorded.
- `docs/evidence/TASK-0.92/deskpet/DP-92-10/observed.md` — regenerated from `measured-r4.json` (other `observed.md` files untouched).
- `docs/evidence/TASK-0.92/deskpet/raw/scenario-dash-mp3.json` and `scenario-hls-mp3.json` — regenerated (other raw witnesses untouched).
- This disclosure file.

## Honest limitations

- The `audio.conversion_completed` / `new_converter=false` journal row is not emitted at runtime by the shipped download path; this is why DP-10 is QUALIFIED rather than an unqualified PASS. Fixing that observability gap would require a further shipped-code change outside this evidence task.
- No automatic extraction, no mid-download switching, no new muxer/probe/API/flag, no DRM bypass. Arithmetic note per task context, not re-measured: Core 2609 = 2519 + 41 pre-existing owner tests + 49 Task092 methods (50 pins, one shared name).
- **NO self-acceptance; owner acceptance pending.**
