# HANDOFF - TASK 0.34: AT-10 & D-010 Closure + AT-06 Re-Acceptance Consolidation

Date: 2026-11-14/15 - Executor: OpenCode - Status: implementation + live verification complete; control returned to Gemini for re-acceptance.

Restrictions honored: in-scope edits only (`src/Gannet.Core/Engine/TorrentTrackers.cs` - new `NormalizeBlock`; `src/Gannet.Core/Engine/TorrentPreview.cs` - additive `AnnounceList`; `src/Gannet.Shell/SettingsDialog.xaml[.cs]` - inline `Tracker validation error` line + read/save normalization + `OnOk` tracker pre-check refusal; `src/Gannet.Core/Engine/TorrentSettingsValidator.cs` - shared `TorrentTrackers.IsValidAnnounce`; `src/Gannet.Core.Tests/GrabberFtpListingTests.cs` - deterministic cancellation (test-side only); `src/Gannet.Core.Tests/TorrentAnnounceListTests.cs` - new; docs). No touch to D-033/D-034/D-035/D-011. No production-profile launch (all audit instances `--test-mode --test-profile`); no installer rebuild; no Git operations (read-only). Production: 13/17 byte-identical (4 files, unchanged 2026-11-14 21:49-22:10 local, zero task markers); sentinels NONE; fixture infohashes NONE; orphan aria2 pids 21064/28728/23384 untouched.

Requirement (Gemini Architectural Roadmap "TASK 0.34 (AT-10 & D-010 Closure + AT-06 Re-Acceptance Consolidation)"): close the two AT-10 gaps - malformed rejection unreachable in-app; announceList tier order NOT VERIFIED - and assemble the single unified AT-06 re-acceptance matrix; bonus: stabilize the GrabberFtpListingTests flake.

## 1. Phase 1 (recon findings)

- DEFECT-REGISTER D-010 (P3 OPEN): tracker fallback injection lacked exclusion-first/tier verification vs binary announceList.
- Settings -> Torrent FallbackTrackersBox/ExcludedTrackersBox existed with accessible names; `ReadTorrentWorking()` trimmed but never deduped; invalid entries flowed to `TorrentSettingsValidator` -> `MessageBox` refusal (visible but not CrimsonBrush and not matching the 0.33 F1 pattern); **no inline error surface existed**.
- `TorrentPreview` parsed announce/private/pieces but not BEP 12 announce-list; Gannet never reorders the .torrent's native tiers (aria2 does tier selection natively for the payload job) - the risk was flattening/dropping tiers in Gannet's own views/tests, which did not exist.
- AT-06's remaining ding items: Add trackers (D-011) - closed 0.33; Redownload (D-033) - closed 0.30; diagnostics (D-034) - closed 0.30; detection legs - closed 0.29/0.31. What remained is documentation and the unified acceptance matrix.

## 2. Phase 2 (implemented)

- `TorrentTrackers.NormalizeBlock(string?)` - trims, tolerates comma/newline separators, validates via shared `IsValidAnnounce` (http/https/udp), order-preserving case-insensitive dedup, returns (Normalized, Invalid).
- `TorrentPreview.AnnounceList` - `IReadOnlyList<IReadOnlyList<string>>`, tiers preserved verbatim (order + intra-tier); malformed tiers dropped; structure errors still throw. Additive; no existing consumer affected.
- `SettingsDialog.xaml`: new `TorrentTrackerErrorLine` TextBlock after the Excluded trackers row (`CrimsonBrush`, `LiveSetting=Assertive`, accessible name "Tracker validation error", `Visibility=Collapsed` until triggered).
- `ReadTorrentWorking()`: both tracker lists normalized on read (defused silent-drop risk gone; invalid lines still surfaced via collector in OnOk).
- `OnOk()`: tracker pre-check FIRST - inline CrimsonBrush error, focus back to FallbackTrackersBox, refusal, **settings.json untouched** (MD5-verified); other validator errors unchanged (MessageBox path).
- `TorrentSettingsValidator.TryParseTracker` delegates to `TorrentTrackers.IsValidAnnounce` (single rule for Settings and Add trackers).
- Reset Fallback/Excluded trackers unchanged (no validation block; factory semantics kept).
- `GrabberFtpListingTests.CrawlAsync_CancellationStopsTheCrawl`: deterministic cancel after the server registers MLSD (10 s deadline); no production FTP change.

## 3. Phase 4 (unit tests)

`TorrentAnnounceListTests.cs` (6 tests): multi-tier descriptor preserves exact tier/intra-tier order; private multi-tier preserves tiers + `Private=true`; single-announce descriptor yields empty AnnounceList; `Merge` preserves order across sources; `NormalizeBlock` dedups/tolerates commas/separates invalid/clears clean; empty/null input cleans. Suite **900/900**; Release build **0 errors / 0 warnings**.

## 4. Phase 5 (live verification, disposable profile C, harness gannet-task-0.34-at10-d010-2026-11-15)

| Test | Result |
|---|---|
| TEST A - in-app Settings malformed rejection (AT-10 / D-010) | **PASS** - `udp://tracker.example.com:1337/announce` + `ftp://malformed.invalid:21/announce` -> Save -> inline crimson error visible (automationId `TorrentTrackerErrorLine`, name "Tracker validation error"), Save refused, dialog open, settings.json MD5 `7418F31C56BA12F9AEA7BCEEE0AEDABD` unchanged, evidence `AT10-034-malformed-rejected.png` |
| TEST B - duplicate removal & valid save (AT-10) | **PASS** - 4-line input with HTTP/http case-insensitive duplicates -> Save -> settings.json `FallbackTrackers='http://127.0.0.1:18999/announce,udp://tracker.opentrackr.org:1337/announce'`; relaunch UIA readback matches; round trip verified |
| TEST B-extra - empty input + Reset | **PASS** - Reset Fallback trackers clears the box; Save; persisted `FallbackTrackers=''` (`AT10-034-reset-empty.png`); no validation block on Reset |

