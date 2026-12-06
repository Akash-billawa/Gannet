# HANDOFF - TASK 0.45: Feature F4/A4 - BitTorrent v2-only detection + explicit refusal (Page 17 "What aria2 cannot do?")

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F4 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.44 ACCEPTED) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profile `097d56d9006a40899dc879721c4417a5` (`gannet-task-0.45-f4-run1-2026-11-15`) only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **986/986**; build **0 warnings / 0 errors** incl. Installer.

Requirement (Gemini roadmap, TASK 0.45): Feature F4 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.45-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation (Phases 1-4)
- **Core `BitTorrentV2Detector.cs` (new):** `IsV2OnlyMagnet(string? uri)` - magnet-scheme check + `xt`/`xt.<digits>` parameter scan (URL-decoded, case-insensitive); pure v2 iff ≥1 `urn:btmh:` topic and ZERO `urn:btih:` topics; hybrid (btmh+btih either order) is NOT v2-only. `NotSupportedMessage` = exact spec message: `"Not supported by the download engine (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces)."`; `IsNotSupportedMessage(text)` predicate for UI/audit discrimination.
- **Refusal at the choke points (no forever-probe):**
  - `TorrentPreview.BuildResult` - `meta version == 2` with missing/empty `pieces` returns `Fail(NotSupportedMessage)`. Hybrid torrents (valid non-empty pieces) parse normally.
  - `DownloadResolver.ResolveAsync` - magnet branch returns `Failed(..., NotSupportedMessage)` before any HTTP probe; `WithTorrentMetadataAsync` propagates the refusal to landing and direct resolution paths.
  - `MagnetMetadataProbe.ScanWithEngineAsync` - v2-only magnet returns the refusal IMMEDIATELY without spawning a probe engine.
  - `DownloadManager` (engine submission, defense in depth) - v2-only magnet at `RunSharedTorrentJobAsync` refused BEFORE any engine interaction (row → Error exact message; audit `bit-v2-refused: {url} (v2-only magnet)`); pure v2 cached descriptors refused before `aria2.addTorrent` (audit `bit-v2-refused: {url} (v2-only .torrent descriptor)`).
- **Hybrid magnet parsing:** `MagnetLink.TryParse` now skips valid btmh `xt` topics instead of failing the whole magnet; the v1 `btih` extractor works with btmh first or btih first; indexed `xt.N` for both topics recognized; unknown URN namespaces still fail closed; v1 behavior preserved for non-hybrid magnets (suite parity).
- **UI:** status area shows "Resolution failed / Not supported by the download engine (BitTorrent v2-only torrent has meta version = 2 and no v1 pieces)." with the red "not resolved" chip; Start disabled; zero probe spinner, zero retry affordance on this path.
- **Unit pins (+8) and full suite 986/986; goldens byte-identical.**

### Live verification - disposable `097d56d9006a40899dc879721c4417a5` (`gannet-task-0.45-f4-run1-2026-11-15`)
Fixture infra relaunched + verified before the run (HTTP 41802, tracker 18999, v1 seeder 6977, multitier seeder 6978, hybrid seeder 6980 serving `gannet-hybrid-v1v2.torrent`, infohash `8865b18931…`, payload `gannet-payload-large.bin` (600 KB); fixtures `gannet-v2-only.torrent` (pure v2) and `gannet-hybrid-v1v2.torrent` generated programmatically).
- **TEST A PASS** - `magnet:?xt=urn:btmh:1220aaaa…aaaa&dn=v2only-magnet` -> refusal text with the exact spec message in the status area; Start disabled; **zero probe engine spawned**; `downloads.json` never created; no row queued.
- **TEST B PASS** - `http://127.0.0.1:41802/gannet-v2-only.torrent` -> identical refusal; Start disabled; descriptor never fetched to disk; no probe; no row.
- **TEST C PASS** - hybrid magnet (`btmh`+`btih`+`tr=` to the loopback tracker): NOT refused; probe resolved; file list shown (`gannet-payload-large.bin · 600 KB`); job submitted (gid `d1d2905e6a3e447b`); downloaded from the loopback v1 seeder; **State=3 Completed**; payload sha256 `E0749AC9…` = fixture byte-for-byte. Hybrid `.torrent` URL: same acceptance path; job submitted (gid `a0fc4c3b000e29d3`); downloaded from the hybrid seeder; **State=3 Completed**; payload sha256 identical.
- **TEST D PASS** - harness retired; `netstat` clean; production `%LOCALAPPDATA%\Gannet` **13/17 byte-identical** vs `task023-prod-baseline.json`; `test-run.json` sentinel absent; markers NONE; orphans untouched; `dist\SetupGannet.exe` untouched; 4 evidence PNGs carry valid `89 50 4E 47` magic; suite 986/986; build 0/0; no Git operations.

### Environment incidents (honest)
- Fixture processes died mid-run (power-state reaping family). Both downloads had Completed and payloads verified byte-identical before the processes vanished.
- A hybrid magnet without `tr=` honestly showed "Still waiting for the swarm — more peers may be needed" (zero peers, no tracker); with the loopback tracker it resolved. Not a defect.
- First hybrid magnet attempt confirmed the refusal gate does NOT misfire on hybrids (it resolved through probe → file list).

## 2. Release readiness (final)
- Suite **986/986**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- AT-11 untouched (F1..F3 scopes unchanged and re-verified live at 0.42/0.43/0.44). Page-17 v2-refusal contract enforced with hybrid support proven end-to-end. v1 NOT GO (gates: AT-01 production install awaits owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (this task). Remaining: **F5** A5 (router-forwarding helper + Copy), **F6** A6 (4 missing Page-4 warning copies), **F7** B5 (allocation by volume + probe), **F8** B4 (adapter VPN guard), **F9** B1 (presets + line speed), **F10** B2 (per-torrent overrides), **F11** B3 (speed schedule), **F12** B6 (Stalled state), **F13** B7 (tracker file import), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16** C1 (separate torrent engine process), **F17** C2 (peer/tracker inspector), **F18** C3 (watch folder), **F19** C4 (seed-existing-files), **F20** C5 (redacted export/import), **F21** C6 (SegmentSizeProbe flake) — v2.

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A/B (exact spec message verbatim in the status area, Start disabled, zero probe spawned, zero rows), TEST C (hybrid acceptance proven end-to-end for BOTH hybrid magnet and hybrid .torrent with sha256-identical payloads), the defense-in-depth engine guard + audit lines (wired; intentionally never fires via the UI because the resolver gate refuses first), the `MagnetLink.TryParse` btmh tolerance change with preserved v1 semantics, the 8 new unit pins + updated hybrid-order test, hygiene (13/17, sentinels NONE, markers NONE, orphans, installer untouched), and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only.
