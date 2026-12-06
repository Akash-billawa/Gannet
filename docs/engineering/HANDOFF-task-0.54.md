# HANDOFF - TASK 0.54: Feature F13/B7 - Tracker List File Import + Effective Tier Display (spec pages 2, 8, 18, 19, 23)

Date: 2026-11-16 - Executor: OpenCode (Gemini-driven loop; Feature F13 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.53 ACCEPTED) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` disposable profile `0e8411ca30e348b6831ae442ff2de2cd` (`gannet-task-0.54-f13-live`) only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); fixture processes stopped at task end; ports 41802/18999/6977 clean. Suite **1088/1088** (+11 task pins); build **0 warnings / 0 errors** incl. Installer; goldens byte-identical.

Requirement (Gemini roadmap, TASK 0.54): Feature F13 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.54-2026-11-16/`.

## 1. What was delivered, honestly

### Implementation
- **Core `TorrentTrackerFileImporter.cs` (new):**
  - `ImportFromFile(string filePath, string? existingBlock, bool allowWildcardStar = false)`:
    - **1 MiB** size cap (larger files refused cleanly with a clear message);
    - Reads UTF-8 text; strips lines starting with `#` and blank lines; merges with `existingBlock` via order-preserving, case-insensitive deduplication (comma-split tolerated like the persisted form);
    - Fallback mode (`allowWildcardStar: false`): every line must pass `TorrentTrackers.IsValidAnnounce` (http/https/udp; no commas, spaces, control chars). Excluded mode (`allowWildcardStar: true`): additionally accepts `*` (clears every native tracker);
    - If any line is malformed, the import **fails atomically**: `IsValid = false`, `InvalidEntries` lists the offending lines, `ErrorMessage` names them; the caller's box is never mutated on failure.
- **Core `TorrentEffectiveTiers.cs` (new):**
  - `ParseFromTellStatusJson(JsonElement)` / `ParseFromTellStatusNode(JsonNode?)`: reads `bittorrent.announceList` (string[][]) into tiers; drops malformed sections;
  - `ComputeEffectiveTiers(nativeTiers, excludedTrackersBlock, fallbackTrackersBlock, isPrivate)`: isPrivate -> native tiers verbatim; else exclusions applied to the native tiers first (`*` clears all native tiers, exact-URI matches removed, tiers that become empty are dropped), then each deduplicated valid fallback URI is appended as its own singleton tier - even if that URI was also excluded ("entries are added after exclusions run, so an exclusion cannot remove them");
  - `FormatTiersForDisplay(tiers)`: "Tier 1: uri1, uri2" lines, zero health/status claims; `EffectiveTiersCaption = "Effective announce tiers (tried in tier order; aria2 does not report per-tracker health)"`.
