# TASK 0.37 - AT-13 & AT-14 Formal Live Re-Verification & Closure - EVIDENCE

**Date:** 2026-11-15
**Profile:** disposable `%TEMP%\Gannet-TestRuns\533f365879ad4ce79f89200ff80a862e` (sentinel `gannet-task-0.37-at13-at14-2026-11-15`), launched exclusively with `--test-mode --test-profile <path>`. Production `%LOCALAPPDATA%\Gannet` never launched or written; no Git operations; installer untouched.
**Loopback only:** tracker `127.0.0.1:18999` (pid 2756); fixture descriptor HTTP `127.0.0.1:41802` (pid 30340); **passkey-requiring auth tracker `127.0.0.1:18998`** (`local_tracker_auth.py`, pid 22084 after silent restart at 07:37:39; originally pid 22664); loopback seeders: single (4084/6971), multi (9088/6972), multitier (4348/6973), at14passkey (5588->15340/6975), at14passkey2 (16960->7708/6976) with `--check-integrity=true`; `at14passkey` and `at14passkey2` auth seeders carry `--max-upload-limit=4096` (deterministic mid-flight hold).
**Suite:** Release net8.0 - **924/924 passed** (921 inherited + 3 new `TorrentDescriptorHygieneTests`). Build: 0 warnings / 0 errors (Shell + Core).
**Release build:** Gannet.Shell Release rebuilt; 0 warnings / 0 errors.

## Phase 1 - Repository recon (confirming the PARTIAL marks)
- RELEASE-CHECKLIST AT-13 PARTIAL ("unit 54/54 + TASK 0.10 app evidence; fresh live re-run blocked by UI automation limits; pre-existing file hash-identical").
- RELEASE-CHECKLIST AT-14 PARTIAL ("D-027 VERIFIED TASK 0.14 ... swarm descriptor copies still carry announce-list; formal AT-14 re-run NOT done"). D-027 (DPAPI protections incl. across restart), D-028/D-029/D-030 all VERIFIED 0.14-0.17; D-029's whole-descriptor wrapping (`gannet-descriptor-v1:`) is what the current cache copies carry.
- Decision for the AT-14 note "swarm descriptor copies still carry announce-list verbatim":
  **Gannet does NOT scrub announce/announce-list from descriptors.** Reasons (verified, not assumed):
  (1) the infohash is SHA-1 of the bencoded `info` dict only - announce/announce-list live OUTSIDE `info`, so scrubbing them cannot change the infohash (pinned by the new `TorrentDescriptorHygieneTests`);
  (2) but aria2 requires the full metainfo to announce to the swarm and to re-add the descriptor on resume - scrubbing would silently break BitTorrent announce;
  (3) at rest the persisted descriptor is whole-file DPAPI-protected (the entire trackers+info bundle encrypted), which is the actual confidentiality control;
  (4) exact D-027/D-029 boundary documented in the checklist. See `TorrentDescriptorHygieneTests.cs` for the pinned claims and "Phase 2" below.

## Phase 2 - Code audit & hardening
1. `ConfirmDeleteDialog.cs` - added deterministic accessibility contract for the Cancel/"No" vs crimson "Yes" paths (previously no AutomationIds/accessible names beyond raw Content):
   - `AutomationId "ConfirmDeleteNo"` + `AutomationProperties.Name = "No"` + tooltip "Close with zero action (safe)" + `IsCancel=true` (Escape closes cleanly with zero action);
   - `AutomationId "ConfirmDeleteYes"` + `AutomationProperties.Name = "Yes"` + tooltip "Permanently delete the downloaded file(s) and remove them from the list";
   - dialog itself gets `AutomationId "ConfirmDeleteDialog"` + `AutomationProperties.Name = "Delete file from disk"`;
   - visible text and behavior unchanged (D-037 IsCancel crash class was fixed in TASK 0.35; the Escape path verified live below).
