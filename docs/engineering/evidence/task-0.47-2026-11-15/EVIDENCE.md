# TASK 0.47 (Feature F6/A6, spec page 4 — "Five explicit warning triggers") - evidence (2026-11-15)

Release stays **NOT GO**. All verification ran inside a disposable `--test-mode --test-profile` profile (`C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ebba63a0e5b3409489935d4f0afd0850`, `gannet-task-0.47-f6-run1-2026-11-15`) against loopback fixture infrastructure only (fixture HTTP 127.0.0.1:41802, tracker 18999, v1 seeder 6977, hybrid seeder 6980). No production profile launched or written. Protected orphans 21064 / 28728 / 23384 never touched (re-verified alive). No Git operations. `dist\SetupGannet.exe` untouched.

## What shipped (Phases 1-5)
- **Core `TorrentWarningCopyHelper.cs` (new)** — central, zero spec-Core-UI drift:
  - `DhtOffWarning` = `"Turning off DHT also turns off UDP trackers, which many public torrents rely on. Magnets may stop finding peers."`
  - `RequireEncryptedPayloadWarning` = `"Peers without encryption support are skipped. Expect fewer peers and slower starts."`
  - `UnlimitedUploadWhileSeedingWarning` = `"Unlimited upload can slow your downloads. Consider capping it at about 70-80% of your line speed."`
  - `EngineRestartWarning` = `"Applying this restarts the torrent engine. Active torrents pause for a few seconds, then resume."`
  - `FormatDeleteUnselectedFilesWarning(int fileCount, string formattedSize)` with the page-4 singular/plural `file|files` copy.
  - Predicates: `ShouldShowDhtOffWarning(enableDht)` (== !enableDht), `ShouldShowRequireEncryptedPayloadWarning(mode)` (== mode == RequireEncryptedPayload), `ShouldShowUnlimitedUploadWhileSeedingWarning(seedGoal, overallUploadLimitBytes, perTorrentUploadLimitBytes)` (seedGoal != NoSeed && both caps == 0).
- **Shell UI (`SettingsDialog.xaml` / `.xaml.cs`):**
  - Three new TextBlocks wired per spec (collapsed by default): `TorrentDhtOffWarningText` directly below the Enable DHT row (Network and peers), `TorrentEncryptedPayloadWarningText` directly below the Encryption combo (Encryption), `TorrentUnlimitedUploadSeedingWarningText` directly below the Seeding goal combo (Seeding). Each carries the exact `AutomationProperties.AutomationId`, a `DialogHelperTextStyle` amber TextBlock, and `AutomationProperties.Name` == its exact `.Text`.
  - `TorrentEngineRestartBarText` now carries `x:Name` and is assigned the `EngineRestartWarning` constant programmatically (zero drift).
  - `RefreshTorrentWarningBanners()` re-evaluates all three live from the controls (fires on the three relevant TextChanged/SelectionChanged hooks + at end of `LoadTorrentWorking`; Reset flows re-enter `LoadTorrentWorking` and refresh).
- **Unit pins (+8)**: `TorrentWarningCopyHelperTests` — 5 exact spec-copy pins (incl. singular/plural), DHT predicate, all-3-modes encryption predicate, full unlimited-upload matrix (NoSeed hides; UntilRatio/ForMinutes/RatioOrMinutes/UntilStopped with 0/0 caps show; any positive overall or per-torrent cap hides; Reset-to-NoSeed hides). Suite **999/999** (was 991); build **0/0** incl. Installer; goldens unchanged.

## Phase 4 - live verification (disposable `ebba63a0e5b3409489935d4f0afd0850`)
Fixture infra relaunched + verified before the run (HTTP 41802, tracker 18999, v1 seeder 6977, hybrid seeder 6980); one BT job (hybrid v1+v2 fixture) was used to establish the F1 engine baseline (audit `engine-restart: spawn startup`, pid 20096) so TEST A's bar expectation could be observed (a fresh disposable profile has no baseline until an engine spawns — as previously noted with F1).