- **Shell `SettingsDialog` (Torrents page, trackers area):**
  - New **Import...** buttons for FallbackTrackers (`TorrentImportFallbackTrackersButton`) and ExcludedTrackers (`TorrentImportExcludedTrackersButton`, allows `*`) with matching Names. Click -> standard `Microsoft.Win32.OpenFileDialog` (`Text files (*.txt)` + all files) -> importer:
    - success: box replaced with merged, deduplicated, order-preserving block (round-trips as comma-joined persisted form);
    - failure: existing inline crimson banner `TorrentTrackerErrorLine` (LiveSetting=Assertive) names the invalid lines; the box is left untouched.
  - `SettingsEffectiveFallbackTiersPreview` - live read-only TextBlock (AutomationId) rendering the configured Fallback block as singleton tiers ("Fallback tiers preview (each configured fallback is its own later tier; only public torrents)"); visibility collapses to zero valid lines; refreshes on every TextChanged and on dialog load.
  - Save path: Fallback trackers normalized strictly (unchanged behavior); **Excluded trackers now normalized by a star-tolerant local normalizer** (`*` alone is legal in that list - aria2's `bt-exclude-tracker=*` contract); the inline malformed-tracker save guard likewise accepts `*` in Excluded only.
- **Shell `AddTrackersDialog` + `MainWindow`:** the context-menu "Add Trackers" dialog now shows a read-only effective-tiers section (`TorrentEffectiveTiersCaption` + `TorrentEffectiveTiersList`, AutomationIds, matching Names) - populated by `MainWindow.ComputeEffectiveTiersSummaryAsync` before the dialog opens:
  - **Live path**: `aria2.tellStatus(gid)` `bittorrent.announceList` (exact - aria2 composes it); when parseable, its tier structure is displayed;
  - **Offline path**: cached descriptor `.torrent` via `TorrentDescriptorStore.TryRead(journal, infohash)` + `TorrentPreview.Parse` (native BEP-12 tiers) -> `ComputeEffectiveTiers` with current exclusion/fallback settings;
  - `(no tiers)` for descriptor-less magnet rows.
  - Per the spec, NO green/red "tracker health" dots anywhere; every surface carries the caption text only.
- **Core `TorrentSettingsValidator`:** `*` accepted in the Excluded trackers list only; Fallback stays strict.
- **Unit pins (+11, suite 1088/1088)** in `TorrentTrackerImportTests.cs`: importer merge/dedup/comments/blanks; malformed-line atomic failure; 1 MiB cap; file-not-found; `*` accepted for excluded import; `*` rejected for fallback import; tellStatus JSON parse + display format (no health vocabulary); exclusions-before-fallbacks (exact URI removal; empty tier dropped); `*` clears native tiers while fallbacks still appended; fallback that also appears in the excluded block is STILL appended; private => verbatim; duplicate fallback deduped.

### Live verification - disposable profile `0e8411ca30e348b6831ae442ff2de2cd` (`gannet-task-0.54-f13-live`), --test-mode; loopback HTTP 41802 / tracker 18999 / seeder 6977
- Pre-seeded `settings.json` via the two-step launch-patch-relaunch flow (disposable profile, settings restored by removal): FallbackTrackers = `http://fallback-one.test/announce,http://fallback-two.test/announce`; fixture job `gannet-test-single.torrent` submitted, completed (State=3).
- **RPC readback of the completed job's tellStatus** (`aria2.tellStopped`, params `[0, 10]`): `bittorrent.announceList == [["http://127.0.0.1:18999/announce"], ["http://fallback-one.test/announce"], ["http://fallback-two.test/announce"]]` - native tier first, each fallback its own later tier, exactly as aria2 documents (FallbackTrackers emitted as `bt-tracker` only because the fixture is public).
- **TEST A PASS:** row context menu -> "Add trackers..." -> effective-tiers section renders; UIA sees the caption and the list; the list shows Tier 1/2/3 matching the RPC readback byte-for-byte; **no health dots**; screenshot `gannet-0.54-testA-tiers.png`.
- **TEST B PASS:** Settings -> Torrents -> Fallback trackers -> **Import...** -> picked curated `tracker-list-import.txt` (with `#` comment + blank lines + duplicate URLs) -> box shows the merged, deduplicated, order-preserving list (pre-existing `fallback-one/two` + imported `imported-fallback-one/two`); **malformed import leg:** `tracker-list-bad.txt` (`ftp://bad.tracker/announce`, `not-a-uri`) -> crimson banner appeared naming the invalid URLs (LiveSetting=Assertive), box unchanged; screenshot `gannet-0.54-testB-settings.png`.
- **TEST C/D/E PASS:** app/fixtures closed; ports clean; production **13/17 byte-identical** vs `task023-prod-baseline.json`; zero task-0.54 markers; orphans 21064/28728/23384 ALIVE; installer untouched; evidence PNGs `89 50 4E 47`; suite **1088/1088**; build 0 warnings / 0 errors incl. Installer.

### Environment honesty (verified on this run)
- One **transient single-test failure** in one suite run (`DownloadResolverTests.MultipleEquallyScoredCandidates_AreAmbiguousNotSilentlyPicked` - `HttpListener.Start()` in the HTTP fixture server) did not reproduce; suite green 1088/1088 on re-run.
- One **misclick** opened the per-torrent bulk-overrides dialog instead of Add trackers; cancelled; no state changed.
- The Settings preview paints on **TextChanged**; on initial dialog load it is refreshed via `LoadTorrentWorking()` (no stale paint).
- `aria2.tellStopped` with `[]` params returns HTTP 400 - the offset/count form `[0, 10]` is the supported call shape (probe confirmed).
- **No golden maps touched** - the Import buttons open `OpenFileDialog`; no new bt-* emissions; Excluded `*` only flows verbatim to `bt-exclude-tracker=*` (aria2's own contract; documented in the export options path). AT-10 exclusion semantics or invariants unchanged.
- **Feature inventory update:** F13 (this task) complete; remaining **F14** (B8: `.aria2` cleanup + 3-choice delete), **F15** (B9: diagnostics copy) - v1/v1.1; **F16-F21** - v2. Public CLIs: suite 1088/1088.

## 2. Release readiness (final)
- Suite **1088/1088**; build 0/0 incl. Installer; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; fixture swarm restored.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. For the reviewer (Gemini)
Claims to re-accept: TEST A (Add trackers dialog effective tiers: UIA AutomationIds `TorrentEffectiveTiersCaption`/`TorrentEffectiveTiersList`, caption text exact, Tier 1/2/3 exactly matching the RPC `tellStopped` readback, zero health/status dots, screenshot), TEST B (curated file with comments/dupes imports merged+deduped; malformed file rejected atomically with crimson banner, box untouched; screenshot), TEST C/D/E (cleanup; production 13/17; orphans; installer untouched; PNGs valid; suite 1088/1088, build 0/0). plus the `bt-exclude-tracker=*` end-to-end legality and the `TorrentTrackerFileImporter`/`TorrentEffectiveTiers` contracts. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only; the one relaunch cycle needed to pre-seed FallbackTrackers in the disposable settings.json was honest bookkeeping and is restorable by profile removal.