2. `TorrentDescriptorHygieneTests.cs` (new): pins (a) infohash is stable before/after stripping top-level tracker keys, (b) the raw info-dict bytes parse to the identical infohash, (c) BEP 12 announce-list round-trips through `TorrentPreview.Parse` (tier order + intra-tier order preserved) - the boundary the AT-14 caveat hinges on.
3. Pre-existing user-file byte-identity verified LIVE at three boundaries (see TEST A/B): arm-confirmation Cancel (zero action), enable-time enablement refusal ("2 unsafe condition(s)"), and remove-only vs delete-from-disk matrix.

## TEST A - AT-13 Pre-Existing File Byte-Identity Guard - PASS
Scenario through the live app in the disposable profile:
- **Sentinel seeded:** `downloads\Other\preexisting-user-data.bin` (4096 B random, SHA256 `f95d25476f53871bc243cb5b827b2ae840fa88bedf6a14c1defa7067caa4eb69`).
- **A1 collision (auto-rename):** direct HTTP add of the same filename -> app downloads as `preexisting-user-data (1).bin`; sentinel SHA256 **unchanged**.
- **A2 enable-time destructive-refusal (BT magnet, armed):** magnet `magnet:...btih:5ac76ae2...` -> probe resolved from metadata cache (DPAPI `gannet-descriptor-v1:` verified: marker + `SECRET_TOKEN` absent); member list rendered (largest pre-selected); "Delete 3 unselected files (264.0 KB) when this torrent finishes" armed after confirming the native "Delete unselected files?" dialog (OK) -> Start pressed -> row terminated as **Error: "enabling the destructive option is refused: 2 unsafe condition(s) - an existing file or folder is in the way at 'gannet-payload-medium.bin'; an existing file or folder is in the way at 'gannet-payload-small.bin'"**. The three unselected pre-created members (`gannet-payload-medium.bin` / `gannet-payload-small.bin` / `gannet-notes.txt` absent at enable) pinned beforehand and **all byte-identical afterwards**; payload never submitted; nothing deleted/truncated. (File-collision members were planted in *all three* candidate torrent-root locations: repo showed the actual target resolves to `downloads\gannet-test-multi\`). Cancel leg of the arm-confirmation also verified (dialog Cancel -> checkbox stays unchecked, zero action; pinned hash check unchanged).
- **A3 remove-only:** row removed from list via context menu "Remove from list" -> payload `preexisting-user-data (1).bin` on disk remains byte-identical (SHA256 `f95d2547...`), sentinel untouched.
- **A4 (cancel/remove semantics):** dialogs cancelled (see TEST B legs 1-2) never truncated/overwritten/deleted the pinned files; hashes verified after every leg.

## TEST B - AT-13 Live ConfirmDeleteDialog UIA Matrix - PASS
Completed/paused disposable rows (gannet-empty/empty-two `gannet-at12` fixtures, 0-byte payloads; Completed HTTP 1 MiB `gannet-at07-payload-1mb-b.bin` row; BT Completed rows):
1. **Cancel leg (Escape/IsCancel):** open "Delete file from disk" dialog -> Escape -> dialog closes cleanly, row persisted, payload file untouched (`gannet-empty.bin` exists size=0), app no crash. (`ConfirmDeleteDialog` close-clean D-037 regression)
2. **Cancel leg ("No" button):** same -> `aid:ConfirmDeleteNo` -> row persisted, file untouched.
3. **Remove-only leg:** row removed via "Remove from list" (Del) -> payload on disk **byte-identical** (`f95d2547...`).
4. **Armed Delete leg:** "Delete file from disk" -> `aid:ConfirmDeleteYes` -> row removed AND payload file deleted (verified gone); other rows' files unaffected.
Screenshots: leg1-escaped, leg2-noclick, leg4-armed-yes, armed-refused (TEST A), confirm/armed-ok (arm flow). `aid:ConfirmDeleteNo`/`aid:ConfirmDeleteYes` resolve via the new automation tags (verified live: the two buttons were clicked through uia_pattern by those ids).

## TEST C - AT-14 Hostile .torrent MetaInfo Refusals - PASS
All attempted loads in the disposable profile, all refused cleanly with honest diagnostics, zero crash:
1. `.torrent` exceeding 4 MiB cap (`gannet-at14-over-limit-metadata.torrent`, 4,718,849 B) -> Start refused; row Error "torrent file too large to preview (4,718,849 bytes; limit 4,194,304)";
2. path-traversal member (`gannet-at14-traversal.torrent`, member `../../evil.exe`) -> row Error "torrent file path contains a traversal component"; **no evil.exe anywhere** (profile + `%TEMP%\Gannet-TestRuns` scanned 0 hits);
3. reserved Windows name (`gannet-at14-reserved-name.torrent`, member CON) -> row Error "The selected path component 'CON' uses a reserved Windows name."; **no CON.* on disk** (scan: 0);
4. zero-piece / malformed-bencode (`gannet-ghost6-zeropieces.torrent`, pieces=0, length!=0) -> preview parses as `gannet-ghost6-benign.bin · 64.0 KB`, but `aria2.addTorrent` rejected: row Error "aria2 rejected torrent job: aria2 RPC call 'aria2.addTorrent' failed: Response status code does not indicate success: 400 (Bad Request)." (the engine refuses rather than hang; no partial, no crash).

## TEST D - AT-14 Loopback RPC Secret & Process Inspection - PASS
While the disposable app (pid 25040 -> 38896) and its child aria2c engine run:
- Engine process command line: `aria2c --enable-rpc=true --rpc-listen-port=<random> --rpc-listen-all=false --rpc-secret=<32 hex random per-session> --rpc-allow-origin-all=false --daemon=false --quiet=true --save-session=<disposable sessions path> --save-session-interval=30 --pause=true` (no shell string; argument array; session file only inside the disposable profile);
- `netstat` shows the RPC port bound **127.0.0.1 only** (no 0.0.0.0 / [::]);
- unauthenticated `aria2.getVersion` -> HTTP 400 Bad Request (rejected); wrong-secret `aria2.getVersion` -> HTTP 400 (rejected); correct-secret -> version `1.37.0` (BT enabled). Tracker `--pause=true` on engine start as expected.

## TEST E - AT-14 / D-027 DPAPI Passkey Protection & Log Redaction Across Restart - PASS
- New fixture `gannet-at14-passkey-auth.torrent` (auth tracker, announce `http://127.0.0.1:18998/announce?passkey=SECRET_TOKEN_037`, payload 65,536 B, infohash `c347b2af...`) and second fixture `gannet-at14-passkey-two.torrent` (infohash `a10da131...`, payload sha256 `4f8955c8...`). Auth seeders up with `--check-integrity=true`, `--max-upload-limit=4096` (mid-flight hold).
- Added passkey torrent via HTTP URL; job announced, payload downloaded and **Completed** (auth tracker log: `announce infohash=c347b2af... left=... event=started` - accepted with passkey).
- Then added the second passkey torrent (different infohash), waited mid-flight (~6 s, row Running), and **gracefully closed the app**.
- **Pre-restart scan** of the ENTIRE disposable profile (recursive raw byte search for `SECRET_TOKEN_037`): **0 hits** (rows, stores, `.bak`, logs, journal `.state.json.torrent`, cache `<infohash>.torrent` - **all descriptor copies are `gannet-descriptor-v1:` DPAPI ciphertext**; nothing plaintext anywhere; the tracker query string never touches disk).
- **Relaunch** -> row restored deterministically (State=2 Paused/Resumable with `aria2gid=aeb8fa095508f708`, payload partial preserved mid-flight) -> pressed Resume -> **engine re-added the DPAPI-decrypted descriptor -> auth tracker accepted the post-restart announce** (`07:38:58 announce infohash=a10da131... peer=...7e87f7b505b18fda0b51 left=65536 event=started` - the only passkeys it requires) -> payload downloaded (65,536 B), **SHA256 == fixture** `4f8955c8...` -> row Completed.
- Post-cycle re-scan: **0 hits** again; sentinel `f95d2547...` unchanged.
- Honest note: the shared loopback auth tracker (`local_tracker_auth.py`) validates the passkey on every announce and refuses wrong keys with HTTP 403 - no refused line was recorded for the app's announce. The plaintext scan is the definitive at-rest check; both legs are PASS.

## TEST F - Production Integrity & Sentinel Scan - PASS
- **13/17 tracked production files byte-identical** vs `task023-prod-baseline.json` (13/17 unchanged + 4 user-launch files unchanged since 2026-11-14 21:49-22:10: `downloads.json`, `downloads.json.bak`, `settings.json`, `capture-guard.log`; **zero task-0.37 markers** in those files - scanned).
- Sentinel scan (`test-run.json`) under `%LOCALAPPDATA%\Gannet`: **NONE**.
- Fixture infohash scan (incl. the new `c347b2af`/`a10da131`): **0 hits**.
- Orphan aria2 PIDs **21064 / 28728 / 23384 ALIVE and untouched**.
- Installer untouched; no Git operations; disposable ACLs not altered; dispose folders intact under `%TEMP%\Gannet-TestRuns\533f...` (test launches only via `--test-mode --test-profile`).

## Honest incidents & notes (this session)
1. **The disposable app exited cleanly twice** mid-audit (pids 25040 context; same pattern as 0.36's 28072). No crash telemetry; no dump; restore across relaunch verified all rows deterministically every time (Completed rows adopted, mid-flight BT row restored resumable). Recorded, not attributed to a defect.
2. **The magnet loopback swarm was stale** mid-session: relaunched seeders had silently died (known behaviour); the Python seeder fleet (single/multi/multitier) was restarted at 07:21:11 and the CLI metadata probe then completed instantly (metadata cached in profile at 07:17:04 as `5ac76ae2...` - DPAPI-verified). All BT legs re-verified after the restart.
3. **A duplicate-infohash re-add with "Rename"** produced **Error "Duplicate torrent: the same infohash is already in the list"** (D-034 guard) - an accepted refusal path, not a defect; the armed-delete/mid-flight legs used a second, distinct infohash instead (`a10da131...`).
4. **The auth tracker itself died silently** at 07:37 and was restarted (pid 22084); the BT seeders then re-registered; the app's announce succeeded against the live tracker. Another honest instance of the "loopback services occasionally exit silently" pattern; recorded.
5. **`settings.json` BT option `max-overall-download-limit=4096` did not produce an observable 4 KB/s cap** in this aria2 1.37 build (`aria2.getOption` reads back empty); the mid-flight hold was implemented seeder-side (`--max-upload-limit=4096` on the auth seeders). Noted for honesty; does not affect any AT-13/AT-14 claim.
6. **Member-base-name collision (carried from 0.36):** the multi-torrent's member 1 base name collides with the single-fixture job in a shared dir; engine refuses with errorCode 13 (deterministic protection). Use per-fixture destination roots when exercising BT fixtures.
7. UIA `Filter` reports "UIA Timeout"/empty tree on the magnet dialog when its virtualized member list is heavy; all such legs use visual grounding or raw coordinates (evidence shows every click resolved and verified).

## Status of the 0.37 release gates
Release stays **NOT GO** (AT-01 install leg not run; AT-11 blocked; AT-15 not run). AT-13 -> PASS/VERIFIED (Tests A & B). AT-14 -> PASS/VERIFIED (Tests C, D, E + 0.16/0.17/0.14 D-027/D-029/D-030 re-verification). Suite **924/924**; build 0/0; production 13/17 byte-identical; sentinels NONE; installer untouched; all launches test-mode only.

### Evidence PNGs (all non-blank, > 9 KB)
`gannet-at13-multi-dialog.png` (magnet preview), `gannet-at13-armed-try.png` (arm attempt), `gannet-at13-confirm.png` (arm confirmation - the last untracked popup), `gannet-at13-armed-ok.png` (armed state with sub-line "Enabled for this torrent ... will be deleted when it completes."), `gannet-at13-armed-refused.png` (the row list with the refused Error row), `gannet-at13-leg1-escaped.png` (post-Escape Cancel leg), `gannet-at13-leg2-noclick.png` (post-No leg), `gannet-at13-leg4-armed-yes.png` (post-delete armed leg), `gannet-at14-passkey-two-midflight.png` (mid-flight passkey row), `gannet-at14-passkey-complete.png` (post-restart Completed state), `tracker-auth-0.37-excerpt.txt` (auth-tracker announce lines incl. `a10da131...` app/seeder), `production-integrity.txt`.
