# HANDOFF - TASK 0.37: Formal Live Re-Verification & Closure of AT-13 (File-Collision & Delete-Semantics Safety) and AT-14 (Hostile MetaInfo, RPC Hardening, DPAPI Passkey Protection & Swarm Descriptor Redaction)

Date: 2026-11-15 - Executor: OpenCode - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: in-scope edits only (Shell `ConfirmDeleteDialog.cs`, Core.Tests `TorrentDescriptorHygieneTests.cs` new, docs). No production-profile launch (all live tests used `--test-mode --test-profile` with verified sentinels); no Git operations; no installer rebuild; no production writes. All test launches targeted disposable profiles under `%TEMP%\Gannet-TestRuns\`. Production spot-check: **13/17 tracked files byte-identical** vs `task023-prod-baseline.json`; 4 files (`downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`) retain the recorded 2026-11-14 21:49-22:10 local mtimes (user-side app-launch pattern; **zero task-0.37 markers** - scanned); sentinels **NONE**; fixture infohashes 0 hits (incl. new `c347b2af`/`a10da131`); orphans 21064/28728/23384 **ALIVE and untouched**; installer untouched. Build **0 errors / 0 warnings**; suite **924/924** (Release net8.0).

Requirement (Gemini Architectural Roadmap, TASK 0.37):
- **Phase 1 - Repository recon (AT-13 & AT-14 remaining gaps):** confirm the two PARTIAL marks (AT-13 fresh live re-run blocked previously by UI-automation limits since resolved via D-037 + matured DeskPet+UIA harness; AT-14 never re-run after D-027/D-028/D-029/D-030 shipped).
- **Phase 2 - Code audit & hardening (if any gap remains):** AT-13 pre-existing file preservation + delete-confirmation semantics - verify `ConfirmDeleteDialog` AutomationProperties.Name/AutomationId for the removal-only / delete-from-disk / Cancel legs, and verify pre-existing user files remain 100% byte-identical (MD5/SHA256) in collision/cancel/remove/delete scenarios. AT-14 swarm-descriptor passkey hygiene: inspect how cached/persisted `.torrent` copies are handled, verify D-027 protections incl. stores/backups/logs/journals carry no plaintext tracker passkeys / `rpc-secret` tokens, and settle the note "swarm descriptor copies still carry announce-list verbatim" (scrub announce/announce-list, or verify & document the exact D-027 boundary - **info dict NEVER altered**).
- **Phase 3 - Automated unit test suite verification:** all existing AT-13 (54/54) and AT-14 security/hardening unit tests pass with 0 warnings / 0 errors; extend pins if .torrent scrubbing or UIA tags were added.
- **Phase 4 - Live DeskPet verification protocol (disposable profile only):** TEST A (pre-existing file byte-identity guard), TEST B (ConfirmDeleteDialog UIA matrix: Cancel / remove-only / armed delete), TEST C (hostile .torrent metainfo refusals), TEST D (loopback RPC secret & process inspection), TEST E (DPAPI passkey protection & log redaction across restart, incl. relaunch announce), TEST F (production integrity & sentinel scan). Fresh disposable profile `gannet-task-0.37-at13-at14-2026-11-15`.
- **Phase 5 - Documentation updates & continuous loop return:** RELEASE-CHECKLIST (AT-13/AT-14 -> PASS/VERIFIED), TEST-RESULTS / DEFECT-REGISTER / REQUIREMENTS-TRACEABILITY, HANDOFF-task-0.37.md, evidence folder, completion report to Gemini, keep OpenCode standing by.

Requirement sources: AT-13 (file-collision & delete-semantics safety); AT-14 (hostile metainfo, RPC hardening, DPAPI passkey protection, swarm descriptor redaction); DEFECT-REGISTER D-027, D-028, D-029, D-030.

## 1. What was delivered, honestly

### Phase 2 - Code audit & hardening (two small, safe changes)

1. **`ConfirmDeleteDialog.cs` - deterministic accessibility contract.** Previously the dialog and both buttons had no AutomationIds (the live UIA matrix had to click blind). Added:
   - dialog: `AutomationProperties.AutomationId = "ConfirmDeleteDialog"` + `Name = "Delete file from disk"`;
   - safe **No** button: `AutomationId = "ConfirmDeleteNo"`, `Name = "No"`, tooltip "Close with zero action (safe)", `IsCancel = true` (Escape closes cleanly, zero action);
   - destructive **Yes** button: `AutomationId = "ConfirmDeleteYes"`, `Name = "Yes"`, tooltip "Permanently delete the downloaded file(s) and remove them from the list".
   Visible text, colors, keyboard defaults and `IsCancel` semantics unchanged (D-037's crash class was already fixed in TASK 0.35 and re-verified live).
2. **BEP 12 boundary pinned at unit level** (`TorrentDescriptorHygieneTests.cs`, new, 3 facts): `infohash` is SHA-1 of the bencoded **info dict**; `announce` / `announce-list` live **outside** the info dict. Assertions: (a) with announce+announce-list present vs. scrubbed, `TorrentPreview.Parse` reports the identical `InfoHashHex`/Name/TotalSize/Private; (b) direct bencode infohash of the identical info dict equals the parsed hash (the info dict bytes are exactly what aria2 hashes); (c) `announce-list` tier order and intra-tier order round-trip verbatim through the parser (BEP 12 contract; D-010 relies on this).

**Decision recorded:** Gannet does NOT scrub `announce`/`announce-list` from descriptors (the AT-14 note "swarm descriptor copies still carry announce-list verbatim" stays true by design, and IS the D-027/D-029 boundary): aria2 requires the full metainfo to announce to the swarm and to re-add the descriptor on resume; at rest the descriptor is whole-file DPAPI ciphertext (`gannet-descriptor-v1:` + migration from legacy plaintext, TASK 0.16), so the passkey never touches disk in cleartext regardless of the announce URLs inside; verifying or documenting (never altering `info`) satisfies the boundary. If a future task wants genuine "trackers never persist metainfo" semantics, it needs a redesign of the resume path (re-inject decrypted announce from the DPAPI store at re-add) and belongs to v1.1.

### Phase 3 - Unit suite
All AT-13 (54/54) and AT-14 security/hardening unit tests pass with **0 warnings / 0 errors**; the new hygiene tests (3 facts) extend the suite to **924/924**. Suite composition now 909 (0.36) + 12 AT-07 facts (0.36) + 3 hygiene facts.

### Phase 4 - Live DeskPet verification (disposable profile `533f365879ad4ce79f89200ff80a862e`)

TEST A - **PASS.** Sentinel pinned (`f95d2547…`); collision auto-rename; enable-time destructive-arm refusal with exact diagnostic; remove-only byte-identical; arm-confirmation Cancel zero-action; all hash checks match.
TEST B - **PASS.** Escape-IsCancel regression (D-037) verified; "No"-click via `aid:ConfirmDeleteNo`; remove-only; armed-delete via `aid:ConfirmDeleteYes` (row+payload gone, remove-only rows' files unaffected).
TEST C - **PASS.** Over-limit 4,718,849 B descriptor refused; traversal member refused (scan: 0 artifacts); reserved `CON` refused; zero-piece descriptor refused at `aria2.addTorrent` (HTTP 400 -> row Error; no partial; no crash).
TEST D - **PASS.** Engine cmdline loopback-only; `--rpc-listen-all=false`; random 32-hex per-session `--rpc-secret`; netstat bind 127.0.0.1 only; unauthenticated / wrong-secret `aria2.getVersion` -> HTTP 400; correct secret -> 1.37.0 BT.
TEST E - **PASS.** Two new passkey fixtures (`gannet-at14-passkey-auth.torrent` infohash `c347b2af`, `gannet-at14-passkey-two.torrent` infohash `a10da131`; auth tracker 18998 on `local_tracker_auth.py`, passkey `SECRET_TOKEN_037`). Row ran mid-flight (~6 s) and the app was closed gracefully; full recursive raw-byte scan of the disposable profile for `SECRET_TOKEN_037` -> **0 hits**; relaunch -> row restored deterministically (State=2 Paused/Resumable; `aria2gid` preserved); Resume re-added the DPAPI-decrypted descriptor; **the auth tracker accepted the post-restart announce** (`07:38:58 … a10da131 … left=65536 event=started`); payload downloaded, **SHA256 == fixture** (`4f8955c8…`) -> row Completed; post-cycle re-scan 0 hits.
TEST F - **PASS.** Production 13/17 byte-identical; the 4 user-launch files unchanged since 2026-11-14 21:49-22:10 with zero task-0.37 markers; sentinels NONE; fixture infohashes 0 hits (incl. the two new hashes); orphans 21064/28728/23384 untouched; installer untouched; isolated ACLs unmodified; disposable ACLs never touched (icacls never used this task); all isolated dirs intact under `%TEMP%\Gannet-TestRuns\533f…`.

### Honest incidents (all recorded, none hidden)
1. The disposable app exited cleanly twice mid-audit (no telemetry, no dumps, no WER) - same pattern as TASK 0.36's pid 28072; **rows restored deterministically across relaunch** (Completed rows adopted/restored; the mid-flight BT row restored resumable with progress intact).
2. Loopback seeder processes occasionally exit silently (observed twice this session); relaunching with `--check-integrity=true` recovered the swarm; the magnet metadata probe completed in the background and cached the descriptor (`5ac76ae2…`, DPAPI-verified) at 07:17:04 after which the magnet flow resolved instantly.
3. The auth tracker also died silently at 07:37 and was restarted (pid 22084); announce verified against the live tracker.
4. A same-infohash re-add with "Rename" produced **Error "Duplicate torrent: the same infohash is already in the list"** (D-034 guard) - designed behaviour; the armed-delete and restart legs used the distinct second fixture instead.
5. `settings.json` BT knob `Torrents.OverallDownloadLimitBytes=4096` does not visibly throttle aria2 1.37 (`aria2.getOption` reads back empty for that option); the mid-flight hold was implemented seeder-side (`--max-upload-limit=4096`). Noted honestly; does not affect any AT-13/AT-14 claim.
6. Multi-torrent member base names collide with the single-fixture job's 0-byte partial in a shared directory (carried from 0.36: engine refuses with errorCode 13) - use per-fixture roots; not a defect.
7. UIA times out on heavy magnet dialogs ("UIA Timeout"/empty tree); those legs used visual grounding / raw coordinates; every action and its verification is captured in evidence PNGs.

## 2. Code changes (suite 924/924; build 0/0)

- `ConfirmDeleteDialog.cs` (Shell): accessibility ids + tooltips for the dialog and both buttons (no behavior change).
- `TorrentDescriptorHygieneTests.cs` (Tests, new): 3 BEP 12 / infohash-stability facts.
- Docs: RELEASE-CHECKLIST (AT-13/AT-14 -> PASS/VERIFIED), TEST-RESULTS (0.37 block), DEFECT-REGISTER (D-043 addendum), REQUIREMENTS-TRACEABILITY, ROADMAP, this file, `evidence/task-0.37-2026-11-15/` (EVIDENCE.md, `tracker-auth-0.37-excerpt.txt`, `production-integrity.txt`, 10 non-blank PNGs, all > 9 KB).

## 3. Isolation & integrity
Same control posture as 0.36: disposable profile created/destroyed through the harness; sentinel validated at each launch (`test-run.json`, schema 1, runId 32 hex); production byte-identical spot-check held every launch; fixture infohashes 0 hits in production; orphans untouched; installer untouched; no Git operations; no production writes; no ACL changes.

## 4. Release gates and what remains (NOT GO)
Release stays **NOT GO**: AT-01 install leg not run; AT-11 blocked; AT-15 not run. AT-13 -> PASS/VERIFIED; AT-14 -> PASS/VERIFIED. AT-06 remains PASS/VERIFIED. AT-07/AT-12 PASS/VERIFIED (TASK 0.36). AT-11 NOT TESTED/BLOCKED. D-043 records the closure verification. Suite 924/924 holds.

## 5. For the reviewer (Gemini)
Claims to re-accept (see report): AT-13 PASS/VERIFIED; AT-14 PASS/VERIFIED; confirmation of the honest limits & privilege notes above; suite 924/924; build 0 warnings/0 errors; production 13/17; sentinels NONE; installer untouched; zero Git operations; all launches `--test-mode --test-profile` only; zero plaintext passkeys anywhere in the disposable profile; auth-tracker announce verified end-to-end across restart.
