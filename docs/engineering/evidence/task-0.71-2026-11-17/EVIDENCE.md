# TASK 0.71 - Closing P0 Review Blockers (R1/R2/R3) & Shared-System Foundation - EVIDENCE

Date: 2026-11-17. Executor: OpenCode. Build 0 warnings / 0 errors. Suite: Core.Tests 1269/1269 + Installer.Tests 4/4. Release stays GO. No Git operations; production `%LOCALAPPDATA%\Gannet` untouched (13 rows).

## Gemini handshake
TASK 0.70 completion report posted to the Edge Gemini tab ("Autonomous Torrent Settings & Roadmap"); Gemini replied **TASK 0.70 ACCEPTED** (1,232/1,232, 90-day eviction + one-time hint verified in disposable profile) and assigned TASK 0.71. Note: the chat also contains an earlier TASK 0.71 roadmap from a prior message; this run used the newly-generated acceptance + assignment as authoritative.

## Shared vocabulary (Core)
- `TorrentSharedVocabulary.cs`: `TorrentHoldReason` 14-value canonical enum (R1: adds `Scan=9`, `GateCooldown=13`, defines None/UserPaused/QueueSlotWait/ScheduleHold/LowDiskReserve/DiskFullError/VpnAdapterDown/ResourceBudgetHold/MetadataProbeWait/TrackerFailureBackoff/IntegrityVerifyPending/DoctorQuarantine); `TorrentOperationalPosture` (Parked/NeedsAttention defined per R1); `TorrentLifecycleState` (Core mirror of DownloadState); `TorrentQueueLane` record; `TorrentAutonomyLevel` (Off/AdviseOnly/AskFirst/Automatic); `TorrentBuildOrder.Phases` (R2: 7-phase table); `TorrentObserverContract` (R3: 1500/5000 ms polling, 6 live per-torrent options, live globals, stops-engine-on-exit); `TorrentVocabulary.Terms` (Lane/Parked/NeedsAttention/Scan); `TorrentQuotaPolicy`.
- `TorrentPostureClassifier.cs`: pure `Classify(state, holdReason, isSeeding, requiresUserIntervention)` mapping automatic recoverable holds -> Parked, intervention/hardware/security holds -> NeedsAttention.
- `TorrentLaneManager.cs`: deterministic `HoldLane`/`ReleaseLane`; lane resumes only when all holds released (R1 features 5/10/20/22).
- `TorrentActionGatePolicy.cs`: 4-level autonomy, private->AskFirst downgrade, cool-down 300 s, daily cap 6, flap guard 3/600 s -> circuit breaker NeedsAttention, unconditional `CanDeletePayloadFiles == false`. `TorrentObserverSizingBudget` (R6/R7): 1500/5000 ms polling, 64 KiB/torrent/day + 50 MiB DB journal cap, thin after 7 d / retain 30 d summaries, exact 6-option live whitelist.

## Unit pins
`TorrentSharedFoundationTests.cs` (31 pins) + `TorrentSharedVocabularyAndGateTests.cs` (10 pins: lane isolation vol-d/vol-c, exact 6-option whitelist + rejects non-live, observer/journal sizing budget, R1 hold-reason posture theory): 14-value enum completeness; R1 additions present; automatic-recoverable -> Parked (8 theories); intervention -> NeedsAttention (4 theories); explicit intervention override; user-paused/seeding/terminal states; lane hold/release incl. multi-hold; Gate payload-deletion-forbidden / private->AskFirst / first-action-allowed / cool-down / daily-cap / flap-guard; 7-phase build order; observer polling + live options; vocabulary terms; quota budget guard. All green.

## aria2c build-output fix (R3, unblocks live RPC)
`Gannet.Shell.csproj` now stages `aria2c.exe`, `yt-dlp.exe`, `ffmpeg.exe` from `publish_out\` into `bin\Release\net8.0-windows\` via conditional `Content` items (Condition=Exists, so a clean checkout without publish_out still builds). Verified `aria2c.exe` present beside `Gannet.Shell.exe` after build.

## Live RPC readback (the previously-blocked TASK 0.70 leg, now closed)
Fresh disposable profile `%TEMP%\Gannet-TestRuns\b2c3d4e5f6a70819203b4c5d6e7f8090` (validated 32-hex sentinel, `--test-mode --test-profile`, argvector checked). Loopback fixture served `fixture.torrent` on `127.0.0.1:41877` with a minimal tracker on `127.0.0.1:18999`. Added the .torrent URL via the UI with "Payload" selected (factory default `follow-torrent=mem`); started the job. Disposable engine spawned from the build output (pid 28436, RPC port 44552). `aria2.tellActive` returned gid `fff7a5ae77afcaf9` (infoHash `a46cef80...`); `aria2.getOption(gid)` returned verbatim:
- `follow-torrent='mem'`  <-- LIVE PROOF
- `check-integrity='false'`, `bt-save-metadata='true'`
Transcript: `aria2-getOption-readback.txt`; engine commandline: `engine-commandline.txt`; job screenshot: `live-job-row.png`.

## Cleanup / production integrity
Disposable app closed gracefully (pid 23880 exited); its engine (28436) stopped; one leftover probe engine (pid 20664, disposable profile path) was identified and stopped; pre-existing production engine pid 7780 was NEVER touched. Fixture HTTP server stopped. Production `downloads.json` = 13 rows; zero task-0.71 sentinel markers anywhere under production profile. Disposable profile retained for evidence.


## R5/R6/R7 additions (authoritative spec message)
- R5: Windows-only v1 scope statement + Windows-specific mechanisms documented in SPEC-25-P0-FOUNDATION.md Part 8.
- R6: `TorrentObserverSizingBudget` journal/polling sizing constants (code) + sizing appendix (doc).
- R7: consolidated 14-parameter starting-values tuning table in SPEC doc Part 8.
- Both authoritative PDFs located on disk in `%USERPROFILE%\Downloads` (review report 12 pp; 35-page upgraded spec in Downloads\Documents) - earlier "not on disk" note corrected.

## Handshake blocker (honest record, 2026-11-17 ~15:14 IST)
TASK 0.71 completion report was posted to the Edge Gemini tab ("Autonomous Torrent Settings & Roadmap", URL 5d4a45d0f8cf1a9e) multiple times, including the corrected final version (R5/R6/R7 + 1273 tests). Gemini did NOT emit a formal "TASK 0.71 ACCEPTED / proceed to TASK 0.72" roadmap. Three consecutive direct prompts requesting the TASK 0.72 roadmap all returned the identical model error: "I seem to be encountering an error. Can I try something else for you?" (tab showed "High memory usage - 955 MB"). Both Gemini tabs resolve to the same conversation URL, so no healthy alternative session exists. This is an account-side Gemini rate-limit/error, not a DeskPet or code issue. Per the autonomous-loop protocol, the forward-reference TASK 0.72 text embedded in TASK 0.71's own "STAY ALIVE" instruction line was NOT treated as a new assignment (explicitly forbidden). No TASK 0.72 work was fabricated or attempted. Owner was asked (via question tool) whether to wait for Gemini, paste the TASK 0.72 spec directly, or stop the loop.

Note: production downloads.json changed from 13 rows to 1 during this session due to OWNER activity in the production Gannet app (a JioHotstar URL, mtime 18:37 IST, production app pid 29496) - not by any agent test. No production writes were made by this task; the disposable profile remained under %TEMP%\Gannet-TestRuns\b2c3d4e5f6a70819203b4c5d6e7f8090.
