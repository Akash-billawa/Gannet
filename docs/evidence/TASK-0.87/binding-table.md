# TASK 0.87 — §0 binding pass (B1–B20)

Spec v1.1 (`573E945D4BC6915CB25BEE59933CDEEECA00453B8FC49E9B22545E2055FC8B23`). Performed BEFORE feature code. Full 64-hex SHA256 for 1,541 anchored files in `build/binding-hashes.txt`; key hashes inline below. All three contradictions raised as CRs and adjudicated (AD-87-01/02/03) before implementation. No self-acceptance.

| # | Contract | File + line (confirmed shape) | SHA256 (full; see binding-hashes.txt) | Status |
|---|---|---|---|---|
| B1 | Legend F6 row + panel allocation | `FEATURE-ID-LEGEND.md:15` was `F6 | Bitfield tiers | BLOCKED`; `:21` stale "TASK 0.86"; `:47-53` panel list; third F6 at `TorrentWarningCopyHelper.cs:3` | `E9D96BC3…EDA8A` | **GO after AD-87-02**: row re-scoped to "Bitfield Tiers & Streaming Piece Prioritization", `:21` → 0.87, `PANEL-PIECE` allocated, §C collision added |
| B2 | bt-prioritize-piece capability (critical) | Bundled `aria2c.exe --version` = 1.37.0; `--help=bt-prioritize-piece` = `head[=SIZE],tail[=SIZE]`, SIZE default 1M, Tags `#bittorrent`, NO sequential; `stream-piece-selector=inorder` is `#http,#ftp`. `OptionClassification.cs:23-27,140-144` → RESTART_RESUME | `CB92485D…D2D` | **GO — RESTART_SCOPE, head/tail-only, no sequential** (AD-87-01) |
| B3 | Format/default | `TorrentOptionBuilder.cs:75-83` `head=1M`/`tail=1M`; `:271-276` explicit value preferred; `TorrentOverridesDialog.xaml.cs:190` "Restarts torrent"; test `:104` | `044AD73C…8FD`, `E4C0FAF8…D21` | GO — percent→bytes `head=H,tail=T` is new; aria2 default 1M for metadata-pending |
| B4 | select-file all-or-nothing | `aria2 --help=select-file` index list only; `OptionClassification.cs:45,53`; `TorrentPerTorrentOverrides.cs:19,68-69` | `CB92485D…D2D`, `8AA09AEC…437` | GO — no per-file priority |
| B5 | getFiles at apply time | `Aria2Engine.cs:252-254` `GetFilesAsync` → `aria2.getFiles` | `E95ADF10…B5A` | GO — wrapper exists; no apply-time call site yet (F6 supplies fileSize from row) |
| B6 | Observer narrow keys; bitfield forbidden | `ObserverPollScheduler.cs:7,10-15,21-24` "Narrow keys only - no bitfield, no getPeers"; `HealthService.cs:129-141` | `12947DDA…631`, `D5ED59D6…CB4` | GO — `PieceNarrowKeys.Consumed = []`; F6 does not widen cadence |
| B7 | On-demand bitfield read precedent | `TorrentInspectorDialog.xaml.cs:111,115`; `TorrentPeerInspector.cs:81`; `HealthPanel.xaml:32`; `HealthService.cs:144-147` | (in binding-hashes.txt) | GO — inspector-only, never polled |
| B8 | Gate API | `TorrentActionGatePolicy.cs:10-72`: cool-down 300, daily cap 6, flaps 3/600 s, `EffectiveLevel`, `Evaluate`, reasons | `A3D0A3CA…335` | GO |
| B9 | changeOption restart semantics | `OptionClassification.cs:144`; `RestartResumeApplier.cs:27-35,70-102`; `TorrentOverridesDialog.xaml.cs:880-900`; `SettingsService.cs:346` | `CB92485D…D2D`, `36F237AE…5E` | **GO after AD-87-03**: persist + Gate-reconnect via `RestartTorrentRowAsync`, journal `restart_required=true` |
| B10 | Production composition root | `SettingsService.cs:114-117` (Health precedent); added `:119-134` `Piece = new PiecePriorityHost(...)` + `DownloadManager.PiecePriorityHook`; `PiecePriorityHost.cs:10-15,24` | `36F237AE…5E`, `9F5E7672…F7D` | **GO** — ctor `(String, TorrentJournal)`, no C1; runtime proof DP-07 |
| B11 | No C1 contributor | `ICapContributorProvider.cs:7-13`; contributor IDs `balance.f4`/`watchdog.f25`/`scheduler.f19`/`rules.f18`/user-explicit/profile-active; `PiecePriorityHost.cs:14` | (in binding-hashes.txt) | GO — no piece-priority contributor |
| B12 | aria2 CANNOT list | `SPEC-25-P0-FOUNDATION.md:3,108`; 0.85 binding-table:20; bundled `--help` live-probe | (in binding-hashes.txt) | **CANNOT — documentation-derived + live-probe, not repo-anchored** (AD-87-03), same posture as 0.85/0.86 |
| B13 | Versioned atomic store + redactor | `HealthStore.cs:9-15`; `JournalRedactor.cs:11-17`; `TorrentJournal.cs:78`; reused by `PiecePriorityStore.cs` | `E8C5341E…662`, `8CC737DF…429` | GO |
| B14 | Linter classes | `LinterDomain.cs`, `LinterRegistry.cs`, `LinterRules.cs` (F10 per legend) | `2E40E7C1…163` | **GO after AD-87-03** — spec v1.0 said F7/F9 (mislabel corrected); no new class |
| B15 | Build-order phase | `TorrentSharedVocabulary.cs:130-139`: Phase 2 "Engine & Doctor Casebook" = F1-F6 | `1B666D19…065` | GO — F6 maps to Phase 2; no new phase |
| B16 | AT-01 / exact hint / AT-13 | `Task086HealthTests.cs:603-670`; `TorrentWarningCopyHelper.cs:18-19`; `MainWindow.xaml:441`; `PANEL-PIECE` free (no XAML collision) | `E9D96BC3…EDA8A` | GO — `PANEL-PIECE` allocated per AD-87-02; AT-13 guard R-87-47 |
| B17 | Harness / TRX baseline | `TASK-086-core.trx`: 2200; `TASK-086-installer.trx`: 4; new test files `Task087PiecePriorityTests.cs` / `Task087IntegrationTests.cs` | `ACCA11D8…209`, `D146FE6C…E5` | GO — new suite 2256 = 2200 + 56; Installer 4/4 |
| B18 | Governance verbatim | AD-82-02 `0.82 final-classification.txt:5`; GOV-83-03; GOV-85-03 `0.85 final-classification.txt:35-36` | (in binding-hashes.txt) | GO |
| B19 | Pattern anchors | `HealthHost.cs:10-15,24`; `BalanceHost.cs:16-30`; `WatchdogHost.cs:17-33`; `DownloadManager.cs:58-79` hooks; read-only vs actuation separated | (in binding-hashes.txt) | GO — F6 is first per-torrent Gate actuator; no new loop (G11) |
| B20 | Encoding integrity | `TASK-0.87-SPEC.md:118-119`; scan `build/encoding-scan.txt` | `573E945D…8B23` | CLEAN — only pattern-definition line hits |

## Self-audit (GOV-85-03)
§5 rows recounted = 56; declared = 56 (42 unit + 14 integration; integration set exactly {10,12,13,14,19,24,25,26,27,29,32,36,37,38}). §6 rows recounted = 20; declared = 20 (6 UI / 6 REAL-ENGINE / 8 API). Retained-unmapped = none. Arithmetic holds; held by author (Qwen) and independently by implementer.
