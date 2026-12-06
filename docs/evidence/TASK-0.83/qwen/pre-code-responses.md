# TASK 0.83 — pre-code responses PC-83-01 / PC-83-02

Posted to reviewer before feature code (§0 gate). Both are file:line anchored; no filesystem claims by the reviewer needed.

## PC-83-01 — fact→source mapping (all 16 §2.2 facts)

Legend: (a) raw Observer/tellStatus key · (b) derived from snapshot · (c) provider-sourced.

| Fact | Class | Source (file:line) | Availability |
|---|---|---|---|
| status | (a) | ObserverPollScheduler.cs:12; TorrentStateTransitionEngine.cs:16 (`string? status`), classified :63-75 | available |
| isSeeder | (a) | raw key `seeder` — ObserverPollScheduler.cs:13; TorrentStateTransitionEngine.cs:14, IsActiveDownload :77 | available (renamed fact) |
| downloadSpeed | (a) | ObserverPollScheduler.cs:12; TorrentStateTransitionEngine.cs:13 | available |
| uploadSpeed | (a) | ObserverPollScheduler.cs:12; TorrentStateTransitionEngine.cs:13 | available |
| progressPercent | (b) | derived from snapshot completedLength/totalLength; analogous DownloadModels.cs:814-828; Unknown when totalLength=0 | derived |
| ratio | (b) | RatioLedger.cs:44-57/79-105 + RatioCalculator.cs:10-14 (uploadLength/completedLength); Gannet-computed; override 0→Unknown at completedLength=0 | derived (via RatioLedger) |
| numSeeders | (a) | ObserverPollScheduler.cs:13; TorrentStateTransitionEngine.cs:14 | available |
| numConnections | (a) | raw key `connections` — ObserverPollScheduler.cs:12; TorrentStateTransitionEngine.cs:13 | available (renamed fact) |
| errorCode | (a) | **Yes, in the 14 narrow keys** — ObserverPollScheduler.cs:13; TorrentStateTransitionEngine.cs:14 (`int`, default 0), :84; read only at terminal/stall paths (DownloadManager.cs:2381,2404; TorrentStallClassifier.cs:17-30). "Only stopped/completed" is a §2.3 spec rule; F18 synthesizes Unknown while running (R-83-12). | available (presence semantics enforced by F18) |
| isPrivate | (c) | DownloadResolver.cs:71/210/293/301/337 (bool, private=i1e); TorrentPreview.cs:42/215, OptionalBool :479-483 (absent ⇒ false); DownloadModels.cs:605 (`init`), :1640/:1762 persisted, restored MainWindow.xaml.cs:2516 | provider-sourced — **fail-open; see PC-83-02** |
| lane | (c) | TorrentSharedVocabulary.cs:66-76 (TorrentQueueLane); TorrentLaneManager.cs:25-26 TryGet, :44-47 Holds | provider-sourced — no lane id on DownloadRow; F18 builds torrent→lane map |
| holdReason | (c) | TorrentSharedVocabulary.cs:14-30; TorrentQueueLane.LaneHoldReason :71; MagnetResolverState.cs:51; observer journal TorrentStateTransitionEngine.cs:79-89 | provider-sourced — no HoldReason field on DownloadRow; map from lane/attempt |
| activeCount | (b) aggregate | count over snapshot via TorrentStateTransitionEngine.cs:77 IsActiveDownload | derived, no RPC |
| totalDownloadSpeed | (b) aggregate | sum downloadSpeed over snapshot (per-row SpeedText only: DownloadModels.cs:1226,1402) | derived, no RPC |
| totalUploadSpeed | (b) aggregate | sum uploadSpeed over snapshot | derived, no RPC |
| engineRunning | (b) | derive from engine slot/process state (TorrentSharedVocabulary.cs:165 StopsEngineOnExit) | derived, no RPC |

**Caveats (honest, not approximated):** (1) `ratio` needs `uploadLength`, which is NOT one of the 14 narrow keys — it is available only through the pre-existing RatioLedger (B14); F18 reads it there, not from the snapshot. (2) The 4 environment facts have no existing aggregate helper; F18 computes them over the snapshot (no new polling/RPC per B2). (3) `lane`/`holdReason` are lane/attempt-level, not per-row fields; F18 maps them. No fact is dropped; all 16 are sourceable.

## PC-83-02 — isPrivate fail-safe on magnets: CONFIRMED FAIL-OPEN, F18 fixes it

Current behavior (file:line):
- `IsPrivateTorrent` is a plain `bool` defaulting `false`, no tri-state: DownloadResolver.cs:71; DownloadModels.cs:605 (`public bool TorrentIsPrivate { get; init; }`); DownloadManager.cs:528 (assigned from `privateTorrent`, default false at :562).
- Info-dict parser fails open: TorrentPreview.cs:479-483 — absent `private` key ⇒ `false` (:481).
- Magnet pre-metadata: `_magnetIsPrivate` false until successful probe (FileInfoDialog.xaml.cs:85,1349,1392; set :729/:1425). Shipped ingestion forbids creating a magnet row before metadata (:774-778), so normal rows get the right flag — but there is NO fail-safe: any pre-metadata row carries false, indistinguishable from public.
- Metadata completion does NOT update the flag (`init`-only; only creation/serialization/restore assignments).
- Gate path strictly bool: TorrentActionGatePolicy.cs:34-36, EffectiveLevel :26-29 downgrades Automatic→AskFirst only when true. Callers pass plain bool (ProfileSwitcher.cs:63, GlobalApplier.cs:38, CapApplyService.cs:23 — default isPrivate=false). **No tri-state/Unknown anywhere in src** — it is entirely new F18 work.
- No metadata-complete flag on DownloadRow. Weak signals exist but are unwired: NeedsFreshProbe (DownloadModels.cs:777), TorrentInfoHash (:607), MagnetResolverState.Resolving/Cached/Scanned (:8-18) + hold_reason (:51), TorrentLifecycleState.Probing / MetadataProbeWait.

**Verdict:** the on-disk flag fails open — `false` reaches the Gate as "not private," so an Automatic action (incl. ContributeGlobalCap) can be permitted on a torrent whose private status is unknown.

**F18 fix (no new frozen ID; R-83-36 absorbs the case):** carry `isPrivate` three-valued (`True|False|Unknown`) in the snapshot; seed `Unknown` when parsed info-dict evidence is absent (no TorrentAllFiles/TorrentSelectedFiles, or resolver Resolving/MetadataProbeWait); `Unknown ⇒ Ask-first`, never public; Pin `Rules_PrivateTrackerAskFirst` extended to cover magnet-pre-metadata explicitly; §1.4 UI must not render "public" for Unknown.

Status: PC gates posted; requesting reviewer go-ahead to begin feature code (three-valued logic pins first). No self-acceptance.
