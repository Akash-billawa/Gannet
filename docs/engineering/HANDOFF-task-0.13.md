# HANDOFF - TASK 0.13: Gannet v1 Formal Acceptance Campaign (AT-01..AT-14)

Date: 2026-11-13 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Objective: execute the spec's formal acceptance tests and establish which requirements pass, fail, or remain unverified.
**No fixes were implemented. No AT was started by any other agent. No git operations. No installer rebuild. R-01 not actioned.**

---

## 1. Overall v1 acceptance disposition

**PARTIAL - v1 is NOT release-ready.** No acceptance gate is fully passed.

| Result | Count | Tests |
|---|---|---|
| PASS | 5 | AT-02, AT-03, AT-05, AT-08, AT-09 |
| PARTIAL | 8 | AT-01, AT-04, AT-06, AT-07, AT-10, AT-12, AT-13, AT-14 |
| NOT TESTED / BLOCKED | 1 | AT-11 |

The release decision stays **NOT GO**.

## 2. AT-01..AT-14 result matrix

| AT | Requirement | Verdict | Key evidence |
|---|---|---|---|
| AT-01 | Default profile backward-compatible | **PARTIAL** | Golden maps pass (786/786). App: "Restore torrent defaults" reverted an edited Seeding goal (UntilRatio -> NoSeed) in an isolated profile. Pre-torrent-profile migration leg not executable on this host. |
| AT-02 | Magnet probe downloads metadata only | **PASS** | Both approved magnets probed; metadata cached per infohash in the profile metadata root; **zero payload files**; file list populated; no tracker keys in the probe map. |
| AT-03 | Changing input cannot show stale file rows | **PASS** | Probe A (dead tracker) replaced mid-flight by magnet B; A's rows cleared, only B selectable; delayed A response (tracker 18901 announce 19:35:36) produced no A rows, no payload, no crash. |
| AT-04 | Probe watchdog and retry timing | **PARTIAL** | 45 s hint and 300 s hard cancel verified live (correct text, probe force-removed). Missing: peer/DHT counters (not implemented), fake clock (none exists), and Retry does not return the dialog to the waiting state (**D-023**). |
| AT-05 | No payload before a valid selection and Start | **PASS** | Empty selection -> Start disabled; selection -> enabled; auto-start off by default; auto-start below limit fires; above limit (0) does not; row records indices `[1]` and the user's target dir. |
| AT-06 | Duplicate infohash across all states | **PARTIAL** | Completed / Paused / Error rows refuse a second payload (Start disabled); Cancelled rows are re-addable; detection survives restart. Queued/Running not exercised live; duplicate actions not surfaced; blocked Start shows no reason (**D-011**, **D-024**). |
| AT-07 | Filesystem and free-space preflight | **PARTIAL** | Free space refused with the exact byte math; reserved name `CON`, illegal char, traversal all refused with honest diagnostics and nothing created. NOT TESTED: missing/unwritable folder, FAT32 >= 4 GiB (no FAT32 volume), >259-char path (no rule - **D-025**). |
| AT-08 | Private .torrent cannot receive public tracker overrides | **PASS** | Fresh profile with global fallback+excluded trackers: Private marking, no `bt-tracker`/`bt-exclude-tracker`, DHT/PEX/LPD suppressed for the row, payload hash == fixture, no contact with injected hosts. Network-level DHT/PEX/LPD observation **NOT VERIFIED** (carried S-005 limitation). |
| AT-09 | Private magnet is safe after metadata resolves | **PASS** | Fresh profile, global DHT/PEX/LPD ON: probe carried only the magnet tracker; after the flag resolved the payload job got no tracker additions, DHT/PEX/LPD suppressed, hash == fixture, `IsPrivateTorrent=true` persisted. Network-level observation **NOT VERIFIED**. |
| AT-10 | Fallback/excluded tracker tiers deterministic | **PARTIAL** | Duplicates removed on save (verified in `settings.json`); the tracker validator's field-level error path could not be reached through the UI (multi-line box not writable by the harness) -> malformed rejection NOT TESTED in-app; `tellStatus announceList` tier order NOT VERIFIED (engine secret not reachable). |
| AT-11 | Each apply scope behaves as labelled | **NOT TESTED / BLOCKED** | No runtime Live / New-torrents / Restart-torrent / Engine-restart flows exist in this build. |
| AT-12 | All seeding modes and completion events are distinct | **PARTIAL** | Mode -> option pairs pinned in code + unit (NoSeed omits both; UntilRatio `seed-ratio`+`seed-time=0`; ForMinutes `seed-time`+`seed-ratio=0.0`; RatioOrMinutes both; UntilStopped `seed-ratio=0.0`+`seed-time=0`); event ordering previously verified on the real app. Mode matrix, time-only and 0-byte cases NOT TESTED in this campaign. |
| AT-13 | Delete-unselected-files is guarded and explicit | **PARTIAL** | Guard unit-covered (54/54 focused) and app-verified in TASK 0.10. This campaign could not arm the option (checkbox not toggleable by the harness), so no fresh app-level refusal run; the planted pre-existing file stayed byte-identical (`CDB47DAACA3FFB...`). Formal PASS needs a fresh app-level re-run. |
| AT-14 | Untrusted input, RPC and logs are contained | **PARTIAL** | 4 MiB preview cap honoured (4.7 MB descriptor -> "0 files"); 150-file list rendered bounded; traversal/reserved/illegal names refused; RPC loopback-only with a random per-session secret; options submitted as a JSON-RPC map (no shell string). **Finding:** tracker passkey persisted verbatim in `downloads.json`/`.bak`/`settings.json` (**D-027**); settings-export redaction path not implemented -> NOT TESTED. |

