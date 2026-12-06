# EVIDENCE — TASK 0.26: D-032 Protected Descriptor Reuse Fix (R1)

Date: 2026-11-14
Scope: D-032 only — the confirmed magnet-probe cache collision reproduced in TASK 0.25.
Restrictions honored: NO installer rebuild, no Git operations, no production-profile modifications, D-001/D-026/D-029/D-030/D-031 untouched, existing working-tree changes preserved.
Approval: after probe success, the cached protected descriptor in cache\metadata is REUSED through the authenticated descriptor-reading path (R1). No plaintext descriptor is written at rest; the protected artifact is never overwritten or deleted by the probe.

## Root cause (confirmed)

`MagnetMetadataProbe.ScanWithEngineAsync` used `PickCachedInfoHashArtifact` as its second-chance path. That helper read raw bytes and called `TorrentPreview.Parse(bytes)` directly on the on-disk artifact. After D-029 (task 0.16) the cache artifact is stored as `gannet-descriptor-v1:` + DPAPI ciphertext — not bencode. `Parse` fails, `PickCachedInfoHashArtifact` returns null, and the probe reports "no identifiable .torrent artifact" forever. Network-class failure and cache-class failure are distinct; a network timeout was not misclassified.

## R1 implementation (`src/Gannet.Core/Engine/MagnetMetadataProbe.cs`)

- New `TryReadCachedArtifact(string cacheDirectory, string magnetUri) : byte[]?`:
  - Locates `<cache>/<magnet.InfoHash>.torrent` (lowercased filename match, Exactly the infohash the magnet requests — filename never trusted alone).
  - Reads the protected bytes and passes them to `TorrentDescriptorStore.TryReadBytes(bytes, expectedInfoHash: hash)`.
  - `TryReadBytes` validates the `gannet-descriptor-v1:` marker (or legacy plaintext), DPAPI-unprotects, parses with `TorrentPreview.Parse`, and **verifies the parsed infohash equals the requested infohash** (fail-closed on any mismatch or malformed input).
  - Returns only the decoded bytes in memory; no temp plaintext file is created; the descriptor on disk is preserved byte-for-byte.
- The call site prefers `PickMetadataArtifact` (fresh plaintext artifact, if aria2 wrote one), falling back to `TryReadCachedArtifact` only when aria2 left no fresh file.
- The fresh-artifact path still re-protects (D-029); byte-for-byte preservation is preserved by the fallback.

## Live verification (disposable profiles, private fixture, trackers 18904/18999)

| Test | Procedure | Result |
|---|---|---|
| TEST A | Fresh profile, probe private magnet (`gannet-d030-verify-query.torrent`, infohash dd3e2370…) | RESOLVED; file list shown; descriptor sha256 `429ee8cf7ace9cd1659833acfd75394eff64289c349c2d395a6f0ffb23420585` (protected) |
| TEST B | Close/reopen dialog, same magnet magnet | Resolves instantly; descriptor sha unchanged (`429ee8cf…`) |
| TEST C | 3× Refresh; file list resolves each time; descriptor sha unchanged after every probe | PASS |
| TEST D | Full app restart, same profile, same magnet | Resolves; descriptor unchanged (no unnecessary descriptor creation) |
| TEST E | Direct `.torrent` add (same fixture) completes; reopen magnet: existing completed row blocks Start with D-024 duplicate diagnostic ("Duplicate torrent: … already in the list (Completed).") | PASS |
| TEST F | Fresh profile; corrupted the cached descriptor (bytes 100-139 XOR 0x5A); relaunch, same magnet | Probe FAILS CLOSED ("metadata unavailable · retry"); corrupted artifact **not** deleted or overwritten (sha `6c2c25e4…` before and after); app stable; no raw DPAPI bytes parsed as torrent data |
| TEST G | Fresh profile; placed a VALID descriptor (dd3e2370) under a **wrong filename** `aaaaaaaa….torrent`; magnet requests aaaaaaaa… | Parser mismatch: `TryReadBytes` rejects (file list never appeared; FileNameBox still empty; Start disabled; app stable) |
| TEST H | Same infohash `dd3e2370…`, magnet `tr=18999/announce` (public) instead of `18904/passkey` | Preview resolves instantly via cache (no swarm contact needed); actual payload-flight announces observed on tracker 18999 (probe announce `6be1ab05…` event=started) — magnet’s tracker used, not the cached descriptor’s |
| TEST I | Wrong-passkey magnet (`SYNTHETIC-WRONG-PASSKEY`) | Tracker logs `announce refused (missing or wrong passkey)`; probe stays in fetch/wait (network failure), not the cache-collision refusal class — failure modes are distinguishable; after restarting seeder, retry with correct passkey resolves (file list shown) |

## Tracks and passkey notes

- Cached descriptors are DPAPI-protected at rest (D-029); logs for wrong-passkey trackers log only "refused" with no passkey material.
- Fetching-proof logs verified: `SYNTHETIC-PASSKEY`, `query-test`, `path-test` canaries = NONE (recursive scan of `%LOCALAPPDATA%\Gannet`).
- Reused metadata does not change the infohash; the parsed file list is identical for both passes.

## Automated regression tests added (`src/Gannet.Core.Tests/MagnetMetadataProbeArtifactTests.cs`)

- `D032_ProtectedArtifact_IsAcceptedWhenInfohashMatches`
- `D032_ProtectedArtifact_WrongInfohash_IsRejected`
- `D032_ProtectedArtifact_GarbageBytes_AreRejected`
- `D032_ProtectedArtifact_FilenameContentsMismatch_IsRejected`
- `D032_ProtectedArtifact_BytesArePreservedByteForByte` (sha256 identical before/after)
- `D032_ProtectedArtifact_InvalidPasskeyMagnet_StillValidatesDescriptor`

## Build/test

- Release build: 0 warnings, 0 errors.
- Suite: **863/863** (857 + 6 new D-032 tests, no regressions).
- Canaries: NONE. Production 17/17 byte-identical vs pinned baseline.
