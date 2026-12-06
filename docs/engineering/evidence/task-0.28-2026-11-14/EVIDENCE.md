# EVIDENCE — TASK 0.28: AT-01 Full Acceptance Verification

Date: 2026-11-14
Scope: AT-01 — "Default profile is backward-compatible" (v1, release gate).
Restrictions honored: no source changes; no installer rebuild; no Git operations; no production profile writes (disposable test profiles only, launched with `--test-mode --test-profile`, argvector verified). Working tree preserved (102 entries).

## Sources of the AT-01 definition

- `docs/Gannet_Torrents_Upgraded_Spec_Complete.pdf`, page 21 ("AT-01 Default profile is backward-compatible"):
  - Run: "Install or migrate a profile with no torrent-specific settings. Build the ordered aria2 option map for a normal torrent, compare it with the captured pre-change golden fixture, then use Reset and Restore defaults."
  - Pass: "The default option output matches the saved baseline byte for byte, apart from explicitly documented non-deterministic session values. Reset restores the same defaults; the migration does not silently enable seeding, destructive cleanup, or new network behavior."
  - Release scope: v1.
- DEFECT-REGISTER.md / TEST-RESULTS.md row "AT-01 default profile backward-compatible" (TASK 0.13, PARTIAL — golden maps pass; "Restore torrent defaults" verified to revert an edited Seeding goal; pre-torrent-profile migration leg "not executable on this host").
- HANDOFF-task-0.13.md (AT-01 row in the matrix).
- RELEASE-CHECKLIST.md (AT-01 row: "PARTIAL (golden maps pass; reset verified; pre-torrent profile-migration leg NOT TESTED)").

## Criterion-by-criterion results

### C1 — "Build the ordered aria2 option map for a normal torrent, compare it with the captured pre-change golden fixture"

- Executed via `TorrentGoldenOptionMapTests` (`Golden_DefaultProfile_MatchesCapturedBaseline`, `Golden_FastPreset_MatchesCapturedBaseline`, `Golden_PrivateTrackersPreset_MatchesCapturedBaseline`, `Golden_PrivateTorrent_MatchesCapturedBaseline`). The test builds the ordered map with `TorrentOptionBuilder.Build(settings, isPrivate)`, sorts by key ordinal, joins `key=value` lines and asserts byte equality against the captured baseline embedded in the test.
- Result: **PASS** (4/4; the "normal torrent" (public, default) case is `Golden_DefaultProfile_MatchesCapturedBaseline`; no other non-deterministic session values are part of the map).
- Suite baseline: 863/863; the focus run for this task re-ran the golden tests and they are included in the regression battery below.

### C2 — "Reset restores the same defaults"

Fresh disposable profile `7af7af8f099b34229453b80f0d31c1e6` (fresh default install behavior, launched `--test-mode --test-profile`).

1. App launched; Settings → Torrents. Default "Seeding goal" = "Don't seed" (screenshot `AT01-settings-before-edit.png`).
2. Edited "Seeding goal" from "Don't seed" to "Seed until ratio" (engagement happens via the SeedGoalCombo popup), clicked **Save** → dialog closed, settings persisted.
3. Persisted `settings.json` after Save: `Torrents.SeedGoal=1`, `SeedRatio=1`, DHT enabled, LocalPeerDiscovery disabled.
4. Reopened Settings → Torrents → pane shows "Seed until ratio" (screenshot `AT01-seedgoal-edit-persisted.png`) — the persisted value was loaded back faithfully.
5. Clicked **Restore torrent defaults** → worked on the dialog's working copy; reopened pane shows "Don't seed" again (screenshot `AT01-restore-defaults.png`).
6. Clicked **Save** → dialog closed. Persisted `settings.json`: `Torrents.SeedGoal=0`, DHT True (product default), LocalPeerDiscovery False, AutoStartAfterSelection False, TorrentLinksAsPayload True, SeedDetachFromQueue True.

Result: **PASS** — Reset (Restore torrent defaults) restores the defaults, persisted round-trip verified at both ends.

### C3 — "the migration does not silently enable seeding, destructive cleanup, or new network behavior"

