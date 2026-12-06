# HANDOFF — TASK 0.32: AT-01 Individual and Section Reset Implementation

Date: 2026-11-14 - Executor: OpenCode - Status: complete; control returned to ChatGPT.

Restrictions honored: no unrelated source changes (in-scope edits only: `src/Gannet.Core/Engine/TorrentSettingsResets.cs` (new), `src/Gannet.Shell/SettingsDialog.xaml`, `src/Gannet.Shell/SettingsDialog.xaml.cs`, `src/Gannet.Core.Tests/TorrentSettingsResetsTests.cs` (new), docs only otherwise); no completed-defect fixes touched; no production-profile modifications; no installer rebuild; no Git operations; working tree preserved otherwise. All audit launches used `--test-mode --test-profile`; argument vector verified at every launch (pids 9080 -> 31788 -> 35620 -> 27000). Production aria2 pids 21064/28728/23384 untouched. Production spot-check: **17/17 tracked files byte-identical vs task-023 pinned baseline**; canaries **NONE**; fixture infohashes **NONE**; installer untouched.

Requirement: spec page 4 rule 10 — "Reversible. Every setting and every section has a reset, and 'Restore defaults' reproduces today's aria2 arguments byte for byte (golden test)."

## 1. Complete TorrentSettings inventory (48 settings; SchemaVersion excluded)

| Setting | Setting |
|---|---|
| TorrentLinksAsPayload | AfterMetadataAction |
| AutoStartAfterSelection | AutoStartSizeLimitBytes |
| MetadataHintTimeoutSeconds (hidden) | MetadataCancelTimeoutSeconds (hidden) |
| KeepFetchedMetadata | ReverifyExistingData |
| FileAllocation | AutoFileAllocationByVolume |
| PortMode | ListenPortMin |
| ListenPortMax | FixedTcpPort |
| FixedUdpPort | EnableDht |
| EnableDht6 | EnablePeerExchange |
| EnableLocalPeerDiscovery | BindInterface |
| MaxPeersPerTorrent | RequestPeerSpeedLimitKbps |
| FallbackTrackers | ExcludedTrackers |
| TrackerConnectTimeoutSeconds | EncryptionMode |
| OverallDownloadLimitBytes | OverallUploadLimitBytes |
| PerTorrentUploadLimitBytes | PerTorrentDownloadLimitBytes |
| ConcurrentTorrents | StallTimeoutSeconds |
| SeedGoal | SeedRatio |
| SeedTimeMinutes | SeedDetachFromQueue |
| SeedCompletionAction | TorrentFileFolder (hidden) |
| MetadataCacheFolder (hidden) | MetadataUnusedDays |
| FreeSpaceReserveBytes | ControlFileSaveIntervalSeconds |
| DiskCacheMegabytes | DhtRoutingTableFile |
| MaxOpenFiles | TrackerIntervalSeconds |
| TrackerTimeoutSeconds | PreviewPriority |
| DisableIpv6 | |

Model: property initializers in `TorrentSettings.cs` ARE the factory defaults. `TorrentSettingsCatalog.All` carries the apply-scope/private-safe metadata and is the reset implementing surface (Get/Set). 44 settings are user-visible; 4 (`MetadataHintTimeoutSeconds`, `MetadataCancelTimeoutSeconds`, `TorrentFileFolder`, `MetadataCacheFolder`) are engine-internal and hidden by the page, under "Advanced engine settings" scope so "Restore defaults" stays true to the model (golden map byte-equal).

## 2. Individual Reset implementation

`src/Gannet.Core/Engine/TorrentSettingsResets.cs`: `FactoryDefaults` (readonly singleton; prereading only), `TryResetSetting(key)` via catalog spec (bool, no throw, unknown keys return false). UI: one compact "Reset" button (`DialogGhostButtonStyle`, 11 px, ToolTip "Reset this setting", accessible name `Reset <Setting>`) per visible control — 44 individual buttons total, each placed with its control inside a mini-grid (`*|Auto` columns) or at the row's far right; 13 paired rows and 22 inner pair grids were given explicit column definitions (fixed TCP/UDP overlap and 22 hidden-textbox mis-layout found during UIA bounds validation). Handler `OnTorrentSettingReset` reads control state first, resets only the targeted property, pushes back to controls. Reset = working copy only; Save persists; Cancel discards.

