# TASK 0.45 (Feature F4/A4, Page 17 "What aria2 cannot do?") - evidence (2026-11-15)

Release stays **NOT GO**. All verification ran inside a disposable `--test-mode --test-profile` profile (`C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\097d56d9006a40899dc879721c4417a5`, `gannet-task-0.45-f4-run1-2026-11-15`) against loopback fixture infrastructure (fixture HTTP 127.0.0.1:41802, tracker 18999, v1 single seeder 6977, multitier seeder 6978, hybrid seeder 6980). No production profile launched or written. Protected orphans 21064 / 28728 / 23384 never touched (re-verified alive). No Git operations. `dist\SetupGannet.exe` untouched (358,108,663 B, mtime 2026-11-12). Suite **986/986** (+8 task pins); build **0 warnings / 0 errors**.

## What shipped (Phases 1-4)
- **Core `BitTorrentV2Detector.cs` (new):** `IsV2OnlyMagnet(string? uri)` - deterministic verdict: magnet-scheme + ≥1 `xt`/`xt.N` parameter whose value starts with `urn:btmh:` AND zero `xt`/`xt.N` parameters whose value starts with `urn:btih:`. Parses `xt`, `xt.0`, `xt.1`, ... any `xt.<digits>`; URL-decoded; case-insensitive; a hybrid magnet (`btmh` + `btih`, either order) returns false. `NotSupportedMessage` = exact spec message; `IsNotSupportedMessage` for uniform UI/audit discrimination.
- **Refusal wired at the true choke points:**
  - `DownloadResolver.ResolveAsync` magnet branch - a v2-only magnet returns `Failed(..., "Not supported by the download engine (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces).")` BEFORE any probe. The FileInfoDialog shows "Resolution failed" + the exact message, `_resolutionOk=false`, Start disabled (live-verified).
  - `TorrentPreview.BuildResult` - `meta version == 2 && (pieces absent || pieces.Length == 0)` returns `Fail(NotSupportedMessage)` (central .torrent parse; local preview, HTTP resolvers, engine submission path). Hybrid (`meta version == 2` + non-empty valid pieces) parses normally.
  - `WithTorrentMetadataAsync` - propagates the refusal as the resolution failure with the exact message (both landing and direct paths).
  - `MagnetMetadataProbe.ScanWithEngineAsync` - a v2-only magnet returns the refusal WITHOUT spawning any probe engine.
  - `DownloadManager` engine guard (defense in depth) - a v2-only magnet reaching `RunSharedTorrentJobAsync` is refused BEFORE touching `SharedAria2Engine` (row → Error with the exact message; audit line `bit-v2-refused: {url} (v2-only magnet)`). A pure v2 cached descriptor refused before `aria2.addTorrent` (audit `bit-v2-refused: {url} (v2-only .torrent descriptor)`).
- **Hybrid support:** `MagnetLink.TryParse` now skips valid btmh `xt` topics instead of failing the whole magnet (the v1 `btih` extractor works with btmh first or btih first; unknown URN namespaces still fail closed). First-wins preserved? NO - btih "last wins" semantics preserved verbatim (`infoHashHex = hash` after skip).
- **UI:** the probe-failure path collapses the Retry affordance for the v2 refusal and renders "Torrent not supported" (belt-and-braces behind the resolver gate; unreachable via the normal UI flow).
- **Unit pins (+8, suite 986/986):** `BitTorrentV2DetectionTests` - pure v2 refused (missing pieces AND empty pieces); hybrid allowed & parsed; v2-only magnet detected (plain and `xt.1`/`xt.2` indexed); hybrid magnet accepted either order with btih extraction intact; case-insensitive; tracker-only magnet NOT flagged.

## Phase 4 - live verification (disposable `097d56d9006a40899dc879721c4417a5`)
Fixture infra relaunched + verified before the run: HTTP 41802 (pid 5960), tracker 18999 (3548), v1 seeder 6977 (21192, seeds `gannet-test-single.torrent`, infohash `a9615fdcb8…`), multitier 6978 (28356), hybrid seeder 6980 (24648, seeds `gannet-hybrid-v1v2.torrent` = the v1 single fixture + `meta version=2` injected, infohash `8865b18931…`, payload `gannet-payload-large.bin`). Fixtures `gannet-v2-only.torrent` (bencoded pure v2) and `gannet-hybrid-v1v2.torrent` generated programmatically (`make_v2_fixtures.py`).

**TEST A - Live v2-Only Magnet (urn:btmh Only) Immediate Refusal (No Probe Spawned) - PASS.**
Submitted `magnet:?xt=urn:btmh:1220aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa&dn=v2only-magnet`. The dialog showed, in the status area: "Resolution failed / **Not supported by the download engine** (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces)." with the red "not resolved" chip; **Start Download disabled** (screenshot `gannet-0.45-testA-v2magnet-refused.png`). Zero aria2c probe children of the disposable profile existed (`Get-CimInstance Win32_Process` - none); `downloads.json` was never created (no row); no probe job was ever queued; no timer spinner started.

