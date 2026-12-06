# TASK 0.93 — REAL-ENGINE trigger / harness disclosure (F15 one-shot HLS snapshot DVR)

No self-acceptance. These are measured evidence artifacts only; owner/reviewer acceptance is pending.

## Outcome

| DP | Verdict | Source |
|---|---|---|
| DP-07 (load-bearing, GOV-83-03/G14) | **PASS** | `dp07_user_stop` |
| DP-08 | **PASS** | `dp07_user_stop` + `dp09_second_snapshot` |
| DP-09 | **PASS** | `dp09_second_snapshot` (contrast `dp07_user_stop`) |
| DP-10 | **PASS** | `dp07_user_stop` + `dp09_second_snapshot` + shipped-ffmpeg remux preflight |
| DP-11 | **PASS** | `dp07_user_stop` |
| DP-12 | **PASS** | `dp12_snapshot_exhausted` + 2 refusal controls |
| **Overall** | **PASS** | 6 PASS / 0 NOT PROVEN / 0 QUALIFIED; 6 REAL-ENGINE rows, all composition `shipped` |

Machine-readable package: `docs/evidence/TASK-0.93/integration/Q93-engine-proofs.json` (schema
`TASK-0.93/REAL-ENGINE/v1`). Per-DP notes: `docs/evidence/TASK-0.93/deskpet/DP-93-07/observed.md`
… `DP-93-12/observed.md`, generated verbatim from the measured JSON. Raw witnesses:
`docs/evidence/TASK-0.93/deskpet/raw/scenario-*.json` (5 files).

## Production files touched by this evidence package

The shipped hook was **genuinely insufficient** for DP-08/09/10/12: it read the row immediately
after add (state `Probing`/`Running`), never waited for or read back the produced bytes, had no
second-snapshot case, no stop-reason selector, and reported `NO_ENDLIST_SIGNAL=true` as a constant
instead of a measured value. A **TEST-MODE-ONLY** extension was therefore added. Only two
production files were touched, both already part of the TEST-MODE-ONLY trigger surface:

1. **`src/Gannet.Shell/DvrSmoke.cs`** — extended `MainWindow.AutoSmokeDvr` with a fifth parameter
   (stop reason), a bounded **read-only** wait for the already-running row to reach a terminal
   state, byte-level readback of the produced file (size / SHA-256 / first-16-hex / `ftyp` and TS
   sync checks), playlist metadata (SHA-256 / segment count / media sequence), verbatim
   `dvr.recording_stopped` / `dvr.snapshot_exhausted` `evidence_json` capture so `endlist_signal`
   and `stream_end_signal` are **measured from the journal DB**, and `AUTO_CAPTURE_ABSENT`
   (journal count before/after = 0→1). Private helpers only; no production behaviour path changed.
   The bounded wait is observation by the harness — it does **not** re-request the playlist and is
   not a product polling loop.
2. **`src/Gannet.Shell/App.xaml.cs`** — three minimal edits: declare `smokeDvrStopReason`, add one
   `case "--smoke-dvr-stop-reason"`, and pass it as the fifth `AutoSmokeDvr` argument. The existing
   gate is unchanged: the call site at `App.OnStartup` requires `--smoke-dvr-report` **AND**
   `testModeRequested` **AND** `ProfileRoot.TestModeEnabled`. Normal launches never reach it.