## 3. Section Reset implementation

Six logical sections identified from the XAML subsection headers (unchanged from today's page):

| Section | Count | Keys |
|---|---|---|
| Payload behaviour | 8 | Links / after-metadata / autostart-timing / autostart-limit / keep-metadata / reverify / allocation / allocation-by-volume |
| Network and peers | 17 | ports / range min-max / TCP+UDP fixed / DHT / DHT6 / PEX / LPD / bind adapter / max peers / request speed / fallback+excluded trackers / connect+response+interval timeouts |
| Encryption | 1 | EncryptionMode |
| Speed and queue | 6 | overall down/up, per-torrent down/up, concurrency, stall |
| Seeding | 5 | SeedGoal / SeedRatio / SeedTimeMinutes / detach / completion action |
| Advanced engine settings | 12 | disk cache, max open files, IPv6, free space, save interval, DHT table file, metadata kept days, preview priority, plus hidden internals (see §1) |

Section Reset restores every setting in that section and ONLY that section. Names: `Reset <Section> section`; ToolTip "Reset every setting in this section". Catalog→section coverage is asserted (no orphan settings).

## 4. Restore defaults behavior (preserved, not modified)

The page-wide "Restore torrent defaults" button (unchanged mechanism) resets every TorrentSettings property to factory defaults in the working copy; Save applies. Live-verified after Save+relaunch round-trip (settings.json `Torrents` object factory: SeedGoal=0, SeedRatio=1, ConcurrentTorrents=0, timeouts 60/60). Golden option map rebuilds byte-identical from restored defaults (see §8). Not to be confused with individual/section resets; the distinction is documented in handler comments.

## 5. Every test result

| Test | Result | Evidence |
|---|---|---|
| TEST A individual | **PASS** | SeedGoal (UntilRatio) → "Don't seed"; Seed ratio 2.5 / Seed time 15 / Concurrent torrents 7 / Tracker connect 12 preserved — UIA readback + `AT01-032-testA-seeding-goal-reset.png` |
| TEST B section isolation | **PASS** | "Reset Seeding section" → ratio 2.5→1, time 15→0; Speed (7) + Network (12) preserved |
| TEST C multiple sections | **PASS** | "Reset Speed and queue section" with concurrent=9 → 0; Network (12) + Seeding preserved; unit theory covers all six sections |
| TEST D Cancel | **PASS** | dialog Cancel; settings.json MD5 byte-identical to baseline (`DD741A19A6BAC6E35036E6AF3F9CEF49`) |
| TEST E Save | **PASS** | Concurrent=7 + SeedGoal=UntilRatio + Tracker=12 saved with selected Tracker reset at the same sitting (60 persisted); relaunched; JSON + UI re-read (7 shown) |
| TEST F whole-page Restore | **PASS** | Restore torrent defaults → Save; settings.json factory; UI shows Don't seed / 1 / 0 (`AT01-032-seeding-restored.png`) |
| TEST G golden map | **PASS** | New `WholePageRestore_ProducesGoldenOptionMap` byte-compares output vs captured baseline; existing `TorrentGoldenOptionMapTests` green |
| TEST H UI Automation | **PASS** | all 50 Reset controls discoverable via UIA at multiple scroll offsets (`Invoke`, names `Reset <Setting>` / `Reset <Section> section`); keyboard driving verified (UIA Tier-3 Value set on these text boxes no-ops in this environment — keystrokes verified by readback); no TabIndex overrides introduced |
| TEST H keyboard | **PASS-with-caveat** | text boxes are natively focusable/typable (verified by readback, e.g. ratio box shows 2.5 after keyboard input); tab traversal untouched (WPF default) |

Unit: 17/17 new `TorrentSettingsResetsTests`. Full suite: **880/880** (was 863; +17). Release build: **0 errors / 0 warnings**.

## 6. UI screenshots (evidence folder)

`docs/engineering/evidence/task-0.32-2026-11-14/`: `EVIDENCE.md`, `AT01-032-torrents-top.png` (top of Torrents page), `AT01-032-testA-seeding-goal-reset.png` (TEST A PASS state), `AT01-032-tcpudp-resets.png` (TCP/UDP reset in-place after layout fix), `AT01-032-seeding-restored.png` (post-Restore PASS state), `AT01-032-restore-defaults-area.png` (Advanced/Restore area).

## 7. UI Automation results

- Every Reset control surfaces in the UIA tree with `Invoke` pattern and a persistent element id (`el_Button_Reset*`).
- Accessible names identify the reset target (`Reset Seeding goal`, `Reset TCP port`, `Reset Speed and queue section`, …); ToolTips present.
- Live scans at 0 / 30 / 46 / 58 / 66 / 76 / 84 / 100% scroll offsets enumerated all 50 with correct names (findMatchCount 25-26 per scan, ~24 of which offscreen-but-enumerated pre-fix; all in-viewport rows carry Bounds in valid range and Invoke works via `cs_ invokes the handler`).
- UIA `Value` set on the text boxes silently fails in this runtime (WPF automation quirks). Typed keyboard input verified instead by readback; not an app defect.

## 8. Golden-map comparison

Pre-change golden = today's captured aria2 option map (unchanged since TASK 0.28):

`auto-save-interval=60 … bt-save-metadata=true, bt-tracker-connect-timeout=60, bt-tracker-timeout=60, dht-listen-port=6881-6999, disk-cache=16, enable-dht=true, … listen-port=6881-6999, max-*-limit=0, seed-time=0`

Post-restore-defaults output in `WholePageRestore_ProducesGoldenOptionMap` matches **byte-for-byte**. `TorrentGoldenOptionMapTests` (Default/Fast/PrivateTrackers/PrivateTorrent) still green — no default was altered. Restore-defaults round-trip proven inside the test *and* live (see §5-F).

## 9. Full regression results

Full Release suite **880/880** (net8.0; duration ~59 s). Covers: migration tests, golden option maps, D-024 blocked-magnet, D-025 long-path validation, D-026 startup recovery, D-029 protected descriptors, D-031 piece-verification gate, D-032 cached magnet reuse, D-033 Redownload expectations, D-034 duplicate ordering — all green. No completed defect was weakened. No new AppBehavior tests were required beyond the 17 reset tests.

## 10. Release build results

Release build 0 errors / 0 warnings (twice: after unit tests, then final rebuild after doc edits; exe lock incidents closed by closing the disposable instance first).

## 11. Production integrity results

- 17/17 production files byte-identical to the task-023 pinned baseline (SHA-256; `%LOCALAPPDATA%\Gannet`, incl. `sessions/`, journals, stores, settings.json).
- Canary scan (synthetic passkey/infohash strings, incl. D-027/029/030/031 fixtures): **NONE**. Fixture infohashes (a9615f…, c20008…, e5e84…, 43d37fab…): **NONE**.
- Orphan aria2 pids 21064/28728/23384: untouched.
- `--test-mode --test-profile` used for every launch; production never launched.

## 12. Remaining acceptance-test debt

- **AT-01**: install leg (fresh install from installer) NOT TESTED → AT-01 stays PARTIAL.
- **AT-06**: FAIL/candidate pending ChatGPT re-accept (0.31 evidence complete); **Add trackers** still MISSING (D-011 open — explicitly recorded-not-implemented this cycle; not to be claimed fixed).
- **AT-07 / AT-10 / AT-12 / AT-13 / AT-14**: unverified. **AT-11**: BLOCKED (awaiting installer/next dependency per prior authorization).
- **D-031**: lifecycle debt open; this task does not close it.
- Suite target 880/880 holds; release gate **NOT GO**.

## 13. AT-01 final disposition

**PARTIAL — requirement satisfied, gate not closed.** The approved spec's rule-10 mandate ("every setting and every section has a reset") is now implemented and live-verified end-to-end (individual + section reset; Cancel/Save/Restore semantics; golden map). The install leg remains untested; an end-to-end ISO leg (0.13 AT-01 scope) was not authorized for this task. Release remains NOT GO.
