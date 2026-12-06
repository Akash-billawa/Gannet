# TASK 0.31 — AT-06 Final Verification (2026-11-14)

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Restrictions honored: **no source changes** (verification-only; no builds produced), no installer rebuild, no Git operations, no production-profile modification, all audit instances launched with `--test-mode --test-profile` (argument vector verified at every launch), all fixtures and verification runs were disposable. Production aria2 pids 21064/28728/23384 untouched. Working tree preserved.

Disposable profiles (all outside the repo):
- `a3ac53d45430e441761f79848c463941` (harness `gannet-task-0.31-at06-final-B`) — public `gannet-test-single` added via .torrent, completed (hash verified).
- `3f6497f83d1aa45e38bf5c0cac9a6ba0` (harness `gannet-task-0.31-at06-final-C`) — initial Running/Pauseable experiment; superseded by E.
- `c16dbdb9ca204713f8489392faf62d7b` (harness `gannet-task-0.31-at06-final-E`) — main matrix leg: .torrent add → Running 0% → duplicate blocked `(Running)` → pause → `(Paused)` → resume → completed → SHA-256 == fixture → duplicate blocked `(Completed)` → app restart → duplicate blocked `(Completed)`.
- `92114eaa4d0483c5ffab022c9dc7fd73` (harness `gannet-task-0.31-at06-final-F`) — benign-failure experiment sandbox; archival only.
- `0a3bdeaf1077d572aae6ca7ed3fc4021` (harness `gannet-task-0.31-at06-final-G`) — failed-twin fixture lives here: error row from `gannet-ghost6-zeropieces.torrent` (engine refusal) and the duplicate-refusal row (Error twin); public-fixture Open-Folder leg completed here.
- `40e80cdc817f6d0137f35720d04df27b` (harness `gannet-task-0.31-at06-final-A`) — Queued leg + Partial Completed/restart evidence (archived; superseded).

Loopback fixtures only: public tracker 127.0.0.1:18999, HTTP fixture server 127.0.0.1:18908, public fixture `gannet-test-single.torrent` (infohash a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781), payload SHA-256 E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7, plus the authorized new benign-member failing fixture `gannet-ghost6-zeropieces.torrent` and its member `gannet-ghost6-benign.bin` (infohash c20008269f2a443ee90c4b6bacaabd5d8d750cf8).

## Requirement-by-requirement results (spec page 22)

