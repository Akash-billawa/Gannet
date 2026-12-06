# HANDOFF — TASK 0.28: AT-01 Full End-to-End Acceptance Verification

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Scope honored: AT-01 verification only. **No source files changed.** No installer rebuild. No Git operations. No production-profile modification. Working tree 102 (unchanged). Disposable profiles only (`--test-mode --test-profile`, argvector verified at every launch). Both audit instances closed cleanly.

## 1. Original AT-01 acceptance criteria (verbatim, from the original specification)

`docs/Gannet_Torrents_Upgraded_Spec_Complete.pdf`, page 21:

> **AT-01 Default profile is backward-compatible** (tty: v1)
> Run: Install or migrate a profile with no torrent-specific settings. Build the ordered aria2 option map for a normal torrent, compare it with the captured pre-change golden fixture, then use Reset and Restore defaults.
> Pass: The default option output matches the saved baseline byte for byte, apart from explicitly documented non-deterministic session values. Reset restores the same defaults; the migration does not silently enable seeding, destructive cleanup, or new network behavior.

Prior state (TASK 0.13): PARTIAL — golden maps passed; app-level "Restore torrent defaults" reverted an edited Seeding goal (persisted); migration leg NOT TESTED (no such profile available).

## 2. Exact execution sequence

1. Baseline: working tree (102); fix markers confirmed (D-023 close-out documented; D-024 `_magnetPreflightBlockShown`/D-025 `CheckFileSystem`; D-026 `IsNeverSubmittedTerminal`; D-031 `TorrentControlMarkers.HasControlFile`; D-032 `TryReadCachedArtifact`); golden + artifact focused tests 16/16.
2. C1 (option-map baseline): `dotnet test --filter TorrentGoldenOptionMapTests` → 4/4 PASS.
3. C2 (Reset/Restore, fresh profile `7af7af8f099b34229453b80f0d31c1e6`): launched → Settings → Torrents → "Seeding goal" "Don't seed" → set "Seed until ratio" → Save → persisted `Torrents.SeedGoal=1`; reopened dialog → "Seed until ratio"; clicked **Restore torrent defaults** → pane shows "Don't seed"; Save → persisted `Torrents.SeedGoal=0`.
4. C3 (migration, synthetic legacy profile `62216748b8dbf57494a0fc0abd277734`, harness `gannet-task-0.28-at01-migration`): pre-torrent `settings.json` (legacy keys only, **no `Torrents` section**) launched; the app merged the section in-session — post-launch `settings.json` carries `Torrents` with **50 keys byte-identical to the fresh disposable profile's default section**; legacy keys preserved; graceful close → file intact (SeedGoal=0).
5. C4 (the Run-step gate): migrate leg = PASS; install leg NOT TESTED (installer not run — no rebuild permitted, environment not a packaged-install target).
6. PHASE 6: full suite 863/863; focused D-026/D-031/D-032 regressions 22/22; Release build 0/0; production 17/17 byte-identical vs pinned baseline; canaries NONE; test-fixture infohashes NONE.

## 3. Result for every criterion

| # | Criterion | Result |
|---|---|---|
| C1 | Ordered aria2 option map for a normal torrent matches the captured pre-change golden fixture (byte-for-byte) | **PASS** (4 golden facts; "normal torrent" = DefaultProfile) |
| C2 | Reset restores the same defaults (app-level, persisted) | **PASS** (verified twice, including round-trip through persistence) |
| C3 | Migration does not silently enable seeding / destructive cleanup / new network behaviour | **PASS** (merged defaults byte-identical to fresh profile; SeedGoal=NoSeed; LPD off; DHT/PEX per product defaults; legacy keys preserved) |
| C4 | Install **or** migrate a profile with no torrent-specific settings | migrate **PASS**; install **NOT TESTED** (installer not run) |

## 4. Screenshots and evidence references

- `docs/engineering/evidence/task-0.28-2026-11-14/EVIDENCE.md`
- `AT01-settings-before-edit.png` (Don't seed, default)
- `AT01-seedgoal-edit-persisted.png` (Seed until ratio, persisted & reloaded)
- `AT01-restore-defaults.png` (Don't seed, after Restore torrent defaults)
- Disposable profiles (outside repo): `%TEMP%\Gannet-TestRuns\7af7af8f099b34229453b80f0d31c1e6`, `%TEMP%\Gannet-TestRuns\62216748b8dbf57494a0fc0abd277734`

## 5. Payload integrity/hash results

Not applicable — AT-01 requires no payload transfer; no payloads were requested by this test (Fixture hashes unchanged from the v1-acceptance baseline).

## 6. State transition evidence

Not applicable beyond the settings round-trips captured in §3 (no engine jobs were created for AT-01; the Settings dialog save path persisted `Torrents.SeedGoal` 0→1→0 across two saves and two dialog instances).

## 7. Failures and unexpected behavior

None observed. Notes for honesty:
- The Settings dialog's "Restore torrent defaults" only resets the dialog working copy; persistence happens on Save (observed, by design).
- The legacy-profile `settings.json` is rewritten by the app with the merged section during the session (mtime moved); legacy keys are preserved verbatim.
- UIA for the Settings pane reports virtualized control bounds with negative offscreen coordinates; state extraction via UIA was intermittent (panel reports `empty_uia_tree` at times); visual grounding + persisted JSON were the reliable verification surfaces.
- AT-01 prior handoff claimed the migration leg "not executable on this host" — it now is, via the synthetic legacy fixture.

## 8. D-031 cross-check results

AT-01 exercises **none** of the four tracked D-031 items:
1. Real onDownloadComplete integration after seed-time expiry — NOT EXERCISED.
2. Genuine multi-file full-swarm verification — NOT EXERCISED (AT-02).
3. Live completion-outbox consumer integration — NOT EXERCISED.
4. Remaining AT campaign legs (AT-02, AT-03, AT-05..AT-14) — unchanged.

No D-031 item is marked complete by this task.

## 9. Full test-suite results

863/863 passed, 0 failed, 0 skipped (~59 s), net8.0 Release.

## 10. Release build results

Release build: **0 errors**, 0 warnings.

## 11. Production integrity results

- 17/17 tracked files byte-identical to the pinned task023 baseline.
- Recursive sentinel scan of `%LOCALAPPDATA%\Gannet`: **NONE**.
- Test-fixture infohashes in production: **NONE**.
- Disposable profiles only; both test instances closed cleanly; no production aria2 pids affected; no production file touched by this task (downloads.json/downloads.json.bak/settings.json in the production store were left as-is with their recorded 11:00–11:01 user/app-launch mtimes).

## 12. Remaining acceptance-test debt

- AT-01 install leg NOT TESTED (installer not run in this environment).
- AT-02..AT-14 per-campaign status from TASK 0.13/0.27/0.28 (COMPAT: AT-04 watchdog/retry legs PASS (0.27); all others PARTIAL/BLOCKED as recorded).
- D-031 items (a)-(d) above — all still open.
- Missing features (not defects): peer/DHT counters in the magnet dialog; injectable fake clock for watchdog timing.
- v1 release decision unchanged: **NOT GO**.

## 13. Recommended next task

AT-06 is the highest-value remaining candidate (duplicate actions UI: "Open folder / Download again" vs the silent disabled Start), or resume the standing campaign order (AT-06/AT-07/AT-10) with D-31 verification-debt legs queued until feasible. The AT-01 cycle is closed pending ChatGPT's disposition of the install leg.

Control returned to ChatGPT.
