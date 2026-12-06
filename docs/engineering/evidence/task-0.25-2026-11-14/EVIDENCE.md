# TASK 0.25 — Magnet Probe / Protected Descriptor Cache Collision — Investigation Evidence (2026-11-14)

Executor: OpenCode — **Investigation only. No source-code modifications were made. No protected descriptors were deleted, modified or replaced. No production profile was touched. No installer rebuild. No Git operations.**
Environment: disposable sentinel profiles under `%LOCALAPPDATA%\Temp\Gannet-TestRuns\<run-id>`, synthetic loopback fixtures only (private passkey tracker `local_tracker_auth.py` at 127.0.0.1:18904, anonymous tracker at 18999), private fixture `gannet-d030-verify-query.torrent` (infohash `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`, payload SHA-256 `AA3019A6…`), seeder `publish_out\aria2c.exe` (integrity-verified payload).

## PHASE 1 — Source investigation (read-only)

### Register search (no duplicate defect exists)

The authoritative register was searched for coverage of this behaviour: D-001 (rpc-save-upload-metadata sidecar), D-008 (NOT REPRODUCED — bt/save interplay), D-014 (referenced in source: probe artifact identification must not hand another torrent a file list — ambiguity refusal, NOT cache-collision), D-023 (probe Retry not restoring waiting state), D-024 (blocked Start reason — VERIFIED 0.24), D-027 (credential-at-rest), D-029 (protected descriptors at rest — VERIFIED; its fix created the protected cache artifact), D-030 (ephemeral probe engine). **None covers "protected descriptor in cache\metadata makes the magnet probe unusable for that infohash in the same profile".** Proposed: a NEW defect (D-032 candidate) — see recommendation.

### Source lifecycle (files/methods/paths)

1. `.torrent` entries: file-URL / direct HTTP fetch into a row; descriptor bytes stored in `journal/<id>.state.json.torrent` via `TorrentDescriptorStore.Write(journalPath, bytes)` → DPAPI-protected (`gannet-descriptor-v1:`). `TryReadMagnetMetadata` (DownloadManager.cs) reads the sibling first, then `<cache>/<infohash>.torrent` via transparent protected/plaintext decode.
2. `cache\metadata` population: **only** the magnet probe writes here. `MagnetMetadataProbe.ScanWithEngineAsync` → `SharedAria2Engine.GetProbeEngineAsync` (ephemeral aria2c, no session persistence) → `AddUriAsync(magnet, BuildEngineProbeOptions(cacheDir, settings))` with `bt-metadata-only=true`, `bt-save-metadata=true`, `dir=<cache metadata dir>`. aria2 downloads only the info-dictionary, saves `<infohash>.torrent`, job reaches `complete` (Gannet polls `TellStatusAsync`).
3. Re-protection: on success the artifact is read and re-protected in place via `TorrentDescriptorStore.WriteAbsolute(artifact, data)` — **the same path aria2 would write next time**. Additionally, `DownloadModels` startup runs `TorrentDescriptorStore.MigratePlaintext(MetaDataCacheDirectory)` which re-protects any stray plaintext there.
4. Artifact identification: `PickMetadataArtifact(cache, before)` returns only files that are **new** or whose mtime advanced — a pre-existing protected descriptor is never "fresh". `PickCachedInfoHashArtifact(cache, magnet)` — second chance: requires `TorrentPreview.Parse(rawBytes)` on the file — an **encrypted `gannet-descriptor-v1:` blob is not bencode and fails parse** → returns null. Result: "Magnet metadata probe completed but produced no identifiable .torrent artifact (refusing to guess between cached torrents)." (MagnetMetadataProbe.cs ~L264–270). The refusal is enforced deterministically, **after** a completed probe.
5. Journaled magnet jobs: `TorrentRecoveryService.cs` references the same cache path for reattachment decoding (decoded transparently via `TorrentDescriptorStore`), but that path was not implicated in the probe refusal (jobs do not consult the cache for metadata when a journal sibling or the row itself carries it).

### aria2 behaviour (bundled 1.37.0)

- `--bt-save-metadata` (docs): "Save metadata as .torrent file … **If the same file already exists, metadata is not saved.**" — i.e. once `<infohash>.torrent` exists in the probe dir, aria2 never refreshes it.
- `--bt-load-saved-metadata` (default false): Gannet does **not** set it — aria2 fetches from the swarm, and saves metadata only when the file does not exist.
- Gannet probe options (engine-backed): `bt-metadata-only=true`, `bt-save-metadata=true`, `dir=<cache metadata dir>`, `seed-time=0`, `summary-interval=1`, `console-log-level=warn`, DHT/PEX/LPD per settings (or aria2 defaults). No per-download overrides for the above three. No `rpc-save-upload-metadata` (irrelevant for `addUri`). CLI path (`ScanAsync`) uses `--dir`=fresh temp dir — **this path never collides**; the engine-backed path does.

