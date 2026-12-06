# TASK 0.91 — REAL-ENGINE trigger disclosure

No self-acceptance. These are measured evidence artifacts only; owner acceptance is pending.

## Why a test-mode hook was strictly necessary

The shipped F13 UI exposes only a manual menu (`MainWindow.OnOpenPicker`, `MainWindow.xaml.cs:4807-4821`) that builds an **empty** enumeration. Nothing in the shipped File Info flow raises `VariantPickerHost.VariantSelectionRequested` (declared at `VariantPickerHost.cs:21`, no publisher). Feeding a *real* parsed DASH/HLS enumeration into the shipped composition root therefore requires a trigger inside the shipped app. A TEST-MODE-ONLY CLI hook was added for that purpose, mirroring the TASK 0.90 pattern (`ScannerSmoke.cs` + `App.xaml.cs --smoke-scanner-*`).

## Production files touched (exactly two)

1. `src/Gannet.Shell/VariantPickerSmoke.cs` — **new file**. `partial class MainWindow` with `internal async void AutoSmokePicker(...)`. Contains the test-mode-only trigger, the real-manifest/real-playlist enumeration via the shipped `VariantMetadataHelper`, the real picker-host invocation and real selection, the persisted-row readback, and the API-level existing audio-only-path readback. For the DP-07 re-run it additionally (i) subscribes a temporary observer to `VariantPickerHost.VariantSelectionRequested` to measure publication at runtime, (ii) drives the SHIPPED `OpenFileInfoDialog` (instead of the `AutoSmokeInfoDialog` shortcut, which never assigns `EagerStartHook`) with `_settings.StartImmediatelyWhileInfo = true` so the fixed eager hook is genuinely exercised, and (iii) records the row set at the exact publication moment, before `AddDownloadAsync`, and (iv) reads back the shipped row's `IsHeld`/`IsDeferred`/state before selection and after selection (including whether the row is started), plus the `downloads.json` `Held`/`IsDeferred` fields and the `picker: hold released` audit line. No `using` or call site outside the gated dispatch below.
2. `src/Gannet.Shell/App.xaml.cs` — three edits: local variables for the seven new switches; seven `switch` cases in the existing `--smoke-*` argument loop; one dispatch branch inside the `url is not null` block, **before** the 0.90 scanner hook.

No other production file was edited for this evidence package. `src/Gannet.Core/VariantPicker/*`, `src/Gannet.Core/Engine/DashManifest.cs`, `HlsPlaylist.cs`, `DashDownloader.cs`, `src/Gannet.Shell/VariantPickerHost.cs`, `DownloadManager.cs`, `SettingsService.cs`, `MainWindow.xaml.cs` and the UI files were read only.

## Exact CLI switches added (all TEST-MODE-ONLY)

| Switch | Meaning |
|---|---|
| `--smoke-picker-report <path>` | Required. Enables the hook and names the witness file. |
| `--smoke-picker-kind <dash\|hls>` | Which real stream is added via File Info and which enumeration drives the selection. |
| `--smoke-picker-dash-url <url>` | URL of the real DASH MPD served by the disposable harness. |
| `--smoke-picker-hls-url <url>` | URL of the real HLS master playlist served by the disposable harness. |
| `--smoke-picker-audio-id <id>` | Real audio track id selected from the active enumeration. |
| `--smoke-picker-text-id <id>` | Optional real text track id (DASH only; HLS has no in-plan subtitle). |
| `--smoke-picker-dash-audio-id <id>` | Real DASH audio id used for the existing audio-only-path readback (DP-11). |

Inert gate: `AutoSmokePicker` is reachable only from `App.OnStartup` when **both** `smokePickerReport is not null` **and** `Gannet.Core.Engine.ProfileRoot.TestModeEnabled` (which itself requires a validated `--test-mode --test-profile <disposable>` launch). Normal launches never enter this branch. No Timer, polling loop, C1 registration, Gate call, engine write or pipeline mutation is added.

## Invocation shape used by the harness

```
Gannet.Shell.exe --test-mode --test-profile <disposable> \
  --smoke-url http://127.0.0.1:<port>/<manifest.mpd|master.m3u8> \
  --smoke-dir <disposable> --smoke-info \
  --smoke-picker-report <disposable> \
  --smoke-picker-kind <dash|hls> \
  --smoke-picker-dash-url http://127.0.0.1:<port>/dash/manifest.mpd \
  --smoke-picker-hls-url http://127.0.0.1:<port>/hls/master.m3u8 \
  --smoke-picker-audio-id <real-track-id> \
  --smoke-picker-text-id <real-text-id|""> \
  --smoke-picker-dash-audio-id audio-en
```

