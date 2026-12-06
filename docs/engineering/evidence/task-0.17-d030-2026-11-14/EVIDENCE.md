# TASK 0.17 — D-030 Evidence — 2026-11-14

Executor: OpenCode. Scope: D-030 only. Synthetic canaries:
`SYNTHETIC-PASSKEY-D030-query-test` (query-embedded),
`SYNTHETIC-PASSKEY-D030-path-test` (path-embedded, `/announce/<passkey>` form).
Infohash `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`. Payload fixture SHA-256
`AA3019A6A8E779A939BB17DC47F8AC3BDB6DA4DAD7AD95A26EFF9A6487D431CD`.

## Isolated profiles (disposable, sentinel-validated, dedicated roots)

| Profile | Format | Parent harness | Result |
|---|---|---|---|
| `132e3807bf1d762727811bcbe7ca02bc` | query-embedded | `gannet-task-0.17-d030-query` | payload hash match; announce accepted; **749 watcher samples, 0 canary sightings**; session file MISSING-to-empty only; graceful shutdown: 0-byte session |
| `89065b591cbd1aec29ed4b7051b7f98c` | path-embedded | `gannet-task-0.17-d030-path` | identical result; announce accepted; **749 samples, 0 sightings** |
| `8ffd510bd691d36fc08bbaa00e29c981` | path-embedded hard-kill | `gannet-task-0.17-d030-kill` | probe announced `event=started` at 00:46:48; app force-killed mid-resolution; after kill: **no session file, no pid residue, canary scan NONE**; metadata cache `.torrent` already `gannet-descriptor-v1:`-protected, no canary; restart OK |

## What was measured, and how

- `session-watch-profile-*.json` (this folder): a background watcher polled
  `sessions/aria2-session.txt` every 400 ms for the entire probe+download cycle
  (749 samples each, 1,498 total). Session states seen: `MISSING` and the
  empty-file hash `e3b0c442…`. `canary_sightings`: **NONE in both profiles.**
- Full-profile raw-byte canary scans (all three profiles, before and after
  close): **NONE**. Percent-encoded forms included in the scan.
- Metadata cache descriptors: `gannet-descriptor-v1:` marker, no canary
  (checked byte-level).
- Downloads: 65,536 B, SHA-256 match in both cycles. Announce accepted by the
  passkey-requiring loopback tracker (zero 403 refusals).
- Hard-kill: no session file existed at any point after the kill; no plaintext
  canary anywhere in the profile.
- Production `%LOCALAPPDATA%\Gannet`: all 17 tracked files byte-identical to
  the task-start baseline after everything.

## Key empirical findings (bundled aria2 1.37, 2026-11-14)

1. aria2 **serializes the job's original magnet and the RPC option map
   verbatim** into `aria2-session.txt` (live dumps in HANDOFF-task-0.17.md).
   Therefore: magnet `tr=` is a persistence vector, and the `bt-tracker`
   RPC-option design is also a vector and was rejected.
2. `aria2.addTorrent` jobs serialize only the `.torrent` **path**, never the
   bytes — authenticated private torrents are session-safe.
3. `aria2.saveSession` with no `--save-session` configured returns HTTP 400
   `{"error":{"code":1,"message":"Filename is not given."}}` (unit test 5).

## Design landed

- `SharedAria2Engine.GetProbeEngineAsync`/`ReleaseProbeEngineAsync`: the
  metadata probe now runs on a dedicated ephemeral aria2c with **no**
  `--save-session` / `--input-file` of any kind. Disposed when the probe ends;
  pid record kept for the shared orphan-cleanup path (TR-24).
- Payload jobs unchanged (credential-free magnet, D-029); the shared engine
  keeps its session file (now trivially credential-free) as an extra recovery
  aid.
- `TrackerSecret` path heuristics tightened to tracker-announce context
  (kills false positives on temp roots/descriptor paths; D-029 tests stay
  green).

## Not verified in this task

- The TASK 0.16 "restart + re-download" leg remains **NOT VERIFIED** (loopback
  BT instability this session too).
- A 30 s interval save while a credential-bearing job exists on the shared
  engine cannot occur by design; the probe only ever lives on the
  session-less dedicated engine.
