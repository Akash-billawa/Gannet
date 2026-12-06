# TASK 0.18 — D-008 Evidence — 2026-11-14

Scope: D-008 (`rpc-save-upload-metadata` × `bt-save-metadata` interplay, resume flows, descriptor accumulation).
Executor: OpenCode. Fixtures: synthetic loopback only (tracker `local_tracker_auth.py` on 18904, passkey `SYNTHETIC-PASSKEY-D030-query-test`).
Fixtures: `gannet-d030-verify-query.torrent` (infohash `dd3e2370…`, payload SHA-256 `AA3019A6…`),
`gannet-d008-big.torrent` (infohash `c6cfe34893cc…`, 8 MiB payload, sha256 `98eeeccc…`).

## Fresh isolated profiles (sentinel-validated, dedicated roots)

| Profile | Fixture | Result |
|---|---|---|
| `a7bb3ab9a7099ac11136aabef315f12b` | query magnet (64 KiB) | download OK; restart-restore ×3; descriptors = 2 files throughout; payload hash AA3019A6… |
| `22ffa7ed8a9d395ffe554a258c8991b6` | big magnet (8 MiB) | download OK; restart-restore ×2; descriptors = 2 files; row restored State=3 (Completed), same gid; zero tracker refusals |

## Inventories (recursive, names+sizes+SHA-256; before/after each stage)

- After download (both profiles): exactly 2 descriptor files — protected metadata cache
  (`cache/metadata/<infohash>.torrent`, `gannet-descriptor-v1:` marker) and journal-sibling
  (`journal/<id>.state.json.torrent`, same marker). **Zero** stray `<upload-sha1>.torrent`, **zero**
  bare `<infohash>.torrent` in payload dirs, **zero** backups/temps with descriptors.
- After graceful close (both): identical list; `sessions/aria2-session.txt` = 0 bytes.
- After relaunch (both): identical list; restored rows (State=3 Completed, gids re-attached).
- After 2 full restart-restore cycles (big fixture): still exactly 2 descriptors — no accumulation.
- `sessions/engine-*.pid` pid-records only; no stray `.torrent`, no sidecar anywhere in profiles.

## Standalone binary probes (decisive, aria2 1.37)

- Default `rpc-save-upload-metadata=true` (unchanged): the paused `addTorrent` job left
  `8d69d17c1c2e3a35c13a1f2ab15865d0681181c8.torrent` (424 B) — the `<upload-sha1>` sidecar in the job dir.
- Default `bt-save-metadata=true` (from `KeepFetchedMetadata=true`) on a **magnet** payload job:
  wrote `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435.torrent` (278 B) into the job's `dir`.
- Gannet's payload path sets `rpc-save-upload-metadata=false` (line ~1513 in `DownloadManager.cs`),
  and payload jobs upload descriptor bytes (no metadata is fetched from the swarm), so the
  `bt-save-metadata` path is inert for them (verified: no sidecar appeared in either app profile).
- Probe jobs write `bt-save-metadata` output into the **metadata cache** directory (by design; the
  settings dialog description matches: "Keep fetched magnet metadata in the Gannet cache"),
  then are re-protected by the D-029 probe path (`gannet-descriptor-v1:` marker confirmed).

## Conclusion

D-008 cannot be reproduced in the current build. The one real-world failure mode in the
configuration space (sidecar-in-destination-dir via `KeepFetchedMetadata=true` on a future
magnet-fetch-in-payload flow, e.g. `TorrentLinksAsPayload`) is **latent, not present**: Gannet never
starts a metadata-from-swarm payload job, so the option is inert.

## Not verified in this task

- AT-02 not re-run (out of scope).
- Interrupted mid-download hard-kill with piece-state reuse: the loopback BT fetch completes too
  fast (<2 s) to interrupt deterministically; piece-state reuse is implied by D-001/D-029 evidence
  (jobs re-add via `.aria2` control + `check-integrity`) but not re-measured here. Reported as NOT VERIFIED rather than claimed.
- Direct `.torrent` **file-picker flow** not driven through the UI; the bytes path
  (`AddTorrentAsync(bytes, …)`) — the only submit path for byte-fed jobs — was exercised twice via the magnet flow,
  so this is covered by reading, not by direct UI run.
