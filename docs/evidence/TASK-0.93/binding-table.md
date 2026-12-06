# TASK 0.93 — §0 binding table (B1–B18), spec v1.1

Spec v1.1 SHA `7B9CAE4587B858DA3CFA6D1A66C601FCEF3E40273A6A44F912CB6BAC53BD41F3`. Binding pass executed 2026-11-22/23 BEFORE feature code. Three contradictions → CR-93-01..03, all APPROVED → AD-93-01..03. Key-file SHA256 below captured post-AD where applicable.

| # | Contract | File + line (confirmed) | Shape confirmed | Verdict |
|---|---|---|---|---|
| B1 | FEATURE-ID-LEGEND.md F15 row + PANEL-DVR | `docs/engineering/FEATURE-ID-LEGEND.md` namespace-A table + panel allocations (SHA `00467420…E76052`) | **F15 absent at v1.0** → AD-93-01 added namespace-A row "Live Stream DVR Recorder … TASK 0.93" + `PANEL-DVR`. F15 free in namespace A (B: F16–F21). | **PASS after AD-93-01** |
| B2 | Existing live-stream handling | `DashManifest.cs:61-64` (SHA `B00C03FD…D29E112`); `HlsPlaylist.cs:110-147+` (SHA `6BE9C8F2…B5A55C`); `HlsDownloader.cs:140-228` (SHA `88FBA82A…01FC6AB`) | **CORRECTED by AD-93-02/03**: live DASH explicitly rejected (`type="dynamic"` → throw); no IsLive/minimumUpdatePeriod path anywhere. HLS parses ONE finite snapshot; no ENDLIST handling (ENDLIST only in test fixtures), no re-fetch/rolling loop. Reused capability = one-shot HLS segment snapshot download only. | **PASS after AD-93-02/03** |
| B3 | No new muxer/probe; existing remux | `DashMuxer.cs` (SHA `4EC2064F…E7A74F`), `HlsDownloader.cs:198` `RemuxToMp4` | Shipped `DashMuxer.RemuxToMp4` / ffmpeg path reused; no new muxer/probe. | **PASS** |
| B4 | No mid-recording switching | New Core service: one-shot `StartCapture` → `StopCapture`, no switch API | Pre-capture selection only; no mid-capture mutation. | **PASS** |
| B5 | Per-capture state / no new schema | New `DvrRecorderService` journal + existing `Dash*Id`/variant fields | Journal attribution + existing fields, no new schema field — **confirmed without CR**. | **PASS** |
| B6 | Bounded window / lifecycle | `DvrFacts.StopSnapshotExhausted`, journal `dvr.snapshot_exhausted`; no ENDLIST in shipped parser | Finite snapshot-list exhaustion (NOT ENDLIST/stream-end signal), or user Stop; no rolling buffer/refresh/post-close capture. | **PASS after AD-93-03** |
| B7 | No polling loop | Event-driven user invocation; no `Timer`/`DispatcherTimer` in new DvrRecorder/Dvr Shell files; stress S1 background_polling=0 | No refresh/polling loop. | **PASS** |
| B8 | No automatic capture | `StartCapture` requires user source + master enabled + valid config + live HLS; returns null otherwise | User-initiated only. | **PASS** |
| B9 | PRODUCTION COMPOSITION ROOT (GOV-83-03) | `SettingsService.cs` (SHA `4FD4E2D5…23EBD3`) ctor host instantiations + new `DvrHost`; `MainWindow` subscription to `DvrCaptureRequested` | Host instantiated in shipped composition root; UI publishes; MainWindow drives shipped `AddDownloadAsync` with `StreamType="hls"`. Constructor/test usage alone NOT a pass — DP-07 proves at runtime. | **PASS at source; DP-07 runtime pending** |
| B10 | C1 no contributor | New Core/Shell files: no `ICapContributor`, no `GlobalApplier`, no caps registration | UI integration only. | **PASS** |
| B11 | Atomic versioned store + JournalRedactor | New `DvrStore.cs` (mirrors `AudioStore.cs`); `JournalRedactor.cs` | Reused pattern. | **PASS** |
| B12 | Linter classes F10 | `src/Gannet.Core/Linter/{LinterDomain,LinterRegistry,LinterRules}.cs` | F10 present; no new class. | **PASS** |
| B13 | TorrentBuildOrder.Phases | `TorrentSharedVocabulary.cs:126-130` (7 phases) | Present; 0.93 UI integration adds no phase. | **PASS (NOTE: no new phase)** |
| B14 | AT-01 golden-map + exact hint; AT-13 | Standing invariants; new UI uses new AutomationIds only, no rebind | Pins R-93-31/36/37 assert verbatim. | **PASS (pins pending)** |
| B15 | Test harness / baseline | TRX `TASK-092-core.trx` = **2609/2609**, installer **4/4** | Baseline confirmed (2609 = 2519 + 49 Task092 methods + 41 pre-existing owner tests — carried, not deleted). Post-0.93 expected 2609 + 49 Task093 methods = 2658. | **PASS** |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | Carried governance; spec §0.3/§9; `qwen/governance-adoption.txt` | Soak deferred RES-93-01, wiring mandate, self-audit held. | **PASS** |
| B17 | 0.91/0.92 patterns | `VariantPickerHost`, read-only `VariantMetadataHelper`, `AudioExtractHost`, File Info trigger, Dash*Id reuse | Mirrored: read-only `DvrLiveProbe` outside pipeline, intent recording, versioned store, new UI affordance. | **PASS** |
| B18 | Encoding integrity | §0.4 scan, `spec-freeze.txt` | CLEAN — all 7 pattern hits confined to the definition line. | **PASS** |

Self-audit (GOV-85-03, v1.2): §5 = 50 pins (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`); §6 = 20 DPs (6 UI / 6 REAL-ENGINE / 8 API — AD-93-04 corrected the v1.1 declared 6/5/9 typo to match the enumeration); retained-unmapped none. Frozen duplicate name `Dvr_NoNewMuxerProbe` at R-93-18/39 — one method covers both (disclosed, 0.91/0.92 precedent).
