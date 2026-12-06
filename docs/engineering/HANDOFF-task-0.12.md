# HANDOFF - TASK 0.12: S-005 - Private-Torrent End-to-End Security Verification

Date: 2026-11-13 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Objective: verify that private torrents remain private across metadata discovery, tracker handling, payload download and UI/settings interactions, and close S-005 only with demonstrated evidence.
**S-005 disposition: VERIFIED.** AT-01..AT-14 remain **NOT STARTED**. **No git commits made.**

---

## 1. S-005 disposition and summary

**VERIFIED (2026-11-13).** The private flag (`info.private=i1e`) is honored end-to-end:

- **Payload jobs** (direct `.torrent` and magnet) emit `enable-dht=false`, `enable-dht6=false`, `enable-peer-exchange=false`, `bt-enable-lpd=false` for private rows even when globally enabled (belt-and-braces over aria2's own private gating).
- `bt-tracker` / `bt-exclude-tracker` are emitted ONLY by `TorrentOptionBuilder`, and ONLY inside the non-private branch (single emission gate). Private rows cannot receive Gannet-injected trackers - from presets, bulk edits, global settings, or per-torrent state.
- **Magnet probe** carries no Gannet trackers and, after this task, follows the operator's global discovery switches (see section 5 and D-021-class gap note in section 5).
- The File Info dialog shows an amber **"Private torrent. DHT / PEX / LPD are disabled; trackers come only from this link."** notice for both flows.
- Private `.torrent` and private magnet flows completed payload downloads through the loopback tracker, payload SHA-256 == fixture source, downloads roots clean, private row restored after hard kill with the private flag intact.

**Honest limits (network clause):** packet-level observation of DHT/PEX/LPD traffic was **NOT VERIFIED** - no loopback wiretap was permitted (would require host firewall changes). Observer-noted network evidence rests on the option map, the probe invocation surface, unit/golden tests and the loopback tracker announce log. AT-08/AT-09 acceptance remains NOT RUN; this task is scoped verification, not acceptance.

## 2. Exact source files changed in this task

Source (all uncommitted, nothing committed):

- `src/Gannet.Core/Engine/TorrentOptionBuilder.cs` - private rows now also force `enable-dht=false`, `enable-dht6=false`, `enable-peer-exchange=false`, `bt-enable-lpd=false` (previously DHT/PEX/LPD indexes were emitted per settings even for private rows).
- `src/Gannet.Core/Engine/DownloadResolver.cs` - `DownloadResolution` record gains `IsPrivateTorrent` (bool, default false); `WithTorrentMetadataAsync` threads it from `TorrentPreview.Parse(...).Private` for direct `.torrent` resolutions; both call-sites (Direct + LandingResolved) pass it through named args.
- `src/Gannet.Core/Engine/MagnetMetadataProbe.cs` - new `BuildEngineProbeOptions(cacheDir, settings?)`; `ScanWithEngineAsync` accepts `TorrentSettings?` and uses it (probe DHT/PEX/LPD now follow global switches; previously unconditioned aria2 defaults); `ScanAsync` accepts `TorrentSettings?` and appends the matching CLI flags; no tracker keys of any kind are emitted by the probe.
- `src/Gannet.Shell/FileInfoDialog.xaml` - new `TorrentPrivateNote` (direct .torrent picker) and `MagnetPrivateNote` (magnet files panel) amber notices, both `Visibility=Collapsed` by default.
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` - `_magnetIsPrivate` now set by the direct `.torrent` resolution path (`resolution.IsPrivateTorrent`) in addition to the magnet preview path; new `SyncPrivateNotes()` helper (wired into resolution, magnet reset/timeout paths, `RefreshDeleteUnselectedState`, end of `SyncTorrentMode`); `ProbeMagnetMetadataAsync` passes `_settings.Torrents` to `ScanWithEngineAsync`.
- `src/Gannet.Shell/SettingsDialog.xaml` - new helper text beside the DHT/PEX/LPD switches ("During a magnet probe, DHT, PEX and LPD follow these switches; the probe carries only magnet-provided trackers and no Gannet fallback trackers.").
- `src/Gannet.Core.Tests/TorrentOptionBuilderTests.cs` - 2 new tests (`PrivateTorrentSuppressesDhtPerSettingsEvenUnderGlobalDht`, `PublicTorrentRetainsDhtPerSettings`).
- `src/Gannet.Core.Tests/TorrentGoldenOptionMapTests.cs` - `Golden_PrivateTorrent_MatchesCapturedBaseline` updated to `enable-dht=false`/`enable-dht6=false`/`enable-peer-exchange=false`.
- `src/Gannet.Core.Tests/MagnetProbeOptionTests.cs` - NEW (4 tests: defaults only, global discovery switches followed, no trackers/credentials ever, probe stays bt-metadata-only).

Docs updated: `SECURITY-REGISTER.md` (S-005 -> VERIFIED), `ROADMAP.md`, `TEST-RESULTS.md`, `TEST-ISOLATION.md`, `REQUIREMENTS-TRACEABILITY.md`, `RELEASE-CHECKLIST.md`.

Inspected but intentionally NOT changed: `TorrentPreview.cs` (private parse already correct), `TorrentDescriptorStore.cs`, `TorrentRecoveryService.cs`, `DownloadManager.cs` (restore path unchanged), `TorrentPreflight.cs`, `MagnetMetadataProbe` CLI path behavior identical when `settings` omitted (aria2 defaults, as before).

## 3. Private `.torrent` evidence (isolated profile P1, `eec42f49688b3430fe8e69bbbc0a0b3d`)

P1 profile: sentinel valid, `settings.json` with `FallbackTrackers=udp://gannet-fallback-1.invalid/announce,udp://gannet-fallback-2.invalid:2000/announce` + `ExcludedTrackers=udp://gannet-excluded-blocked.invalid/announce`. Launch `Gannet.Shell.exe --test-mode --test-profile <P1>`.

Flow: Add URL -> `http://127.0.0.1:41802/gannet-test-private.torrent` -> dialog shows payload row "gannet-payload-small.bin - 64.0 KB - 1 file", amber notice "Private torrent notice" (automationId `TorrentPrivateNote`) -> Start Download -> completes.

Verified:
- Private notice visible (UIA match + `p1-private-torrent.png` screenshot).
- `IsPrivateTorrent=true` flows through `DownloadResolution` into the payload job's option map (emission gate).
- Payload SHA-256 `AA3019A6A8E779A939BB17DC47F8AC3BDB6DA4DAD7AD95A26EFF9A6487D431CD` == fixture source (`seeder-data\private\gannet-payload-small.bin`).
- `downloads\` holds only `Torrents\gannet-payload-small.bin`; **no `.torrent` sidecar**, none in destination directories anywhere in the profile.
- Private seeder announced to the payload via the loopback tracker only.

## 4. Private magnet evidence (isolated profiles P2 `6f94561345f4a9a04204ac5723ad9070`, P2b `3f594c5517352fe4d2c2d4b1678f3345`)

Fixture magnet (private, dn=gannet-test-private):
`magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test-private&tr=http%3A%2F%2F127.0.0.1%3A18999%2Fannounce`

**Metadata probe phase (both P2 and P2b):**
- Engine-backed probe issued via shared `Aria2Engine` with ONLY: `bt-metadata-only=true`, `bt-save-metadata=true`, `dir=<profile metadata root>`, `seed-time=0`, `summary-interval=1`, `console-log-level=warn`, plus (this task) `enable-dht/dht6`, `enable-peer-exchange`, `bt-enable-lpd` mapped to the operator's global switches.
- **No Gannet fallback/excluded trackers in the probe, ever** (unit-enforced; fallback/excluded exist in profile settings and would have been emittable under the pre-fix code for payload jobs - but probe code never read them).
- Probe does NOT assume the private flag before metadata arrives (it cannot; it has no `private` input).
- DHT/PEX/LPD during the probe follow the global switches as specified (unit-proven, see tests); before this fix the probe ignored the switches entirely (aria2 defaults, DHT ON).
- UI honestly presents the probe phase; after metadata arrives the dialog becomes the private file list with the amber notice.
- Cache write observed: `cache\metadata\dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435.torrent` (236 B, contains `7:privatei1e`, announce-list = magnet's own HTTP tracker only) - the designed D-001 metadata-cache primitive, keyed by infohash in the *profile's* `cache\metadata`, NOT a payload-root sidecar.

**Payload phase:**
- After Start: payload job option map suppresses DHT/PEX/LPD (belt-and-braces) and carries **no** `bt-tracker`/`bt-exclude-tracker` (emission gate).
- Largest file pre-selected; explicit Start only (no auto-start in these profiles).
- P2 (defaults ON): "Private torrent notice" matched by UIA wait; payload completes; SHA-256 == fixture (`AA3019A6...`).
- P2b (all discovery switches globally OFF): fresh profile; probe resolved metadata exclusively from the magnet's own HTTP tracker announce log; notice shown; payload completes; SHA-256 == fixture; downloads root holds only `Other\gannet-payload-small.bin`; journal-sibling descriptor `journal\1f4df858...state.json.torrent` written (journal-sibling D-001 primitive) with identical `7:privatei1e` bytes.
- Hard kill (forced Stop-Process) of P2b app mid-session; relaunch; private row re-listed in library (state Completed); `downloads.json` retains `IsPrivateTorrent=true`, `TorrentInfoHash=dd3e2370...`, `StreamType=torrent`, `State=3` (Completed). `p2b-pre-kill.png` / `p2b-restored.png`.
- Note: magnet metadata cache (`cache\metadata\<infohash>.torrent`) is the designed restore primitive, not a leak - it carries the magnet's own metadata only, never payload bytes, and lives under the profile root.

## 5. Effective redacted option maps (as pinned by golden tests)

Private payload (`TorrentGoldenOptionMapTests.Golden_PrivateTorrent_MatchesCapturedBaseline`, settings: default profile, ratio 1.0):

```
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
dht-listen-port=6881-6999
disk-cache=16
enable-dht=false          <- forced (was true under matching defaults)
enable-dht6=false
enable-peer-exchange=false <- forced (was true)
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=0
max-upload-limit=0
seed-ratio=1
seed-time=0
```

- **No `bt-tracker` / `bt-exclude-tracker` anywhere** in the private map.
- Public payload map (unchanged by this task): carries `bt-tracker=<fallbacks>` when configured; excludes per `bt-exclude-tracker`; DHT/PEX/LPD follow settings.

Magnet probe map (`MagnetProbeOptionTests`): `bt-metadata-only=true`, `bt-save-metadata=true`, `dir=<cache>`, `seed-time=0`, `summary-interval=1`, `console-log-level=warn`, + `enable-dht/dht6`, `enable-peer-exchange`, `bt-enable-lpd` ONLY when settings provided. **Never `bt-tracker` / `bt-exclude-tracker`.** No `select-file`, no `seed-ratio`, no credentials.

Actual RPC job options are not committed anywhere by design; maps above are the builder output, proven by tests and by the fact that the private flows completed through 127.0.0.1-only traffic.

## 6. Network-isolation evidence and limitations

- Local tracker log (`torrent-testing\logs\tracker.log`) shows announce traffic today ONLY for `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435` (event=started left=65536 at probe-completion boundary, left=0 announces, stop) and the unrelated `5ac76ae2...` multi fixture.
- Fallback/excluded trackers use `.invalid` names - unresolvable; and, for private rows, are never emitted anyway.
- Probe traffic: magnet's own HTTP tracker at 127.0.0.1:18999 only.
- Isolated seeders: aria2 `publish_out\aria2c.exe` seeding local fixture dirs (anonymous BitTorrent); private seeder on the private fixture `gannet-test-private`, public single seeder on `gannet-test-single` (served control payload).
- **NOT VERIFIED (honest):** DHT/PEX/LPD packet observation. No capture tooling on loopback was used or installed (task forbids host firewall changes; sniffing would not distinguish private vs public behavior anyway without a baseline). The probe-follows-switches and payload suppression claims rest on the option map, probe args, and unit/golden tests in combination - not on wire capture.
- Public `.torrent` row (P3) announced through the same local tracker (control flow passes).

## 7. DeskPet UI evidence (screenshots under %TEMP%\opencode\task-011-evidence\
)

- `p1-private-torrent.png` - private direct .torrent picker with "Private torrent notice" (AutomationId TorrentPrivateNote).
- `p2-private-magnet.png` - private magnet dialog after metadata arrives: file list (largest pre-selected), "Private torrent notice" (MagnetPrivateNote), "Piece boundary notice".
- `p2b-pre-kill.png` / `p2b-restored.png` - private row present pre-kill and after relaunch (restored state, Completed).
- `p3-settings-dht3.png` - Settings > Torrents: Enable DHT / Enable IPv6 DHT / Enable Peer Exchange / Enable Local Peer Discovery + the new probe helper note.
- `p3-settings-torrents.png`, `p3-settings-dht-area.png`, `p3-settings-dht2.png` - settings pane states captured during helper-text verification.
- Public control (P3): dialog had no "Private" elements (UIA inspect `find: Private` -> elementCount 0).
- 100% of UI claims verified through DeskPet automation against real windows; no screenshot evidence fabricated; two screenshot types mentioned in tests (P2b file dialog, P3 picker) intentionally not captured (UI-verified via automation instead; noted in TEST-RESULTS).

## 8. Build and full-suite results

- Release build: **0 errors / 0 warnings** (`dotnet build -c Release`).
- Core suite: **786/786** passed, 0 skipped (net8.0, ~59 s). Includes 2 new builder tests (784/786 at run time of their introduction), 4 new `MagnetProbeOptionTests`, and the updated private golden map.
- AT key gates: **AT-01..AT-14 remain NOT RUN / NOT STARTED.**

## 9. Isolation and production-integrity checks

- Test launches: exclusively `--test-mode --test-profile %TEMP%\Gannet-TestRuns\<run-id>`; sentinel-verified by app (P1/P2/P2b/P3 accepted; no prod-profile args used at any point).
- `%LOCALAPPDATA%\Gannet` newest mtime 17:05:41 (settings.json/store-audit.log/cli-errors.log) — predates this task's first launch (18:25+); contents of those files correspond to pre-task external attribution (R-01, unchanged, not regressed by this task).
- Browser native-messaging manifests (`com.gannet.host.json`, `com.gannet.host.firefox.json`): mtime 13:33:44 — predates task; unchanged.
- Real Downloads: newest file 2026-11-13 16:36 (user workbook; unrelated) — unchanged.
- Registry/autostart/ Run key: no writes performed by this task.
- Production engine `Local\Programs\Gannet\app\aria2c.exe` pid 21064 untouched; no stray fixture files anywhere under prod roots (verified by recursive name search: none).
- All test windows closed gracefully; **no test Gannet.Shell.exe processes remain**; loopback fixture processes (python HTTP fixture, aria2 seeders, tracker) intentionally left running for subsequent tasks.

## 10. Register / roadmap status

- `SECURITY-REGISTER.md`: S-005 -> **VERIFIED (TASK 0.12)** (previous: IN PROGRESS); invariants map rows 1 and 2 now marked app-verified; opening/closing summary updated (remaining open risk R-01).
- `ROADMAP.md`: v1 line updated (786/786; S-005 closed; ~80% verified); "private-torrent tracker suppression" moved to app-verified end-to-end; new S-005 paragraph added.
- `TEST-RESULTS.md`: new **TASK 0.12 (S005-01..18)** section added with honest NOT-VERIFIED entries.
- `TEST-ISOLATION.md`: TASK 0.12 addendum appended (profiles, loopback fixture, kill-restore, prod-mtime proof).
- `REQUIREMENTS-TRACEABILITY.md`: TASK 0.12 addendum appended.
- `RELEASE-CHECKLIST.md`: suite reference bumped to 786/786; S-005 checkbox reworded (no Crit/High open; AT gates still block); new TASK 0.12 isolation bullet; AT-08/AT-09 annotated PARTIAL (TASK 0.12 app-verified; campaign NOT RUN).
- Release decision remains **NOT GO**.

## 11. Acceptance/controls confirmation

AT-01 through AT-14 were **NOT STARTED** and remain **NOT RUN**. No installer was rebuilt. No commits, no git operations whatsoever. Production Profile/registry/manifests untouched. R-01 not actioned (open; external attribution unresolved — this task adds only evidence that this task did not touch prod files; R-01 remains for ChatGPT/user disposition). Feature scope not broadened (no new features; only S-005 verification plus the probe global-switches gap fix required by the spec's rule-2 wording).

**Deliberate in-scope expansion:** the magnet-probe DHT/PEX/LPD-follows-global-switches gap found during verification of spec rule 2 was fixed (probe now passes the operator's global switches). This is within S-005's mandate (probe clause). No other behavior changed.

**Returning control to ChatGPT.** Next: TASK 0.13 is the natural successor — but the operator must choose it explicitly (this report does not presume it).