## PHASE 3 — Controlled reproduction matrix

### TEST A — Clean profile (`9d9dadc89e551f87ae60769c2f2c3e11`)

1. Baseline: `cache\metadata` empty; launch with `--test-mode --test-profile` (argvector verified).
2. Add URL → magnet `magnet:?xt=urn:btih:dd3e2370…&dn=gannet-payload-small.bin&tr=http%3A%2F%2F127.0.0.1%3A18904%2Fannounce%3Fpasskey%3DSYNTHETIC-PASSKEY-D030-query-test`.
3. Probe: after one network re-poll (first attempt timed out at 120 s — tracker was down; restarted 18904), refresh → resolved in <60 s: `magnet · 64.0 KB · aria2c`, file list (`gannet-payload-small.bin`) rendered, `Magnet link` / `1 file · 64.0 KB · largest selected`, Start/Add Later enabled, private notice shown.
4. Artifact: `cache\metadata\dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435.torrent` created, 765 bytes, `gannet-descriptor-v1:`-protected, sha256 `318dc5ca03b7a64aaa0ef9fbfe5492f79289cee95e4832725e44b4ef7fa635c8`.

### TEST B — Descriptor first (`1016b3a499affb597b6ddd33a8046e7d`)

1. Baseline empty. Direct `.torrent` add of `gannet-d030-verify-query.torrent` via `http://127.0.0.1:18908/…` → row **Completed** (state 3, gid d869129581567ef4, payload 64 KiB), journal sibling `journal/*.state.json.torrent` written (protected).
2. `cache\metadata` remains **EMPTY** — the direct-add path never writes it.
3. Add the magnet for the **same infohash** → probe resolved in ~2.3 s; dialog blocked by the D-024 duplicate rule with the exact diagnostic `Duplicate torrent: gannet-payload-small.bin is already in the list (Completed).` (screenshot `task025-TESTB-duplicate.png`). **Descriptor-first via the `.torrent` path does NOT collision with the magnet probe cache.**

### TEST C — Magnet first, probe again (same profile as A)

1. After TEST A, relaunch dialog; paste the same magnet.
2. **Reproduced (defect):** probe ran and **completed** (network fetch occurred), then artifact identification was impossible: `magnet · metadata unavailable · retry`; `Magnet metadata unavailable`; `File list unavailable: Magnet metadata probe comple…`; `Retry — the finished file cannot be verified without the file list.` (screenshot `task025-TESTC-refusal.png`). Refusal returned in ~2.5 s.

### TEST D — Restart persistence (same profile)

1. Close app, relaunch with the same test profile (argvector verified), Add URL → same magnet.
2. **Defect persists:** refusal returned after a completed probe again (~16 s), same messages. Tracker evidence: probe peer `99044605b3f269c48c8f` announced `event=started` at 12:36:45 while the seeder `d5d79c6a…` continued announcing — i.e. a full network probe happened and the artifact was still refused.

### TEST E — Repeated retry (same profile)

1. With the defect in place (Refusal shown), press Refresh (Retry).
2. Network probe re-ran (announce `event=started` peers `ca7b5c0abb2ea2103a32` at 12:35:02, `804a849f11917f42d6e1` at 12:35:39, `99044605…` at 12:36:45) — local swarm answers instantly — yet refusal returned in **~1.8–16 s** with the identical message. **No artifact refresh occurs; retry can never recover in this profile.** (Compare: a cold network failure takes the full 300 s watchdog — see TEST G.)

### TEST F — Cache integrity (same profile)

1. sha256 of protected descriptor before magnet probing: `318dc5ca03b7a64aaa0ef9fbfe5492f79289cee95e4832725e44b4ef7fa635c8`.
2. After REFUSAL probe #2 and REFUSAL probe #3: **byte-identical** (same sha256), same size (765), mtime unchanged (2026-11-14T12:31:13).
3. **Not modified, overwritten, truncated or repaired** — the descriptor survives intact.

### TEST G — Failure-mode contrast / Tracker differences (`7eb4d96cd4054f9c064d33ccd2abc0a0`)