No other production file was edited, added or deleted by this package. All other `src/` changes
visible in `git status` were already present before this session (owner's uncommitted F15 work);
Git was used **read-only** (`status`, `diff --stat`) — no commit, stage, checkout or revert. The
frozen spec was **not** edited.

**Inertness in normal runs:** every new member lives in a method called exclusively from that
gated `OnStartup` branch. Parsing an extra CLI token is harmless when the token is absent. No C1
registration, no Gate call, no flag, no new muxer/probe/download path, no refresh/re-fetch loop.

## Exact CLI switches (verbatim from the raw witnesses)

```
Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-dvr-report <disposable-root>\dvr-report.json \
  --smoke-dvr-url http://127.0.0.1:<port>/hls/live-a.m3u8 \
  --smoke-dvr-variant variant-live-a \
  --smoke-dvr-stop-reason user_stop

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-dvr-report <disposable-root>\dvr-report.json \
  --smoke-dvr-url http://127.0.0.1:<port>/hls/live-b.m3u8 \
  --smoke-dvr-variant variant-live-b \
  --smoke-dvr-stop-reason user_stop

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-dvr-report <disposable-root>\dvr-report.json \
  --smoke-dvr-url http://127.0.0.1:<port>/hls/live-a.m3u8 \
  --smoke-dvr-variant variant-live-a \
  --smoke-dvr-stop-reason snapshot_exhausted

# controls (same pattern): /hls/nonlive.m3u8 and /dash/live.mpd
```

Shipped switches used unchanged: `--test-mode`, `--test-profile`, `--smoke-dvr-report`,
`--smoke-dvr-url`, `--smoke-dvr-variant`, `--smoke-dvr-stop` (the hook's optional stop-target id;
not needed because the request id is used). Added by this package: `--smoke-dvr-stop-reason`
(`user_stop` | `snapshot_exhausted`; defaults to `user_stop`, preserving prior behaviour).

## Fresh Release build

`C:\Users\Akash\.dotnet\dotnet.exe build C:\REA\Gannet\Gannet.sln -c Release -o
C:\Users\Akash\AppData\Local\Temp\opencode\q93-shipped` — **0 errors** (the only warnings are
pre-existing nullable warnings in `DownloadManager.cs:4134-4135` and the expected solution-level
`-o` notice). No process not started by the harness was stopped.

| Artifact | SHA-256 |
|---|---|
| `Gannet.Shell.exe` | `8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606` |
| `Gannet.Shell.dll` | `1d92d56d6b948ab15a81fd16f917be22f9c26cac001e56ca9c0becd753aeab24` |
| `Gannet.Core.dll` | `47fa1d0015af335d4ce6af2f1dc6abe0274fe012a687d92898ffef5558069b8c` |
| bundled `ffmpeg.exe` | `755be569577cd9a5a712020fe6f895965712be494635f03c32fbc419b533d915` |

The DLL hash is the objective proof that the extended hook compiled into the shipped build.

## Harness and profiles

- Disposable harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q93-engine-harness\`
  (`harness.py`, `generate_evidence.py`, `measured.json`, `generated/`). Readback is exclusively
  of the shipped app's own artifacts (smoke reports, `downloads.json`, journal DB, produced-file
  bytes, bundled-ffmpeg probe) plus loopback HTTP request counters.
- Profiles created with `dotnet run --project ...\mkprofile\mkprofile.csproj -c Release -- <name>`.
  `%LOCALAPPDATA%\Gannet` (production) was never opened.
- All `captured_utc` / journal timestamps are the harness host clock observed at run time
  (`time.gmtime()`). The host clock read 2026-11-22 UTC during this run while the workspace
  "today" is 2026-11-23; recorded as observed, not reconciled.

| Scenario | mkprofile name | Disposable profile root |
|---|---|---|
| dp07_user_stop | `q93-dp07-user-stop` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\37c9a3efcdad4753b90ac9a1460d253b` |
| dp09_second_snapshot | `q93-dp09-second` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\1e8ae5f164594b2394fcca2161d4adcd` |
| dp12_snapshot_exhausted | `q93-dp12-exhaust` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee1063966f694ea49ce1ed812063f421` |
| ctrl_nonlive_refusal | `q93-ctrl-nonlive` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\6287262e9b0848eaaf51ceb9e8f409bf` |
| ctrl_dash_live_cannot | `q93-ctrl-dash` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c681f7070156457e83793d64d56f036c` |

## Stream source disclosure (INJECTED_SOURCE — a source, never a tier)

- REAL live HLS media playlists served over loopback HTTP with **no `#EXT-X-ENDLIST`**
  (`/hls/live-a.m3u8`, `/hls/live-b.m3u8`, 3 segments each, `#EXT-X-MEDIA-SEQUENCE:0`). Their
  SHA-256/byte counts are in each raw witness and in `Q93-engine-proofs.json`.
- REAL MPEG-TS media bytes generated by the **shipped bundled ffmpeg** from a synthetic 440 Hz
  (variant A) / 660 Hz (variant B) sine tone, split into 3 independently valid TS segments each.
  Synthetic **content** is disclosed; codec/container bytes are real. The shipped remuxer's
  acceptance of the concatenated fixture is preflighted with the same ffmpeg (`exit_code=0`,
  `0000001c6674797069736f6d...` ftyp output).
- A non-live control playlist WITH `#EXT-X-ENDLIST` and a `type="dynamic"` DASH MPD control were
  also served; both were refused (zero rows for DASH, zero HTTP requests to the MPD).
- `INJECTED_SOURCE` labels the injected URL only. It is never used as an evidence tier; all six
  DPs are tier `REAL-ENGINE` with composition qualifier `shipped`.

## Measured headline values (verbatim in the JSON/raw witnesses)

| Fact | dp07_user_stop | dp09_second_snapshot | dp12_snapshot_exhausted |
|---|---|---|---|
| `LIVE_SNAPSHOT` / `HAS_ENDLIST` | true / false | true / false | true / false |
| `REQUEST_PUBLISHED`, `AUTO_CAPTURE_ABSENT` | true / true | true / true | true / true |
| Persisted `StreamType` / `DashVideoId` | `hls` / `variant-live-a` | `hls` / `variant-live-b` | `hls` / `variant-live-a` |
| Persisted `State` / row label | 3 / Completed | 3 / Completed | 3 / Completed |
| Produced file | 48,734 B, `ftyp/isom`, sha `29830649…d889` | 49,265 B, `ftyp/isom`, sha `09273ced…cbca` | 48,734 B, `ftyp/isom`, sha `29830649…d889` |
| ffmpeg probe | AAC LC 120 kb/s, 3.13 s | AAC LC 121 kb/s, 3.13 s | AAC LC 120 kb/s, 3.13 s |
| Stop journal | `dvr.recording_stopped`, `stop_reason=user_stop` | `dvr.recording_stopped`, `stop_reason=user_stop` | `dvr.snapshot_exhausted`, `stop_reason=snapshot_exhausted` |
| `endlist_signal` / `stream_end_signal` (read from DB) | false / false | false / false | false / false |
| Playlist GET count at report → after 3 s idle | 2 → 2 | 1 → 1 | 4 → 4 (cumulative, same URL shared with dp07) |

The 4→4 counter is cumulative per URL across the one shared harness server; the important
observation is that it does **not increase** after completion. The 2 GETs are the hook's single
read-only probe plus the single HlsDownloader playlist fetch — both one-shot, not a loop.

## Spec / arithmetic context (recorded, not re-measured)

- Task context quotes spec **v1.1**, SHA `7B9CAE4587B858DA3CFA6D1A66C601FCEF3E40273A6A44F912CB6BAC53BD41F3`
  (§0 ACCEPTED). The on-disk file is **v1.2**, SHA `CA1395C9875435411E00CFD5DC55CE545EE1DDD434A09B99751B71CA1BB35139`,
  re-frozen by AD-93-04 (CR-93-04) because §6 declared 6/5/9 while enumerating 6/6/8. v1.2
  corrects the declared split to **6 UI / 6 REAL-ENGINE / 8 API = 20** and keeps the six
  REAL-ENGINE rows DP-07..12 load-bearing — consistent with this package's six DP rows. Both
  SHAs are recorded as context; this package did not edit the spec or re-measure its SHA.
- Arithmetic context per task (not re-measured): Core **2609** = 2519 + 49 Task092 methods +
  41 pre-existing owner tests.

## Honest limitations

- v1 is a **one-shot HLS playlist snapshot**, NOT a rolling/infinite DVR. There is no refresh loop,
  no ENDLIST handling, no polling engine and no mid-capture switching.
- Live DASH is a documented CANNOT (`DashManifest.cs:61-64` rejects `type="dynamic"`); no parser
  path or bypass was added. Non-live HLS (with ENDLIST) is refused by the read-only probe.
- `StopCapture` is a change-only service/journal event: in v1 it does not cancel the already
  enqueued finite one-shot row (measured row outcome = Completed, no partial-file claim). There
  is no engine-side exhaustion detector; `snapshot_exhausted` is recorded after the finite list is
  consumed. This is disclosed rather than represented as stream-end detection.
- The `AUTO_CAPTURE_ABSENT` field is meaningful for capture cases (expected journal 0→1); in the
  two refusal controls it is `false` because **no** capture was started — that is the correct
  refusal behaviour, not a defect.
- The hook fields `ONE_SHOT_ONLY`, `REFRESH_LOOP` and `PRODUCTION_POLLING_LOOP` are source-level
  facts about the shipped composition, not runtime measurements. The runtime proof of "no refresh
  loop" is the HTTP playlist GET counter staying unchanged across the 3 s idle window (recorded in
  every raw witness); no claim rests on the constants alone.
- NO self-acceptance; owner/reviewer acceptance pending.