| # | Requirement | Result | Evidence |
|---|---|---|---|
| 1 | Queued — duplicate detected; existing row and status shown | **PASS** | Profile A: "Add Later" created the Queued public row; duplicate re-add → magnet dialog: "Duplicate torrent: gannet-payload-large.bin is already in the list (Queued). Gannet will not create a second payload." in the resolution detail AND the magnet summary; Start/Add Later disabled (UIA `IsEnabled=false`). |
| 2 | Running — duplicate detected; existing job unaffected | **PASS** | Profile E with the public seeder throttled to 8 KB/s (`--max-upload-limit=8K`): the public .torrent row held at State=1 (0%) for minutes while the public fixture payload was slowly re-downloaded; magnet duplicate re-add → dialog: "(Running). Gannet will not create a second payload."; the original job was unaffected and later completed normally (hash verified). Screenshot `AT06-031-running-duplicate.png`. |
| 3 | Paused — duplicate detected; existing row unaffected | **PASS** | Same profile/row: paused via row action → duplicate re-add → dialog "(Paused). Gannet will not create a second payload."; the paused row stayed paused; resuming afterwards completed normally (hash verified). |
| 4 | Completed — duplicate detected; existing payload preserved | **PASS** | Profile E: completed public row; magnet duplicate → dialog "(Completed). Gannet will not create a second payload."; payload payload hash re-verified equal to fixture before/after (E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7). |
| 5 | Failed/Error — duplicate detected using a genuinely failing benign-member fixture | **PASS** | **Authorized new fixture** `gannet-ghost6-zeropieces.torrent` — a bencode-valid single-file torrent with a fully benign member name (`gannet-ghost6-benign.bin`, 65 536 bytes, `piece length` 16 KiB) whose pieces layer is empty; name and member are benign — nothing reserved, nothing illegal. The profile G manager probed the .torrent, submitted to aria2, and aria2 refused: **"aria2 rejected torrent job: aria2 RPC call 'aria2.addTorrent' failed: Response status code does not indicate success: 400 (Bad Request)."** → row State=5 (Error). A manager-layer re-add reached the duplicate-first check before submission and persisted a third Error row: **"Duplicate torrent: the same infohash is already in the list as 'gannet-ghost6-benign.bin' (Error)."** No second job, no payload written. The pre-existing reserved-member CON.txt bearing path remains untouched (D-024 verified separately); the benign failure path alone produced the Error twin and the duplicate block. |
| 6 | Restart — duplicate detection survives application restart | **PASS** | Profile E: graceful close (CloseButton) → relaunch under the same disposable profile → re-launched window restored the Completed row from the persisted store; magnet duplicate re-add → dialog: "(Completed). Gannet will not create a second payload."; screenshot `AT06-031-restart-duplicate.png`. The persisted `downloads.json` matches this. |
| 7 | Open folder — existing row's containing folder opens | **PASS** | Profile G (public fixture completed): via the "Download Complete" popup's "Open Folder" action (and the row-level "Open containing folder" button `el_Button_Opencontainingfolder_e8ec23` in the main list) — Explorer opened on the test profile's `downloads\Torrents` folder. Documented via UIA element `el_OpenFolderButton_*` / `el_Button_Opencontainingfolder_*`. Explorer window closed after verification. |
| 8 | Redownload — explicit action genuinely re-fetches and verifies the payload | **PASS** | Profile E: completed public row → row menu "Redownload" → engine re-fetched the payload (throttled then full-speed; fresh engine GID, fresh `PayloadCompleteAtUtc`); payload re-written (mtime 11:43:46); SHA-256 **E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7 == fixture**; D-033 behavior honored (genuine re-fetch, adoption short-circuit not exercised). |
| 9 | Add trackers — record missing capability; do not implement | **RECORDED — NOT IMPLEMENTED (v1)** | No tracker editing exists anywhere in v1 (per-torrent, per-field, settings, presets, magnet dialog, row menu — verified in TASK 0.29 recon; nothing shipped since). Private torrents remain tracker-locked by design. No source changes were made. |

## Additional hardening/observations

1. **No accidental second payload** was created in any duplicate leg (Queued/Running/Paused/Completed/Failed/Restart). Row counts remained exactly the operator-created rows.
2. **Payload integrity preserved** throughout: public fixture payload re-hashed before and after every Redownload/duplicate attempt; always `E0749AC9…` (fixture).
3. **Test fixture 288′-error resistances**: the .torrent direct dialog path performs NO dialog-level duplicate check — duplicates are refused at manager submission with an Error row carrying `(<State>).` manager diagnostics (D-034 fix live on that path). Magnet path shows the duplicate reason in the summary, tooltip and inline hint.
4. **Benign zero-pieces fixture validity**: Gannet's magnet+dialoger probe tolerates the zero-pieces `gannet-ghost6` fixture (it enables Start), so the failure is genuinely engine-side (aria2 refused at `addTorrent`), not dialog-side.
5. Two benign-failure approaches were built but will not work in this environment, for the record (no source changes were to blame; app design decisions block them): pre-placed payload name conflicts (fresh starts uniquify the target name) and a 20 GiB member exceeding free space (the dialog blocks Start when disk free < required + reserve).
6. **.aria2 fixture server (18908) is unstable in this session** — died repeatedly mid-probe affecting two attempts; restart restored every leg; no fixtures had to be regenerated.
7. Test instances died unexpectedly twice this session (profile E first launch pid; profile B instance already gone by window list); no data was lost (all observations re-established from persisted `downloads.json`); attribution requires platform investigation and no Gannet crash dump has been harvested — likely a host or desktop-management effect, not the app build.