1. Magnet with the same infohash but a **wrong passkey** (`SYNTHETIC-WRONG-PASSKEY`): tracker logged `announce refused (missing or wrong passkey) from 127.0.0.1` at 12:41:12. Dialog stayed in `magnet · fetching file list · aria2c` for 75+ s (network failure class) — **never** showed the cache-refusal message. Confirms network failure and cache-refusal are distinguishable failure modes; the refusal is not a disguised timeout.
2. Passkey leakage leg: recursive scan of this profile's files (`settings.json`, `store-audit.log`, `journal/`, `sessions/`, `downloads.json*`) for `SYNTHETIC-PASSKEY-D030-query-test` and `SYNTHETIC-WRONG-PASSKEY` → **no matches**. Tracker logs do not contain query strings. (Tracker refused log line: `2026-11-14 … announce refused (missing or wrong passkey) from 127.0.0.1`.)
3. Distinct-trackers leg: not required to establish mechanism (probe re-fetched from swarm and was refused every time); a magnet with a **different** `tr=` but the same infohash were not needed — artifact refusal does not depend on the tracker. The protected blob is never re-written under any swarm conditions (TEST F).

## PHASE 4 — Failure mechanism (supported by evidence)

**A different mechanism than all 1–7 hypotheses alone — it is a two-component defect:**

1. **Missing namespace separation / filename collision:** the magnet probe writes/expects a plain artifact at `cache\metadata\<infohash>.torrent` — the exact path reserved for the D-029 protected descriptor. aria2 does not overwrite it (documented `bt-save-metadata` behaviour), so the probe fetches metadata successfully yet **never produces a new artifact file**.
2. **Protected descriptor mistaken for a plain .torrent:** Gannet's second-chance artifact identification (`PickCachedInfoHashArtifact`) runs `TorrentPreview.Parse` on raw bytes — an encrypted `gannet-descriptor-v1:` blob fails to parse → null → refusal. The authenticated decode path (`TorrentDescriptorStore.TryReadBytes`, which validates + checks infohash) is not used there.

Support for each register-numbered explanation:
1. Physical filename collision — **CONFIRMED** (aria2 will not overwrite; artifact never appears).
2. Protected descriptor mistaken for a plain .torrent — **CONFIRMED** (Parse fails on the blob).
3. Missing cache namespace separation — **CONFIRMED as contributing factor**.
4. Failed-probe state persisted incorrectly — contributing factor only in that the cache file persists (correct by design); there is no "failed-probe flag" file — state lives in the filename itself.
5. Existing aria2 GID/metadata state preventing a new probe — **RULED OUT** (each Refresh spawns a fresh ephemeral probe engine; announce always appears on the tracker after every retry).
6. Incorrect artifact-discovery logic — **CONFIRMED** as proximate cause (null + refusal).
7. Tracker/passkey metadata mismatch — **RULED OUT** (TEST E shows complete probe; TEST G shows the distinct network-failure class).

## PHASE 5 — Possible remedies (no code written; comparison only)

- **R1 — Authenticated reuse (decode path):** extend `PickCachedInfoHashArtifact` (and/or the artifact reader) to try `TorrentDescriptorStore.TryReadBytes(raw, expectedInfoHash)` before `TorrentPreview.Parse` on raw bytes. Smallest change (~5 lines). No file-format change, no data migration. Infohash validation + DPAPI authentication reused; D-029 protection preserved. Trade-off: an existing protected descriptor whose bytes decode but whose infohash does not match is still refused (correct).
- **R2 — Per-probe private temp dir:** the engine-backed probe writes the artifact into a fresh temp dir (the CLI path already does this), then identification proceeds there; the final descriptor is re-protected into the shared cache only after success. Removes the collision entirely for future probes; more moving parts (temp lifecycle cleanup — pattern already present in `ScanAsync`).
- **R3 — Hybrid R1+R2:** belt and braces; two small independent changes; strictly more robust.
- **R4 — Surface operator guidance instead of code change:** rejected (symptom treatment; violates engineering goal).
- **Preserved invariants:** descriptor encryption and integrity; tracker credentials and passkeys; infohash validation; existing protected descriptor data; session recovery; D-001 protections (no new sidecars written).

## PHASE 6 — Reproduction artifacts

- Refusal screenshots: `task025-TESTC-refusal.png` (magnet metadata unavailable state), `task025-TESTB-duplicate.png` (descriptor-first duplicate block — D-024 working), `task025-probe-state.png` (clean-profile resolved state).
- Test profiles (all disposable): A/C/D/E `9d9dadc89e551f87ae60769c2f2c3e11`, B `1016b3a499affb597b6ddd33a8046e7d`, G `7eb4d96cd4054f9c064d33ccd2abc0a0` — sentinel-only, nothing written to production.
- Production `%LOCALAPPDATA%\Gannet`: **no `cache\metadata` directory exists** — the defect does NOT affect the user's live profile today; it activates per-infohash per-profile on first successful magnet probe.
- The synthetic fixtures used (`gannet-d030-verify-query.torrent`) are synthetic loopback fixtures; no production data involved.