## 5. Phase 6 (documentation, this handoff + updates)

- DEFECT-REGISTER: **D-010 -> VERIFIED (TASK 0.34)**; D-011 cross-reference updated to point at the assembled matrix.
- RELEASE-CHECKLIST: AT-10 -> **PASS (TASK 0.34)**; AT-06 -> **CANDIDATE FOR RE-ACCEPTANCE - ALL LEGS LIVE-VERIFIED** (still not accepted for v1).
- TEST-RESULTS.md: AT-06 Re-Acceptance Matrix (unified) + TASK 0.34 block appended.
- REQUIREMENTS-TRACEABILITY.md: addendum appended.
- `docs/engineering/evidence/task-0.34-2026-11-15/`: EVIDENCE.md + PNG evidence.

## 6. AT-06 Re-Acceptance Matrix (unified) - all 2026-11-14 ding sub-checks mapped

| # | Sub-check | Evidence | Result |
|---|---|---|---|
| 1 | Queued - duplicate detected, existing row + status shown, documented actions offered | 0.29/0.31 | PASS |
| 2 | Running - duplicate detected, original job unaffected | 0.29/0.31 | PASS |
| 3 | Paused - duplicate detected | 0.29/0.31 | PASS |
| 4 | Completed - duplicate detected; payload preserved | 0.29/0.31 | PASS |
| 5 | Failed/Error - benign failing fixture; Error twin refused | 0.31 | PASS |
| 6 | Restart - duplicates blocked across restart | 0.29/0.31 | PASS (Completed leg strongest; 5-state matrix = D-031) |
| 7 | Open folder action | 0.29/0.31 | PASS |
| 8 | Download again re-fetches | 0.30 / 0.31 | PASS |
| 9 | Duplicate-infohash diagnostics ordering; Error twins refused | 0.30 | PASS |
| 10 | Add trackers where permitted | 0.33 | PASS (private rows refused at three layers) |
| 11 | No accidental duplicate job in any leg | 0.29-0.33 | PASS |

**No sub-check from the 2026-11-14 ding set remains unaddressed.** Honest limits: restart matrix strongest for Completed; swarm-level DHT/PEX/LPD observation NOT VERIFIED (announce-log + option-map evidence); AT-08/AT-09 network-level observation unchanged. AT-06 stays **FAIL / not accepted for v1** until the reviewer accepts - the matrix is assembled for sign-off, not for self-acceptance. Release NOT GO.

## 7. Honest incidents

1. `GrabberFtpListingTests.CrawlAsync_CancellationStopsTheCrawl` failed once post-0.33 suite; race root-caused and fixed test-side (deterministic MLSD-first cancel); green twice. Not an app defect.
2. Settings dialog's scroll target only materializes after the first scroll interaction; DeskPet UIA `el_*` selector requires the anchor grammar (used `anchor_to` with `aid:`/`text:` fallbacks).
3. "Save" button click outcome reports dismissed/unchanged depending on refusal vs success - verified by re-inspection + settings.json hash, not by the outcome label (same caveat as 0.33).
4. `aria2.getOption` elides false-valued keys for private jobs (standing caveat; emission unit-covered).

## 8. Production integrity

13/17 byte-identical vs task-023 pinned baseline (4 files - unchanged 2026-11-14 21:49-22:10 local, user-side app-launch pattern documented in TASK 0.23; zero task markers). sentinels NONE; fixture infohashes NONE; orphans 21064/28728/23384 untouched; installer untouched.

## 9. What remains (honest)

- Gemini re-acceptance of the AT-06 matrix (otherwise AT-06 stays NOT ACCEPTED).
- D-031 lifecycle debt (5-state restart matrix; multi-file swarm; outbox end-to-end; remaining AT legs).
- AT-01 install leg; AT-11 blocked; AT-07/AT-12/AT-13/AT-14 unverified; AT-15 NOT RUN.
- Release NOT GO.

## 1b. Pass 2 (2026-11-15) - full Phase-5 coverage

- **TEST C** announce-list Multi-Tier Live Check: multitier fixture loaded in disposable Profile C; UI row shows payload; engine job `9f163669e386409b` active; `aria2.getOption` `bt-tracker='udp://gannet-test-fallback.invalid:1337/announce'`; tier 2 reached (announce logged 01:20:24). Tier order unit-pinned; aria2 handles BEP 12 natively.
- **TEST D** Reset Compatibility: first run FAILED (banner persisted on Reset); fixed with `TextChanged`-driven banner clearing in `SettingsDialog.xaml.cs`; rebuilt 0/0; live re-verify: invalid line -> Save -> banner visible -> Reset Fallback trackers -> box cleared + banner gone (UIA enumeration empty).
- **TEST E** AT-06 Unified Sign-Off: all legs linked to existing non-blank evidence (67/67 PNGs valid); zero open defects in the AT-06 scope (D-031 remains tracked debt).
- **TEST F** Production Integrity & Sentinel Scan: 13/17 byte-identical; sentinels NONE; orphans untouched; evidence PNGs all non-blank.
- Incident honestly recorded: the first "TASK 0.34 completion report" was pasted during Gemini's generation and never reached the server; it is re-posted after pass 2 with full A-F coverage.
