# HANDOFF - TASK 0.16: D-029 Descriptor & Session Artifact Protection

Date: 2026-11-14 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Objective: eliminate plaintext tracker credentials in Gannet-managed torrent descriptors and engine session artifacts. **D-027/D-028 not reopened; AT-11, D-023..D-026, R-01 untouched. No installer rebuilt. No git operations/commits. Existing uncommitted work preserved.**

---

## 1. D-029 disposition: VERIFIED (with one explicitly unverified leg)

**Persistence elimination is VERIFIED end-to-end** (unit + app-level). The **restart + re-download** round-trip after a second restart could not be repeated in this session (the loopback BT probe announced but never completed metadata - the same probe instability this campaign has shown throughout). Per instruction, that leg is **NOT VERIFIED**, not claimed.

## 2. Complete artifact inventory (before -> after)

| Artifact | Before | After |
|---|---|---|
| `journal/<id>.state.json.torrent` | plaintext announce-list incl. passkey | `gannet-descriptor-v1:` + DPAPI over the .torrent bytes; decrypts transparently in memory |
| `cache/metadata/<infohash>.torrent` | plaintext (aria2 writes it) | same protection; probe re-protects in place right after aria2 writes it |
| `sessions/aria2-session.txt` | aria2-written magnet/torrent URIs with passkey | magnet submitted **credential-free** for payload jobs; sanitizer drops any credential-bearing lines at engine start, shutdown and app startup |
| `downloads.json` / `.bak` / `settings.json` | D-027 protected (query params) | **extended to path-embedded credentials** (`/announce/<passkey>`); legacy plaintext re-protected on relaunch |
| Descriptor backups / temp files | none persisted (direct writes) | atomic temp+replace everywhere; no descriptor backups are written |
| External `.torrent` inputs (user dialog) | plaintext by nature | unchanged (user's own files, not Gannet-managed) |

## 3. Root cause and exact files changed

**Root cause:** no protection step existed on (1) descriptor stores, (2) the aria2 session file, (3) payload-job magnet submission, (4) path-embedded credentials (query-parameter-only design of D-027).

**New files:**
- `src/Gannet.Core/Engine/SessionSanitizer.cs` - drops credential-bearing lines; audited (`session-sanitized-<n>`); atomic replace.
- `src/Gannet.Core.Tests/DescriptorSessionTests.cs` - 12 focused tests (synthetic canaries; raw-byte scans).

**Changed files:**
- `src/Gannet.Core/Engine/TorrentDescriptorStore.cs` - v1 protected format; `TryRead` handles v1 + legacy plaintext; `MigratePlaintext`; `WriteAbsolute` (cache); atomic writes.
- `src/Gannet.Core/Engine/Aria2Engine.cs` - `AddTorrentAsync` submits a credential-free magnet.
- `src/Gannet.Core/Models/TrackerSecret.cs` - path-segment protection (`IsCredentialSegment`: >= 24 URL-safe chars, digit+letter, not a 40/64-hex infohash); wired into Protect/Unprotect/Redact/ContainsPlaintextSecret/HasSecretParameter/RemoveSecretParameters.
- `src/Gannet.Core/Engine/MagnetMetadataProbe.cs` - re-protects the cache artifact after aria2 writes it.
- `src/Gannet.Shell/SharedAria2Engine.cs` - sanitizer before `--input-file` use and after `aria2.saveSession`.
- `src/Gannet.Shell/DownloadModels.cs` - D-029 migration wired into `DownloadStore.Load` (descriptors + session file).

## 4. Protection / storage format and migration

`gannet-descriptor-v1:` + base64(DPAPI `CurrentUser` ciphertext of the original .torrent bytes). In-memory consumers always get the original bytes back (decrypt is transparent at the store seam). Migration detects plaintext (bencode shape), validates (must parse), DPAPI-protects, atomically moves into place, idempotent, keeps the descriptor untouched on any failure (audited, never stranded).

## 5. Before / after raw-byte canary scans

Canaries: `SYNTHETIC-PASSKEY-D029-query-cafe` and `SYNTHETIC-PASSKEY-D029-path-babe`.
**Before (legacy profile):** present verbatim in `downloads.json`, `downloads.json.bak`, `settings.json`, and in the sibling + cache descriptors.
**After (this task's profiles):** raw-byte + percent-encoded scan of every file -> **NONE**. Only `dpapi-v1` / `gannet-descriptor-v1:` markers remain.

## 6. Descriptor round-trip and infohash evidence

Round-trip byte-identical; infohash (`dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`), private flag and announce-list preserved across protected storage and restore (see `DescriptorSessionTests` D029-01..03 and app runs).

## 7. Session-file evidence

`sessions/aria2-session.txt` = **0 bytes** after clean shutdown (payload jobs carry no tracker). Sanitizer verified to drop credential-bearing lines by unit test and is also run at startup and after `saveSession`.

## 8. Restart / recovery evidence

Restart after close restores the row as Completed; refresh dialog opens with the decrypted magnet; payload re-download hash `AA3019A6...` == fixture (verified on the first fresh cycle and on the path-embedded cycle). **Re-download after a second restart: NOT VERIFIED** (loopback BT probe unstable this session; announced but never fetched metadata).

## 9. Public / private / HTTP regression

Public tracker URLs and ordinary URLs are unchanged (path-embedded heuristic excludes non-credential-shaped segments and 40/64-hex infohashes). Private fixture reached the tracker and completed (payload hash verified). HTTP downloads do not touch aria2 at all (Gannet's SegmentedDownloader) - no interaction.

## 10. Build and suite

`dotnet build -c Release` -> 0 errors / 0 warnings. `dotnet test` -> **829/829 passed** (0 failed, 0 skipped; +12 new D-029 tests).

## 11. Production-integrity checks (before and after)

All 17 tracked `%LOCALAPPDATA%\Gannet` files byte-identical to the task-start baseline at task end (baseline captured before any launch; rechecked after). Browser manifests untouched; HKCU Run key unchanged; real Downloads untouched; no Gannet process left running; **TASK 0.14/0.15 incident files NOT modified**.

## 12. Remaining exposure / limits

1. aria2 writes the session mid-run (bounded by `--save-session-interval` = 30 s); scrubbed at engine start, shutdown and startup. A mid-run window remains by nature of aria2's design.
2. The magnet metadata probe must carry the live credential into the session file while the probe runs (the swarm only reveals metadata to trackers the magnet points at) - bounded by probe duration, scrubbed at the same boundaries.
3. Production profile NOT migrated (task rule). Migrating legacy plaintext descriptors there is safe (same code path, dry-runable, atomic, idempotent) but was not authorized; the next fresh launch of the installed build would run the same migration automatically.

## 13. Confirmation

The user's production profile was **read only for integrity checks, never migrated, never rewritten**. TASK 0.14/0.15 incident files untouched. No installer rebuilt, not deployed. **No git operations or commits** at any point. R-01 not actioned. D-023..D-026, D-027, D-028 not reopened.

## 14. Confirmation (scope)

No other task started; no installer; no git operations. Control returned to ChatGPT.