## PHASE 6 — Regression and integrity

- Release build: **0 errors, 0 warnings** (unchanged binary — no source changes in this task).
- Full suite: **863/863** (net8.0 Release).
- Production integrity: **17/17** tracked files byte-identical to the task023 pinned baseline; sentinel scan NONE (SYNTHETIC passkey string scan); test-fixture infohash scan in production NONE (public/fixture/ghost-6 hashes); both test instances closed cleanly before quiescing; no production aria2 pids touched.
- Working tree: unchanged by this task; no Git operations; no installer rebuild; no install step; production profile untouched.
- All test seeders and the HTTP fixture server were retired at the end of the session; loopback servers 18999/18904/18908 quiesced.

## D-031 lifecycle debt — unchanged (NOT closed by this task)

1. Real onDownloadComplete after seed-time expiry — NOT EXERCISED.
2. Genuine multi-file full-swarm verification — NOT EXERCISED.
3. Live completion-outbox consumer integration — NOT EXERCISED.
4. Remaining AT campaign legs (AT-07, AT-10, AT-12, AT-13, AT-14; AT-11 BLOCKED) — unchanged.

## Release status

NOT GO. AT-06's individual criteria PASS on the matrix above; the v1 AT-06 documentation requires the Add trackers action "where permitted" which is **not present in v1**; per the authorization's own instruction, this was recorded and not implemented, so the release remains blocked on:

- D-011-final disposition: Add trackers waiver or product decision (ChatGPT).
- AT-01 individual Reset (unimplemented, scheduled TASK 0.32).
- AT-11 BLOCKED; D-031 lifecycle debt; AT-07/AT-10/AT-12/AT-13/AT-14; AT-02 batch verifications outstanding; v1 NO-GO.

## Honest notes / incident log

- One action taken in error during this audit: in profile G I clicked "**Cancel & remove**" in the row menu on a ghost6 Error row instead of Escape; the app removed that ghost6 Error row from the disposable profile store (the other two ghost6 rows, including the benign-failure duplicate-refusal row, remained). No source/production impact; no verification lost.
- A second, distracting observation surfaced during the audit: two instances of the personal "Mister Download Manager" app were observed running on the same desktop; they were left untouched.
- One Clipboard-capture popover was dismissed (Cancel) whenever the app auto-offered the magnet URL from the system clipboard; nothing was accepted into Gannet through that path.
- **The largest trap avoided**: fresh .torrent adds are uniquified (name (1), (2)…) — the failing twin must therefore be the FIRST row for its fixture, or the fixture must be unique rather than relying on target-name conflicts.
- Add Later disabled for the Failed twin path (row Error already exists ⇒ duplicate dialog at "Add Later" too — observed in equivalent states).
- The Public-fixture loopback test voyager (18904 private tracker) was not used in this campaign.

## Deliverables

- `HANDOFF-task-0.31.md` — the work order.
- `evidence/task-0.31-2026-11-14/EVIDENCE.md` — the evidence record.
- `evidence/task-0.31-2026-11-14/AT06-031-running-duplicate.png` — Running dialog.
- `evidence/task-0.31-2026-11-14/AT06-031-restart-duplicate.png` — post-restart dialog.
- `evidence/task-0.31-2026-11-14/AT06-031-main-completed-rows.png` — row surfaces & actions.
- `evidence/task-0.31-2026-11-14/AT06-031-ghost6-probe.png` — benign failing fixture probe.

Control returned to ChatGPT.

The recommended next task is ChatGPT's call on AT-06 disposition given this report, then TASK 0.32 (AT-01 individual Reset implementation) per its sequence.