The stream is added through the shipped File Info dialog path (`--smoke-info` → `OpenFileInfoDialog` in the authoritative DP-07 re-run, → `RunFileInfoResult` → `AddDownloadAsync`); the harness serves real DASH/HLS stream content over loopback HTTP and reads back the shipped app's own `downloads.json`, `store-audit.log` and `journal/observer-journal.db` from the disposable profile. No fixture stream state is fabricated inside the app.

## Disposable tooling (not production)

- Harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q91-engine-harness\` (`harness.py`, `generate_evidence.py`, `measured.json`). Serves a real DASH MPD + real HLS master/media playlists; media segment bytes are synthetic payload (disclosed).
- Shipped build (fourth DP-07 recheck): `C:\Users\Akash\AppData\Local\Temp\opencode\q91-shipped-rerun4\Gannet.Shell.exe` — a Release build of the **updated** repository source compiled to a temp `-o` output directory because a user-owned `Gannet.Shell` process held in-place file locks. It is the same composition root as the in-place Release exe. No process not started by this harness was stopped. (Earlier builds: `...\q91-shipped` original, `...\q91-shipped-rerun2` first post-fix, `...\q91-shipped-rerun3`/`rerun3b` third recheck.)
- All profiles: original run `%LOCALAPPDATA%\Temp\Gannet-TestRuns\bda10c02205c40d39c8ba853592fb831` (dash) / `...\aabe5d2b5c9e468cad608206b0b4e7a3` (hls); first post-fix re-run `...\4a9a56d6160740a88f1037591ec16eb5` / `...\0ca326b939924cd39bb202799fd066a9`; second re-run (shipped dialog path) `...\3c48b23c111243a299940c3d52ab32da` / `...\af63b3663fe348acb1474a68bd4cbdd8`; third recheck `...\001f586f187f4c4681b30159f0f29be7` / `...\60391a3985f443679626023310bf974b` and `...\72ba88ff6b6a48288d382efecaaeac77` / `...\136151461d9748b0add74899d296706f`; authoritative fourth recheck `...\ab26f27b657d4a0b86dee23dcf8001df` / `...\ab970456f8a0407ba0b8e75e1f4ee6e3`. All created by `IsolationGuard.CreateIsolatedProfile`. The production profile `%LOCALAPPDATA%\Gannet` was never used by any of these launches.

## Artifacts

- `docs/evidence/TASK-0.91/integration/Q91-engine-proofs.json` — schema `TASK-0.91/REAL-ENGINE/v1`, 5 DPs DP-07..DP-11, overall **PASS** after the fourth DP-07 recheck (load-bearing DP-07 clause (a) and clause (b) both PROVEN; DP-08/09/10 PASS unchanged, DP-11 PASS-QUALIFIED API-tier equivalence unchanged). No self-acceptance; owner acceptance pending.
- `docs/evidence/TASK-0.91/deskpet/DP-91-07/observed.md` … `DP-91-11/observed.md` — verbatim measured values.
- `docs/evidence/TASK-0.91/deskpet/raw/scenario-dash.json` and `scenario-hls.json` — raw witnesses.

## Honest limitations (load-bearing)

- **DP-07 is PASS after the fourth recheck (both clauses PROVEN).** Clause (a): the File Info flow publishes `VariantSelectionRequested` (`MainWindow.xaml.cs:3878-3894`; runtime `FILEINFO_PUBLISHED_REQUEST_COUNT=1` in both runs). Clause (b): before selection the confirmed row is `Paused` with `IsHeld=true`/`IsDeferred=false` (`CONFIRMED_ROW_HELD_BEFORE_SELECTION=True`, `EAGER_START_SUPPRESSED=True`), not Running and not Queued; the provisional eager row is also suppressed. After the user-affordance selection the hold flags clear, the audit reads `picker: hold released ... state=Probing`, and the row is started (`ROW_STATE_AFTER_RELEASE=Probing`, `ROW_STARTED_AFTER_RELEASE=True`) in both runs. The earlier gaps were closed by `Deferred: !startNow && !pickerPending, Held: pickerPending` routing to `AddFromUrlHeldAsync`, and by an unconditional `Resume(row)` in `ReleaseVariantHoldRow` (`Resume` handles Paused and Queued, pumps the lane). No self-acceptance; owner acceptance pending.
- **DP-11 is API-tier equivalence, qualified.** The F13 'Direct audio extraction' toggle is inert (`AUDIO_EXTRACTION_TOGGLE_WIRED=False`, 0 `picker.audio_extracted` journal rows). The proof is that the shipped existing audio-only path consumes the selected audio id with no new muxer/probe.
- No automatic selection (`SELECTION_BEFORE_RECORD=none`), no mid-download switching claim. HLS subtitles are an on-demand sidecar, not an in-plan variant (`HLS_SUBTITLE_IN_PLAN=0`).
- The helper infers HLS default from first-track order (`i==0`), not from a dedicated DEFAULT field; NAME/LANGUAGE/AUTOSELECT are in the raw text but not exposed (AD-91-01). Disclosed, not claimed.