Full per-test detail (setup, steps, expected vs actual, evidence paths, timestamps): `TEST-RESULTS.md` -> "TASK 0.13" section.
Screenshots: `docs/engineering/evidence/v1-acceptance-2026-11-13/AT-xx/`.

## 3. Evidence for every individual test

- **Isolation:** 14 fresh disposable profiles (`%TEMP%\Gannet-TestRuns\<32-hex>\`, harness `gannet-task-0.13-acceptance`), each with a valid sentinel, dedicated downloads/journal/metadata-cache/session/log/evidence roots, and its own `settings.json`. Every launch: `--test-mode --test-profile <absolute path>`.
- **Fixtures (loopback only):** tracker 127.0.0.1:18999 (+ a second tracker on 18901 used only for the delayed-response case), fixture HTTP server 127.0.0.1:41802 (read-only over `torrent-testing\fixtures`), local aria2 seeders for the private / public-single / multitier / multi fixtures, plus campaign fixtures generated for this campaign: `gannet-at14-reserved-name`, `gannet-at14-illegal-chars`, `gannet-at14-traversal`, `gannet-at14-bidi-name`, `gannet-at14-many-files` (150 files), `gannet-at14-over-limit-metadata` (4.7 MB), `gannet-at12-empty` (0 bytes). No real tracker, no credentials, no host firewall change, no Internet dependency for any assertion.
- **Hashes:** every payload compared against the fixture source SHA-256 (`AA3019A6...` private 64 KB, `E0749AC9...` public 600 KB); pre-existing planted files re-hashed after their scenarios.
- **DeskPet UI:** 21 screenshots in the campaign evidence folder (probe states, 45 s hint, 300 s timeout, duplicate dialog, free-space block, over-limit metadata, pre-existing-file scenario) plus the TASK 0.12 private-torrent/private-magnet screenshots reused for AT-08/AT-09.

## 4. AT-08 and AT-09 reassessment (explicit)

Both were re-assessed against the **complete** formal criteria, not the earlier focused S-005 evidence.

**AT-08 (private .torrent):** loaded a `.torrent` whose info dict has `private=1` in a profile where global fallback (`https://at08-fallback...`, `udp://at08-fallback2...`) and excluded (`udp://at08-excluded...`) trackers are configured, and every peer-discovery control is ON. Result: the dialog marks the torrent **Private**; the payload job carries **no** `bt-tracker` / `bt-exclude-tracker` (single emission gate in `TorrentOptionBuilder`, golden-pinned) and forces `enable-dht=false`, `enable-dht6=false`, `enable-peer-exchange=false`, `bt-enable-lpd=false`; the download completed through the torrent's own tracker with the payload hash equal to the fixture; no injected host was ever contacted; no preset/bulk path can reach the gate. The "tracker override is locked" clause holds **by construction** - this build has no per-torrent tracker override control (global boxes are labelled "only public torrents"). **Network-level DHT/PEX/LPD observation remains NOT VERIFIED** (no loopback wiretap permitted).

**AT-09 (private magnet):** probed a private magnet with global DHT/PEX/LPD ON. The probe carried **only** the magnet-provided tracker (no Gannet fallback injected - pinned by unit test and the probe option map), and the UI distinguished the probe phase ("magnet · fetching file list · aria2c") from the payload phase (amber private notice + file list). After the private flag arrived, the payload job was created with no tracker additions and with DHT/PEX/LPD suppressed; the payload hash equalled the fixture and the row persisted `IsPrivateTorrent=true` with the infohash. **Network-level DHT/PEX/LPD observation remains NOT VERIFIED.**

## 5. Release build and full-suite results

```
dotnet build -c Release   -> 0 Warning(s), 0 Error(s)
dotnet test  (net8.0)     -> Passed!  Failed: 0, Passed: 786, Skipped: 0 (58 s)
```
Focused run (option builder + golden maps + destructive guard + probe + descriptor store): **54/54 passed**.
A successful build/suite is **not** treated as acceptance evidence; every AT verdict above rests on the application-level run (or is explicitly marked NOT TESTED / code-audit).

## 6. Production-isolation checks (before and after)

| Check | Before | After |
|---|---|---|
| `%LOCALAPPDATA%\Gannet` newest mtime | 17:05:41 (pre-campaign) | 17:05:41 (unchanged; campaign ran 19:2x-21:04) |
| `com.gannet.host.json` | `677876B9...` | `677876B9...` (unchanged) |
| `com.gannet.host.firefox.json` | `206B35A3...` | `206B35A3...` (unchanged) |
| Real `Downloads` newest | 16:36:55 (user workbook) | unchanged |
| `HKCU\...\Run\Gannet` | installed production exe | unchanged |
| Fixture files inside prod profile | none | none |
| Gannet test processes | none running | none running |

Production engine, registry, autostart and browser manifests were never written by this campaign. Nothing was restored or rewritten (per instruction).

## 7. Failures, residual risks, new defects

**New defects filed (no fixes applied):**
- **D-023 (P2)** - after a 300 s probe hard cancel, `Retry` starts a new engine probe (new GID, status `active`) but the dialog stays in the terminal error state; the old job then reports aria2 `errorCode 12` ("InfoHash ... is already registered").
- **D-024 (P2)** - a preflight/duplicate block disables `Start Download` with **no visible reason** (the diagnostic is only written on a Start click that can no longer happen).
- **D-025 (P2)** - no 259-character path rule/warning in the torrent preflight (spec requires one).
- **D-026 (P2)** - preflight-refused rows are restored as **Paused** after restart, and the resulting incomplete-recovery gate refuses new torrent payloads ("Startup recovery is incomplete ...").
- **D-027 (P2)** - tracker passkeys persisted verbatim in row URL / URL history (AT-14 criterion not met); `SecretProtector` only protects stored passwords.

**Residual risks / environment notes (not app defects):** the public fixture seeder and the fixture HTTP server each exited during the campaign (restarted in place); the app's engine replacement seen in profiles is the documented D-020 orphan cleanup, not a crash; the harness could not write into the multi-line tracker box nor toggle the destructive-option checkbox (UI automation limits, recorded as NOT TESTED legs rather than failures).

**Open items unchanged:** D-011 (duplicate UI actions), S-004 (passkey redaction, evidence strengthened by D-027), R-01 (external process attribution - not investigated), S-008/S-009 (dependency scan / secret scan - not part of this campaign).

## 8. Updated release-blocker list

1. **AT-11 apply scopes** - not implemented in v1 (blocker for the acceptance gate, tracked as a build gap).
2. **AT-04** - no peer/DHT counters; probe retry does not restore the waiting state (D-023).
3. **AT-06** - duplicate actions ("Open folder / Add trackers / Download again") not surfaced; blocked Start unexplained (D-024).
4. **AT-07** - no 259-char path warning (D-025); FAT32/unwritable-folder legs unverified.
5. **AT-13** - fresh app-level destructive-option refusal re-run still required (harness could not arm it).
6. **AT-10** - malformed tracker rejection not reachable in-app; announce-list tier order unverified.
7. **AT-14** - tracker passkey persisted verbatim (D-027); settings-export redaction path absent.
8. **AT-12 / AT-01** - mode matrix, 0-byte torrent, pre-torrent-profile migration legs unverified.
9. Pre-existing: D-010 (announce-list exclusion ordering), D-011, R-01, S-008, S-009.

## 9. Documentation files changed (this task)

- `docs/engineering/TEST-RESULTS.md` - new "TASK 0.13" section (AT-01..AT-14 table, build/suite, defects, isolation).
- `docs/engineering/TEST-ISOLATION.md` - TASK 0.13 campaign isolation appendix.
- `docs/engineering/REQUIREMENTS-TRACEABILITY.md` - TASK 0.13 addendum (verdicts, AT-08/09 reassessment, new defects, not-tested list).
- `docs/engineering/RELEASE-CHECKLIST.md` - AT gate table replaced with campaign verdicts; campaign bullet; suite reference; release decision restated.
- `docs/engineering/ROADMAP.md` - v1 row (acceptance campaign executed, not release-ready) + TASK 0.13 paragraph.
- `docs/engineering/DEFECT-REGISTER.md` - D-023..D-027 filed.
- `docs/engineering/SECURITY-REGISTER.md` - S-004 evidence strengthened (AT-14 passkey persistence).
- `docs/engineering/HANDOFF-task-0.13.md` - this file.
- `docs/engineering/evidence/v1-acceptance-2026-11-13/` - campaign evidence (21 screenshots, per-AT folders).

**Source code changed: none** (this was a verification-only task).

## 10. Confirmation: no fixes implemented during the campaign

No product source file was modified. The only writes were to `docs/engineering/**` (registers, this handoff, evidence folder) and to **isolated test profiles** under `%TEMP%\Gannet-TestRuns\` plus disposable fixture files under `%TEMP%\opencode\torrent-testing\`.

## 11. Confirmation: R-01 not actioned

R-01 (unattributed external Gannet process that rewrote `settings.json` / `store-audit.log` earlier on 2026-11-13) was **not** investigated, attributed, reproduced, or repaired. The pre-campaign prod mtimes (17:05:41) and the post-campaign mtimes (17:05:41) are identical, i.e. this campaign neither caused nor changed it.

## 12. Confirmation: no installer rebuild, no git operations, no commits

No `dist\`/installer artifact was produced or modified. No `git` command was executed at any point of this task (no add/commit/checkout/branch/tag/stash/push). The working tree remains exactly as it was handed over, plus the documentation/evidence files listed in section 9.

---

## What is asked of you

1. Review the campaign (this file, `TEST-RESULTS.md` TASK 0.13 section, `docs/engineering/evidence/v1-acceptance-2026-11-13/`).
2. Decide the smallest next engineering task. The natural candidates, in order of release impact: **(a)** implement the missing apply-scope / engine-restart flows (AT-11), **(b)** fix the probe retry + preflight diagnostics (D-023, D-024) and the 259-char path warning (D-025), **(c)** implement tracker-token redaction on persisted outputs (D-027) and re-run AT-13/AT-14 application-level, **(d)** close the remaining NOT TESTED legs (FAT32/unwritable folder, AT-12 mode matrix + 0-byte torrent, AT-10 malformed tracker rejection, AT-01 migration).
3. Note the constraint set observed here: **AT-01..AT-14 remain the campaign of record; the v1 acceptance gate is NOT passed and v1 must not ship.** No defect was closed by this campaign, and no fix was applied.
