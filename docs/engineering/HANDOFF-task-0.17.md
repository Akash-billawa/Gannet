# HANDOFF - TASK 0.17: D-030 Prevent Plaintext Credentials in the Active aria2 Session

Date: 2026-11-14 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Scope: **D-030 only.** D-027/D-028/D-029 not reopened (D-029's remaining limitation was this one). AT-11, D-023..D-026 untouched. No installer rebuilt. No git operations/commits. R-01 not actioned. Existing uncommitted work preserved.

---

## 1. D-030 disposition: VERIFIED

The aria2 session file no longer carries tracker credentials at any point in a torrent's lifecycle, including during an active credential-bearing metadata probe - by construction, not by post-hoc scrubbing.

## 2. Exact root cause and architecture chosen

**Root cause (empirically proven against the bundled aria2 1.37):** aria2 serializes a job's *original* magnet and the *complete RPC option map* verbatim into `aria2-session.txt`. Captured live:

```
magnet:?xt=urn:btih:...&tr=http%3A%2F%2F127.0.0.1%3A18904%2Fannounce%3Fpasskey%3DSYNTHETIC-PASSKEY-D030-probetest
 gid=81027ea0562ffe25
 pause=true
 ...
```
and, worse, a **clean** magnet + `bt-tracker=http://...?passkey=...` also persists the full passkey line (sub-experiment A2). `aria2.addTorrent` jobs serialize only the `.torrent` **path**, never the bytes (sub-experiment A3) - that path was already credential-free.

Startup/shutdown sanitization (TASK 0.16) could only remove credentials *after* they were written, and neither hook runs during the probe window or between interval saves.

**Architecture chosen (smallest safe design):** a dedicated, ephemeral aria2c for the metadata probe only - `SharedAria2Engine.GetProbeEngineAsync` / `ReleaseProbeEngineAsync` - with **no** `--save-session`, `--input-file`, or `--save-session-interval` whatsoever. There is no session file to race; a hard-kill cannot strand a credential on disk; the probe engine is pid-tracked for the existing TR-24 orphan-cleanup path. The shared engine is untouched (keeps its session file for payload/seeding recovery, now carrying only credential-free jobs; `SessionSanitizer` remains as belt-and-braces).

Rejected alternatives (both proven unsafe): magnet `tr=` (persists passkey); `bt-tracker` RPC option (persists passkey). Disabling session persistence for the shared engine entirely was rejected as unnecessary - the credential vector was confined to probe jobs.

## 3. Files changed

New:
- `src/Gannet.Core.Tests/D030SessionTests.cs` - 7 focused tests.
- `docs/engineering/evidence/task-0.17-d030-2026-11-14/EVIDENCE.md` + watcher JSONs.

Changed:
- `src/Gannet.Shell/SharedAria2Engine.cs` - probe-engine spawn/release; header comment rewritten; `EnsureSessionDirectory` factored out; pid-record tracking for probe engines (TR-24 reuse).
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` - metadata probe obtains the dedicated engine and disposes it afterwards.
- `src/Gannet.Core/Models/TrackerSecret.cs` - path-embedded heuristic tightened to tracker-announce contexts (`announce|scrape|tracker|torrent` segments) with extension-aware 40/64-hex infohash exemption; false positives on temp roots/descriptor paths eliminated.
- `src/Gannet.Core/Engine/SessionSanitizer.cs` - comment accuracy (belt-and-braces, not primary defense).

## 4. Continuous session-file inspection results

Background watcher (400 ms sampling, `session-watch.json`, both in evidence folder):

| Profile | Samples | Session states seen | Canary sightings |
|---|---|---|---|
| query-embedded (profile `132e3807…`) | 749 | MISSING ×290, empty ×459 | **0** |
| path-embedded (profile `89065b59…`) | 749 | MISSING ×221, empty ×528 | **0** |

Graceful shutdowns: `aria2-session.txt` is 0 bytes in both profiles.
Hard-kill (mid-probe): no session file, no pid residue, canary NONE; restart OK.

## 5. Periodic-save, explicit-save and hard-kill evidence

- Periodic (30 s) / explicit save on the probe engine: **cannot exist** (no session file; `aria2.saveSession` without `--save-session` → HTTP 400 `Filename is not given.`; pinned by unit test 5).
- Explicit save on the shared engine: only credential-free payload jobs exist there (A3-proven); watcher observed nothing else for 300 s per cycle.
- Hard-kill before metadata resolution: metadata cache descriptor already `gannet-descriptor-v1:`-protected at kill time (no canary), no session residue; orphan probe engine reaped via pid-record path on next start (nothing left running).

## 6. Authenticated tracker and payload-hash results

Query cycle and path cycle: fresh isolated profiles; loopback passkey trackers (18904/18905); announce accepted (`left=65536 event=started`, **zero 403 refusals**); payload 65,536 B, SHA-256 `AA3019A6A8E779A939BB17DC47F8AC3BDB6DA4DAD7AD95A26EFF9A6487D431CD` == fixture, both cycles. Public/HTTP flows unaffected (HTTP never uses aria2).

## 7. HTTP, public-torrent and private-torrent regression results

Private fixture completed both cycles (hash verified). Public URLs unchanged (tracker-context gate: public tracker host is still classified correctly, no segments match, no behavior change). HTTP path unaffected by construction (no aria2 involvement). D-029 reads still work (refresh-dialog decrypt path unchanged behavior; D-029 suite 12/12 green).

## 8. Recovery behavior and remaining NOT VERIFIED legs

Seeding reattachment works via row-driven re-add (`_manager.Enqueue`) with piece-state reuse (`.aria2` files) — unchanged. Restart after the hard-kill started cleanly with nothing to re-attach (job never persisted). Resume re-adds from protected descriptors; piece-state intact (this is the pre-existing "D-001 fallback" path, unchanged).

**Still NOT VERIFIED:** the TASK 0.16 "restart + re-download" leg — the loopback BT probe would not complete on retries today either (announced, never fetched metadata). No claim of that leg is made.

## 9. Build and full-suite results

`dotnet build -c Release`: 0 errors, 0 warnings. `dotnet test`: **836/836** (0 failed, 0 skipped; 829 → +7 D-030 tests).

## 10. Production-integrity checks before and after

All 17 tracked `%LOCALAPPDATA%\Gannet` files byte-identical to the task-start baseline at task end (baseline captured before any launch; rechecked after everything). No production registry/autostart/browser manifests touched; real Downloads untouched; TASK 0.14/0.15/0.16 incident records untouched.

## 11. Updated registers

`DEFECT-REGISTER.md` **D-030** filed VERIFIED (with the residual NOT VERIFIED note). `SECURITY-REGISTER.md` **S-021**. `ROADMAP.md`, `TEST-RESULTS.md` (TASK 0.17 section), `TEST-ISOLATION.md`, `REQUIREMENTS-TRACEABILITY.md` (AT-14 row updated), `RELEASE-CHECKLIST.md` all updated consistently.

## 12. Confirmations

No installer rebuilt; **no git operations or commits**; R-01 not actioned; D-027/D-028 not reopened; D-029 not regressed (all 12 D-029 tests still green). Production profile never migrated/rewritten. **Control returned to ChatGPT.**
