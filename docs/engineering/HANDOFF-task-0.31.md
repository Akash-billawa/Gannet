# HANDOFF — TASK 0.31: AT-06 Final Verification

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Restrictions honored: **verification-only** — no source changes; no installer rebuild; no Git operations; no production-profile modification; all audit instances launched with `--test-mode --test-profile` (argument vector verified); disposable profiles only; working tree preserved; production tracked files verified byte-identical after the session.

## 1. Task ID and disposition

TASK 0.31 — AT-06 Final Verification (requirement-by-requirement, spec page 22). **All nine AT-06 requirements exercised; eight PASS; one (Add trackers) recorded as missing capability per explicit instruction (not implemented).** AT-06 stays outside the v1 release gate only to the extent ChatGPT chooses — the full evidence is attached.

## 2. Objective and acceptance requirements

| # | Requirement | Result |
|---|---|---|
| 1 | Queued — duplicate detected; existing row and status shown | PASS |
| 2 | Running — duplicate detected; existing job unaffected | PASS |
| 3 | Paused — duplicate detected; existing row unaffected | PASS |
| 4 | Completed — duplicate detected; existing payload preserved | PASS |
| 5 | Failed/Error — duplicate detected using a genuinely failing benign-member fixture | PASS |
| 6 | Restart — detection survives application restart | PASS |
| 7 | Open folder — containing folder opens | PASS |
| 8 | Redownload — explicit action re-fetches and verifies payload | PASS |
| 9 | Add trackers — record missing capability; do not implement | RECORDED, NOT IMPLEMENTED |

## 3. Implementation details

Verification-only. No source modified. Design artifacts used:
`gannet-ghost6-zeropieces.torrent` (new fixture, information for reuse: single file `gannet-ghost6-benign.bin`, 65 536 B, piece 16 KiB, **empty pieces layer**, tracker `http://127.0.0.1:18999/announce`) — this created the genuinely engine-failing Error row with a fully benign member name. Authorized "explicitly authorized to create a genuinely failing benign-member torrent fixture."

## 4. Exact source files changed

**None.**

## 5. Tests added

**None.**

## 6. Live verification evidence

Evidence items live in `docs/engineering/evidence/task-0.31-2026-11-14/` (`AT06-031-*.png` + `EVIDENCE.md`). Included: per-state magnet-duplicate dialog captures (Running with a throttled 8 KB/s loopback seeder; post-restart Completed), the row surfaces showing the fixture and completed state with the row-level actions, and the Failed/Error manager-side refusal persisted as an Error row with the duplicate reason.

## 7. Full test-suite results

863/863 passed, 0 failed, 0 skipped (net8.0 Release) — no source change in this task; suite re-run for the report.

## 8. Release build results

0 errors, 0 warnings.

## 9. Production integrity results

17/17 tracked files byte-identical to the task023 pinned baseline; recursive sentinel scan NONE; fixture infohash scan (production store) NONE (public/fixture/ghost-6 hashes); no production file written by this task; production aria2 pids 21064/28728/23384 never interacted with; all test engine children and the HTTP fixture server retired at end of session.

## 10. Regressions and risks

None — no source changed. All prior fixes (D-024..D-034) untouched; the production binary is the one verified end-to-end for D-033/D-034 and the AT-06 paths.

## 11. Remaining open defects and blockers

- **D-011 — Add trackers**: recorded as missing capability per TASK 0.31 instruction; not implemented. Release-NO-GO contributor remains.
- AT-01 individual Reset — UNIMPLEMENTED (scheduled TASK 0.32 with disposable profile).
- AT-11 — BLOCKED (v1 scope).
- AT-07/AT-10/AT-12/AT-13/AT-14 — not exercised by this task (unchanged).
- **D-031 lifecycle verification debt — unchanged and not closed:** (1) onDownloadComplete after seed-time expiry; (2) genuine multi-file full-swarm verification; (3) live completion-outbox consumer; (4) remaining AT legs (AT-07, AT-10, AT-12, AT-13, AT-14; AT-11 blocked).
- v1 release decision: **NOT GO**.

## 12. Honest notes and incident log

- One operator error this session: "**Cancel & remove**" chosen on a ghost6 Error row instead of Escape; one disposable-profile row was deleted; no impact — no second submission was ever produced against the same infohash after that (the remaining rows were kept; the profile closed cleanly).
- `18908` HTTP fixture server died repeatedly this session (most recently crashing mid-probe); every .torrent leg restarted with a fresh server; no fixture was regenerated.
- Two test instances disappeared silently this session (profile E's first launch pid; profile B's mid-session); both disposable; no data lost; no Gannet crash dump harvested; suspected host/hostile-desktop intervention — for investigation, not for Gannet scope.
- "Mister Download Manager" (user-owned) was observed on the desktop during the audit and left alone; a Gannet "Download Complete" notification popup re-appears on each app relaunch (normal behavior) and was dismissed via OK.
- The failed-twin fixture pair is deliberate: `gannet-ghost6-zeropieces.torrent` is only usable against a profile that has never seen the ghost6 infohash — fresh fixture, unique infohash, benign member, engine-side refusal.
- Manager-side duplicate refusals are the .torrent-path enforcement route (no magnet dialog exists): duplicates there are persisted as Error rows with the truthful `Duplicate torrent: ... already in the list as '<name>' (<State>).` message.

## 13. Recommended next task

ChatGPT's call on AT-06's final disposition given this evidence, then proceed per its sequence to **TASK 0.32 — AT-01 individual Reset implementation** and **TASK 0.33 — D-011 Add trackers**; then AT-07/AT-10/AT-12/AT-13/AT-14 and AT-11 release-blocker resolution; then remaining D-031 lifecycle verification debt.

Control returned to ChatGPT.

TASK COMPLETE — REPORT SENT — WAITING FOR NEXT AUTHORIZED TASK