Synthetic pre-torrent user profile `62216748b8dbf57494a0fc0abd277734` (harness `gannet-task-0.28-at01-migration`): plausible legacy `settings.json` with only pre-torrent keys (`DefaultConnections:12`, `MaxConcurrentDownloads:4`, `ClipboardMonitoring:true`, `ShowTipsOnStartup:false`, `UiLanguage:'en'`, `NextTipIndex:3`) — **no `Torrents` section**; no `test-run.json` constraints beyond the harness marker.

- App launched with `--test-mode --test-profile <legacy>`; full startup; settings rewritten during the session with the merged section.
- Merged `settings.json` post-launch: `Torrents` section = **50 keys, byte-identical to a fresh disposable profile's default `Torrents` section** (`equals fresh-profile defaults: True`).
  - `SeedGoal: 0` (NoSeed — seeding NOT silently enabled)
  - `EnableDht: True`, `EnablePeerExchange: True` — exactly the fresh-profile product defaults (not new behavior)
  - `EnableLocalPeerDiscovery: False`, `EnableDht6: False`, `DisableIpv6: False`
  - `AutoStartAfterSelection: False`, `AutoStartSizeLimitBytes: 2 GiB` — no auto-start behaviour enabled
  - `PreviewPriority: Off`; `StallTimeoutSeconds: 0`; `SeedDetachFromQueue: True` (product default)
  - no destructive cleanup/unselected-file-removal defaults exist to enable (whole torrents are opt-in from the UI; no delete-on-completion default is on)
- Legacy keys preserved verbatim after migration: `DefaultConnections=12`, `MaxConcurrentDownloads=4`, `UiLanguage='en'`, `NextTipIndex=3`, `ShowTipsOnStartup=false`.
- After graceful close, the file remains intact (50-key `Torrents`, `SeedGoal: 0`).

Result: **PASS** — migration materializes the built-in defaults byte-identical to a fresh profile and preserves existing user keys; nothing beyond the product default is enabled.

### C4 — "Install or migrate a profile with no torrent-specific settings" (the Run-step gate)

- **Migrate leg: PASS** (see C3, synthetic legacy profile launched and exercised against the live build).
- **Install leg: NOT TESTED** — installing the packaged app is out of scope for this verification (no installer rebuild is permitted this loop, and the environment is not a clean target for installation). The install path shares the same `AppSettings.Load()` default-materialization code path exercised in C3, but that equivalence is a code-analysis statement, not an executed test; the installer run itself remains unverified.

## Integration observations

- The persisted `settings.json` layout is deterministic: legacy keys + merged `Torrents` section; the fresh and migrated profiles compare byte-identical in the `Torrents` section.
- Reset/Restore-defaults is a dialog-working-copy reset persisted only on Save — observed and documented; the dialog reflects the persisted value on reopen.

## D-031 debt cross-check (PHASE 4)

AT-01 exercises none of the exact D-031 scenarios:
1. Real onDownloadComplete integration after seed-time expiry — NOT EXERCISED by AT-01.
2. Genuine multi-file full-swarm verification — NOT EXERCISED by AT-01 (AT-02 territory).
3. Live completion-outbox consumer integration — NOT EXERCISED by AT-01.
4. Remaining AT campaign legs (AT-02, AT-03, AT-05..AT-14) — unchanged.

No D-031 item is marked complete by this task.

## Regression battery (PHASE 6)

- Full suite: **863/863** (Passed! Failed: 0).
- Release build: **0 errors** (Release; cached, 1.55 s).
- Focused D-026/D-031/D-032 regression run (TorrentRecovery*, TorrentControlMarkers, MagnetMetadataProbeArtifactTests, TorrentGoldenOptionMapTests): **22/22** PASS.
- Production integrity: **17/17 tracked files byte-identical** to the task023 pinned baseline; sentinels **NONE** (recursive scan); test-fixture infohashes **NONE** in production.
- Working tree unchanged at 102 entries; disposable profiles only via `--test-mode --test-profile` (argvector verified per launch); both audit instances closed cleanly; no production aria2 pids touched; no Git operations; no installer rebuild.
