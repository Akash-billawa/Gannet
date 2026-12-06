# HANDOFF — TASK 0.25: Magnet Probe / Protected Descriptor Cache Collision Investigation

Date: 2026-11-14 — Executor: OpenCode — **Investigation complete; no source changes made; control returned to ChatGPT.**

Scope honored: magnet metadata resolution + protected descriptor cache only; no source modifications; no deleted/overwritten descriptors; no production profile changes; no installer rebuild; no Git operations; no changes to D-001, D-026 or D-031 behavior; existing working-tree modifications preserved; no network timeout classified as a permanent cache defect (TEST G separates the two).

## 1. Defect reproduced: **YES (controlled, deterministic, multiple times)**

Clean-profile probe (TEST A) succeeds; the same infohash magnet refuses in the same profile thereafter (TEST C/D/E), and the protected cache descriptor remains byte-identical throughout (TEST F).

## 2. Exact reproduction sequence (minimal, fresh disposable profile)

1. Fresh disposable profile; `--test-mode --test-profile <path>` (argvector verified).
2. Add URL → private magnet `magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-payload-small.bin&tr=http%3A%2F%2F127.0.0.1%3A18904%2Fannounce%3Fpasskey%3DSYNTHETIC-PASSKEY-D030-query-test` (private loopback fixture).
3. Probe resolves (file list rendered; Start enables; `cache\metadata\<hash>.torrent` written, protected via D-029) — first probe only.
4. Close/Reopen dialog (or press Refresh) → probe re-runs, reaches `complete`, then artifact identification fails on the pre-existing protected descriptor → `magnet · metadata unavailable · retry` + `no identifiable .torrent artifact`.
5. Repeat forever in that profile: always the same refusal. Survives app restart.

## 3. Root cause (established by network + file evidence)

**Two-component defect:**
- aria2's documented `--bt-save-metadata` does not overwrite an existing `<infohash>.torrent`, and the probe dir IS the shared protected-descriptor cache dir → no fresh artifact is ever produced on re-probes.
- Gannet's second-chance artifact identification (`MagnetMetadataProbe.PickCachedInfoHashArtifact`) does `TorrentPreview.Parse` on raw bytes — the D-029-protected `gannet-descriptor-v1:` blob cannot parse → null → refusal. The authenticated decode path (`TorrentDescriptorStore.TryReadBytes`) is not used there.

Not a network failure, not a tracker problem (TEST E re-announces prove a full probe occurs), not a persisted GID (fresh engine per retry), not a wrong-`info_hash` (fixture-validated).

## 4. Source-code call chain

`FileInfoDialog.OnUrlChangeDebounce/TryDeriveFromUrl/BeginProbe → ProbeMagnetMetadataAsync → SharedAria2Engine.GetProbeEngineAsync → Aria2Engine.AddUriAsync(magnet, { bt-metadata-only=true, bt-save-metadata=true, dir=<cache\metadata> }) → poll TellStatusAsync until complete → MagnetMetadataProbe.ScanWithEngineAsync → PickMetadataArtifact(cache, before) → null (nothing new) → PickCachedInfoHashArtifact → TorrentPreview.Parse(blob) fails → null → SetResolutionError("no identifiable .torrent artifact …")`

## 5. Cache paths, artifact formats, hashes

- Cache: `<profile>\cache\metadata\<infohash-hex>.torrent` (test run 9d9dadc8…, 765 bytes, DPAPI `gannet-descriptor-v1:`, sha256 `318dc5ca03b7a64aaa0ef9fbfe5492f79289cee95e4832725e44b4ef7fa635c8`).
- Journal sibling: `<profile>\journal\<id>.state.json.torrent` (957 bytes, protected).
- Wrong-passkey contrast log: `tracker-auth.log` line `announce refused (missing or wrong passkey) from 127.0.0.1`.

## 6. Effective aria2 options (bundled 1.37.0)

Probe job: `bt-metadata-only=true`, `bt-save-metadata=true`, `dir=<cache metadata dir>`, `seed-time=0`, `summary-interval=1`, `console-log-level=warn`, DHT/PEX/LPD per settings or defaults. `bt-load-saved-metadata` **unset** (aria2 fetches from swarm); `rpc-save-upload-metadata` irrelevant for `addUri`; no `bt-tracker` injected; ephemeral engine (no session file).

## 7. TEST A–G results

A (clean magnet probe) — PASS (probe resolves). B (descriptor-first via direct `.torrent`) — probe resolves; cache untouched; duplicate correctly blocked (D-024 working as fixed). C (magnet again) — **REPRODUCED refusal**. D (restart) — **persists**. E (retry/Refresh) — probe re-runs, refusal returns in ~2–16 s; no artifact; irreversible in-profile. F (integrity) — descriptor byte-identical (318dc5ca…), never modified. G (wrong passkey) — tracker 403, hung probe (>75 s, would hit the 300 s watchdog), **not** the refusal class; passkey not present in any profile file; refusal is not a disguised network failure.

## 8. Survives restart: **YES**. 9. Normal retry recovers: **NO**.

## 10. Possible solutions & trade-offs

- **R1 (surgical):** use the authenticated decode path in `PickCachedInfoHashArtifact` (`TorrentDescriptorStore.TryReadBytes(raw, infohash)` → `TorrentPreview.Parse` on the decoded bytes) — ~5 lines, no format change, no migration; keeps D-029 encryption; infohash-validated reuse.
- **R2 (structural):** engine-backed probe downloads to a private temp dir (same pattern as the CLI path) and identification happens there; only success is re-protected into the shared cache. More moving parts; temp lifecycle to manage.
- **R3 (hybrid R1+R2):** belt and braces — recommended pair for the eventual fix; R1 alone closes the reported defect.
- Rejected: UX-only messages; deleting cache descriptors; disabling D-029 protection.

## 11. Impact & recommended priority

Any user who probed the same torrent magnet once in a profile cannot resolve that magnet again in that profile (every re-paste hits the refusal; retry shows identical message; file list never appears). Affects magnet-centric workflows broadly (refresh, reopen dialog, second session, re-add after restart). **Recommended priority: HIGH** — smallest safe fix exists (R1), no data migration, fully backwards-compatible.

## 12. Existing defect or new one

**New defect — propose a new ID (D-032 candidate).** D-014 covers cross-torrent artifact ambiguity; D-029 created the protected cache artifact; neither covers "probe artifact identification refuses the protected cache artifact permanently". Not a duplicate of D-023/D-024/D-025/D-031 either.

Control returned to ChatGPT.