**TEST A - Live DHT-Off Warning Toggle & Reset - PASS.**
- Default (DHT on): `aid:TorrentDhtOffWarningText` NOT present in UIA (Collapsed).
- Unchecked Enable DHT (clicked checkbox directly — the DeskPet `toggle` action on this WPF checkbox is unreliable; click-to-toggle worked): `TorrentDhtOffWarningText` IMMEDIATELY appears with the exact spec text (UIA Name readback == the constant byte-for-byte) AND the F1 "Restart engine to apply" bar lights up (UIA find on `TorrentEngineRestartConfirmButton` succeeds; screenshot `gannet-0.47-testA-bar.png` with the exact amber spec copy). Evidence `gannet-0.47-testA-dhtoff4.png`, `gannet-0.47-testA-bar.png`.
- Individual `Reset Enable DHT`: Enable DHT re-checked; the warning collapses (UIA find no longer matches). `gannet-0.47-testA-reset.png`.

**TEST B - Live Encryption Warning Across 3 Modes - PASS.**
- Default `Allow legacy handshakes`: `TorrentEncryptedPayloadWarningText` hidden (UIA no match).
- Switched to `Require obfuscated handshake`: still hidden.
- Switched to `Require encrypted payload (RC4)`: the warning appears with the exact spec text (UIA Name readback byte-for-byte), rendered in amber directly below the combo (evidence `gannet-0.47-testB-warning3.png`).
- Individual `Reset Connection encryption`: reverts to `Allow legacy handshakes`; the warning hides again (UIA no match).

**TEST C - Live Unlimited-Upload-While-Seeding Warning - PASS.**
- Default (Seeding goal = `Don't seed`): `TorrentUnlimitedUploadSeedingWarningText` hidden.
- Seeding goal set to `Until I stop it` with both upload limits 0: the warning appears with the exact spec text (UIA Name readback byte-for-byte; renders below the combo, evidence `gannet-0.47-testC-warning3.png`).
- Entered `256` in `Overall upload limit (KB/s)`: the warning collapses IMMEDIATELY (live re-eval on TextChanged, UIA no match).
- Set it back to `0`: the warning re-appears immediately (UIA readback verified twice).
- Individual `Reset Seeding goal`: restores `Don't seed`; the warning collapses (UIA no match).

**TEST D - Test-harness cleanup & production integrity - PASS.**
- Disposable app closed; fixture HTTP/tracker/seeders stopped; `netstat` clean (two TIME_WAIT remnants); protected orphans 21064/28728/23384 ALIVE and untouched; BT job completed (State=3).
- Persisted settings UNCHANGED through the interactive session (Cancel-path works: EnableDht=true, EncryptionMode=0/legacy, SeedGoal=0, both upload limit bytes = 0).
- Production `%LOCALAPPDATA%\Gannet`: **13/17 byte-identical** vs `task023-prod-baseline.json` (4 changed = the same user-launch files unchanged since 2026-11-14); `test-run.json` sentinel absent; marker scan (`SECRET_TOKEN_037`, fixture names, profile hash, warning-text fragments) **NONE**; `dist\SetupGannet.exe` untouched; all 17 evidence PNGs carry valid `89 50 4E 47` magic; suite 999/999; build 0/0; no Git operations.

## Environment incidents (honest)
- The `toggle` action on this WPF CheckBox (deskpet Tier5_KeyboardNav family) fails to flip it (the same mnemonic family that derailed the `select` on the Encryption ComboBox); both were driven by a raw checkbox click / ListItem click respectively. No product defect.
- The byte-for-byte clipboard readbacks of the warning constants were possible only because each banner's `AutomationProperties.Name` is kept equal to its `.Text` exactly — UIA reads the live value on every state change.
- The warning elements live directly beneath their associated controls and are realized/exposed to UIA on demand (`bring_into_view`); when collapsed they are entirely absent from the UIA tree (spec-correct).

## AT-11 status after TASK 0.47
Unchanged (Live 0.38, Engine-restart 0.42, New-torrents 0.43, storage 0.44 all PASS/VERIFIED). F6 touches no AT-11 scope.
