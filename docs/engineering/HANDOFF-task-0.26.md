# HANDOFF — TASK 0.26: D-032 Protected Descriptor Reuse Fix

Date: 2026-11-14 — Executor: OpenCode — Status: complete; control returned to ChatGPT.

Scope honored: D-032 only. No installer rebuild. No Git operations. No production-profile modifications. D-001/D-026/D-029/D-030/D-031 behavior unchanged. Working-tree changes preserved (102 entries before, 103 after — expected).

## 1. D-032 disposition: **VERIFIED**

Second-chance artifact lookup (`PickCachedInfoHashArtifact`) verified the filename-suggestions case but parsed raw DPAPI bytes. Fix: second-chance reuse through `TorrentDescriptorStore.TryReadBytes` — authenticated, infohash-verified, fail-closed.

## 2. Source files changed

- `src/Gannet.Core/Engine/MagnetMetadataProbe.cs` — new `TryReadCachedArtifact(cacheDirectory, magnetUri) : byte[]?`; removed fragile `PickCachedInfoHashArtifact` raw-parse path; both artifact-preference paths now decode through the authenticated descriptor reader. No other code path touched.
- `src/Gannet.Core.Tests/MagnetMetadataProbeArtifactTests.cs` — 6 new D-032 tests:
  - `D032_ProtectedArtifact_IsAcceptedWhenInfohashMatches`
  - `D032_ProtectedArtifact_WrongInfohash_IsRejected`
  - `D032_ProtectedArtifact_GarbageBytes_AreRejected`
  - `D032_ProtectedArtifact_FilenameContentsMismatch_IsRejected`
  - `D032_ProtectedArtifact_BytesArePreservedByteForByte`
  - `D032_ProtectedArtifact_InvalidPasskeyMagnet_StillValidatesDescriptor`

No other source changes (R1 only; R2 and out-of-scope changes not made — evidence did not demand them).

## 3. How authenticated decoding works in this path

`TryReadCachedArtifact(cache, magnet)` resolves the magnet's requested infohash, locates `<cache>/<InfoHash>.torrent` (lowercased, filename never trusted by itself), reads the bytes, and passes them to `TorrentDescriptorStore.TryReadBytes(bytes, expectedInfoHash: hash)`. `TryReadBytes` validates the `gannet-descriptor-v1:` marker (or legacy plaintext), DPAPI-unprotects, parses fail-closed, and verifies the parsed infohash equals the requested infohash. Only then do callers see decoded bytes — never DPAPI ciphertext.

## 4. Infohash validation evidence

Live TEST G (wrong filename for a valid descriptor — parse/hash mismatch) refused with no file list, Start stays disabled, no descriptor touched. Unit tests cover wrong-infohash and filename-contents-mismatch rejection. Descriptor sha256 unchanged across repeated TEST C probes.

## 5. Tracker / passkey handling evidence

- Cached payload: reuse of the descriptor never leaks magnet tracker/passkey — trackers come from the submitted magnet at download time. Verified live (TEST H): same infohash with `tr=18999/announce` probed against the anonymous tracker while `tr=18904/announce?passkey=SYNTHETIC-PASSKEY-D030-query-test` probed against the authenticated one — both resolved instantly from the cached descriptor. The probe announce for the 18999-magnet appeared on the 18999 tracker (peer `6be1ab05…` `event=started`), the 18904-magnet's on 18904.
- Wrong-passkey magnet: tracker logs `announce refused (missing or wrong passkey) from 127.0.0.1` — no passkey material recorded; failure class is network-level, never cache-collision.
- Canary scans (`SYNTHETIC-PASSKEY`, `query-test`, `path-test`) recursive over `%LOCALAPPDATA%\Gannet`: **NONE**.
- Reused metadata does not alter the infohash; file list identical across reuses.

## 6. TEST A–I results

| Test | Result |
|---|---|
| A (fresh probe, private magnet) | Resolved; descriptor sha256 `429ee8cf…` recorded |
| B (immediate repeat) | Resolved; descriptor sha unchanged |
| C (3× Refresh) | All resolved; descriptor sha unchanged every probe |
| D (restart + same magnet) | Resolved; no new/replaced descriptor |
| E (direct .torrent regression) | Download completes; duplicate diagnostic (D-024) preserved; Start blocked correctly |
| F (corrupted cached descriptor) | Fail-closed refusal; artifact untouched; app stable; no raw DPAPI bytes parsed |
| G (wrong infohash filename) | Fail-closed; never resolved; mismatch — no cache reuse |
| H (tracker variation) | Preview shows instantly in both configurations; announce ties to submitted magnet's tracker |
| I (network failure vs cache collision) | Wrong passkey = tracker refusal (network class), not the cache-collision message; retry recovers after seeder restart |

## 7. Full test results

- Release build: **0 errors, 0 warnings**.
- Suite: **863/863 passed** (857 + 6 new D-032 tests).
- D-001/D-026/D-029/D-030/D-031 behavior: no code changes; suite green (their tests included).
- D-024 magnet UI regression live-verified (duplicate row path, blocked Start with inline reason). D-025 long-path regression: suite green (RejectsTargetPathExceedingMaxPath + RejectsTargetPathExceedingMaxPathViaTorrentMemberPath + boundary/drive-root legs).
- Production byte-identity: **17/17 identical** to pinned baselines.
- Canaries: **NONE**. No passkey material in logs or stores.

## 8. Tracker/passkey report notes

Trackers/passkeys flow only from the explicit magnet at submit time; the reused descriptor is a keyed artifact of the metadata pipeline (D-029) and is never used to auto-populate tracker announce information or passkey material into rows/logs. Reused metadata is used solely to enumerate files for the dialog and for `--select-file`; it does not authorize a download (Start pressed by user with the magnet as supplied).

## 9. Remaining limitations / notes

- Probe outcome is network-bound when the payload swarm is unavailable; a refusal only occurs after a completed swarm fetch proves the artifact invalid/unreadable (it cannot happen for a valid cached descriptor with R1).
- `PickMetadataArtifact` remains the first preference for a freshly-written plaintext artifact; the fix only adds the authenticated second chance when aria2 left no fresh file.
- No new defect evidence produced that would justify reopening D-024/D-025/D-029/D-030/D-031.

## 10. Files changed

- `src/Gannet.Core/Engine/MagnetMetadataProbe.cs`
- `src/Gannet.Core.Tests/MagnetMetadataProbeArtifactTests.cs`
- Docs: `DEFECT-REGISTER.md` (D-032 row), `TEST-RESULTS.md`, this file, `evidence/task-0.26-2026-11-14/EVIDENCE.md`.

## 11. Final disposition

**VERIFIED.** D-032 is fixed by R1; live tests A–I; suite 863/863; production untouched.

Control returned to ChatGPT.