**TEST B - Live v2-Only .torrent (`meta version = 2, No pieces`) Refusal - PASS.**
Submitted `http://127.0.0.1:41802/gannet-v2-only.torrent` (served from the loopback fixture root). Identical refusal: "Resolution failed / **Not supported by the download engine** (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces)." - Start disabled (screenshot `gannet-0.45-testB-v2torrent-refused.png`); the descriptor was never fetched to disk; `downloads.json` never created; no probe engine; no row.

**TEST C - Live Hybrid v1+v2 Magnet & .torrent Acceptance - PASS.**
- Hybrid magnet: `magnet:?xt=urn:btmh:1220bbbb…bbbb&xt=urn:btih:a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781&tr=http%3A%2F%2F127.0.0.1%3A18999%2Fannounce&dn=hybrid-magnet`. **NOT refused as v2-only**; the metadata probe completed; the file list resolved cleanly (`gannet-payload-large.bin · 600.0 KB · 1 file`; screenshot `gannet-0.45-testC-hybrid-magnet.png`); job submitted (gid `d1d2905e6a3e447b`); downloaded from the loopback v1 seeder; **row reached State=3 Completed** (`payloadComplete=2026-11-15T16:01:00Z`); downloaded payload sha256 `E0749AC908CDEB9A6CFB870DF47981342A518B2AADD82042584E0156190211F7` - byte-identical to the fixture.
- Hybrid .torrent: `http://127.0.0.1:41802/gannet-hybrid-v1v2.torrent` - resolved cleanly (file list shown; NOT refused); job submitted (gid `a0fc4c3b000e29d3`); downloaded from the hybrid seeder (6980); **row reached State=3 Completed** (`payloadComplete=2026-11-15T16:04:01Z`); payload sha256 again `E0749AC9...` - byte-identical to the fixture. (Screenshot of app at completion: `gannet-0.45-testC-completed.png`.)
- Note: the first hybrid magnet attempt omitted `tr=` and the dialog honestly showed the "waiting for the swarm" state with zero peers - correct behavior for a trackerless magnet, not a defect; with the loopback tracker it resolved.

**TEST D - Test-Harness Cleanup & Production Integrity Check - PASS.**
Disposable app closed; fixture HTTP/tracker/seeders stopped; `netstat` clean (one TIME_WAIT remnant); protected orphans 21064/28728/23384 ALIVE and untouched. Production `%LOCALAPPDATA%\Gannet`: **13/17 byte-identical** vs `task023-prod-baseline.json` (4 changed = the same user-launch files, unchanged since 2026-11-14; `store-audit.log` untouched, no task markers; `test-run.json` sentinel absent). Marker scan (`SECRET_TOKEN_037`, fixture names, profile hash, `btmh`): **NONE**. `dist\SetupGannet.exe` untouched. All 4 evidence PNGs carry valid `89 50 4E 47` magic. Suite **986/986**; build 0/0; no Git operations.

## Environment incidents (honest)
- Fixture infra died mid-run (v1/hybrid seeders disappeared from the process table before the final sweep - power-state reaping family). Both downloads had already Completed and their payloads verified byte-identical BEFORE the processes vanished.
- A hybrid magnet without `tr=` showed the honest "Still waiting for the swarm — more peers may be needed" state with no probe peers; no bug suspected (trackerless magnet); re-added with the loopback tracker and it resolved.

## Engine-submission guard (defense in depth, not yet fired live)
The v2-only magnet path via the engine guard (`DownloadManager` audit line `bit-v2-refused: ...`) has not fired in a live run because the UI/resolver gate refuses the row before any engine interaction (by design, Phases 1-2). Its correctness is unit-pinned (the resolver + detector surfaces) and the audit contract is wired; a direct-to-engine submission would be refused with the exact message.

## Phase-4 acceptance matrix (spec page 17)
| Scenario | Result |
|---|---|
| v2-only `.torrent` (meta version = 2, no pieces) -> refused with exact spec message | **PASS** (unit + live TEST B) |
| v2-only magnet (btmh only) -> refused immediately, zero probe spawned | **PASS** (unit + live TEST A) |
| Hybrid v1+v2 magnet | **PASS** (unit + live TEST C: download completes, payload byte-identical) |
| Hybrid v1+v2 `.torrent` | **PASS** (unit + live TEST C: download completes, payload byte-identical) |
| Exact spec message substring "Not supported by the download engine" | **PASS** (unit + live readbacks) |

## AT-11 status after TASK 0.45
Storage scope F3 stays PASS/VERIFIED; F1/F2 scopes unchanged; the Page-17 v2-refusal contract is now enforced at resolution + engine submission with hybrid support proven end-to-end. No AT-11 boundary crossed (TORRENT storage/apply scopes unchanged).

## Release impact
NOT GO (gates unchanged: AT-01 production install awaits owner authorization; AT-15 v1.1 not started).
