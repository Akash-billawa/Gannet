# TASK 0.97 — In-App Toast Notification Preferences (Foundation Slice) — evidence & report

> **Load-bearing scope (AD-97-01):** this is an **in-app** toast notification preference layer over the shipped `ShowToast` / `CompletionOutbox` / `CompletionActionDispatcher` path — **NOT native Windows/OS toasts**. The spec title was corrected from "Native Windows Toast Notifications" to "In-App Toast Notification Preferences"; native OS toast is a documented CANNOT / **RES-97-02 DEFERRED (owner decision)**. Feature ID **F27** (title+namespace+task anchored, free in both namespaces). One CR raised at §0 before code → **CR-97-01 APPROVED → AD-97-01** (re-scope + load-bearing title correction; spec re-frozen v1.1). **§6 split correct:** declared 6 UI / 6 REAL-ENGINE / 8 API = 20 and enumerated 6/6/8 match exactly (CR-93-04 lesson applied; no CR required).

## Status line

**COMPLETE (Qwen reviewer classification, spec v1.1)** — no self-acceptance; owner acceptance pending. Spec **v1.1 ACCEPTED at §0** (CR-97-01 before code → AD-97-01; SHAs v1.0 `C2D85268…2E979`, v1.1 `6B18796E…017BB` retained in `spec-freeze.txt`). **50 pins / 49 distinct methods** (35 unit `Task097ToastNotificationTests.cs` + 14 integration `Task097IntegrationTests.cs`; 50 pins via one disclosed shared method `Toast_NoNewNotificationFramework` covering R-97-19 + R-97-44, disclosed), frozen split 36 unit / 14 integration, all PASS. Core **2913/2913** = 2864 baseline + 49 Task097 methods (spec projection 2914 = 2864 + 50; the −1 is the disclosed shared method), Installer **4/4**, Release **0/0**; TRX occurrence diff 0.96→0.97 **+49 added (ALL Task097) / 0 removed** — zero non-Task097 additions. Stress S1 **200 events → 134 delivered / 66 suppressed per defaults / 0 background polling** and S2 **200 edits / 1 settle / 1 config_changed** PASS. **§7 exchanges: PENDING** (2 required, not yet filed). **DP package: 20/20 PASS** — 6 UI per DeskPet / 6 REAL-ENGINE (`Q97-engine-proofs.json` overall PROVEN, 6/6, incl. real app-close witness DP-10) / 8 API. **Soak: DEFERRED** (RES-97-01, AD-82-02, recorded not waived); **native OS toast: DEFERRED** (RES-97-02, owner decision, recorded not waived). Redaction: see `build/redaction.md` / `build/redaction-scan.txt` — zero credential hits. G1–G15: **15/15 PASS** (G2 real app-close witness PASS, G13 shipped-runtime PASS).

## Freeze

- Spec **v1.1 (authoritative, ACCEPTED at §0)**: SHA256 `6B18796E75D9D33A187175A2CBACEE44FC03D742382094CA6792D6FAA41017BB`, 22,854 B / 22,415 chars. Recomputed from the file on disk at filing time = same value. Source: `spec-freeze.txt` records v1.0 SHA `C2D852686A4D79400256BF83032F31964ADF2DCA321AFCDC0DFFCA3C8042E979` (20,311 B / 19,888 chars) **retained, not overwritten**; v1.1 re-frozen 2026-11-23 after AD-97-01. End marker "End of TASK-0.97-SPEC v1.1." present. Load-bearing title: **"In-App Toast Notification Preferences"**.
- Amendment AD-97-01 (APPROVED by Qwen, 2026-11-23, CR-97-01): re-scope to additive in-app toast preference layer over the shipped `ShowToast` (window TextBlocks; frozen spec anchor `MainWindow.xaml.cs:6299-6311`, on-disk at filing `:6371`/`:6382-6383`) + `CompletionOutbox`/`CompletionActionDispatcher`; hook the **pre-existing** guarded DispatcherTimer (no second loop); no native OS notification, no new framework, no fabricated toasts, no post-close delivery (OQ7); **load-bearing title correction** "Native Windows Toast Notifications" → "In-App Toast Notification Preferences" (spec title, §1.1, F27 legend row). Native OS toast = CANNOT / RES-97-02 DEFERRED (owner decision: package identity/COM activation + new dependency). Governance record `qwen/governance-adoption.txt`.
- §0.4 encoding scan `build/encoding-scan.txt`: CLEAN — 7 raw hits, all on the single §0.4 fenced pattern-definition line (recorded as line 35 in the v1.0 freeze; line 37 in v1.1 on disk after AD-97-01 insertions, +2 shift noted), 0 substantive hits; no control characters anywhere in the spec. B18 PASS.
- F27 legend maintenance: the F27 row (title corrected) + `PANEL-TOAST` allocation were added to `docs/engineering/FEATURE-ID-LEGEND.md` (`:28`, `:72`) per B1 / AD-97-01; pre-code legend SHA in `build/binding-hashes.txt` (`71B00C2D…480F4`); current SHA `71B00C2DB3BB2A3DF0DF4124B7C9E6ED374FC6AB76937CA46480BCEC24C480F4` (unchanged). F27 free in both legend namespaces; no collision.
- Model note: no model-switch event recorded for 0.97 in `qwen/governance-adoption.txt`.

## §0 binding pass (B1–B18)

Full table with file+line, confirmed shape and full 64-hex SHA256 per key file: `binding-table.md`; hashes: `build/binding-hashes.txt` (pre-code capture). Summary verdicts:

| Row | Contract | Verdict |
|---|---|---|
| B1 | Legend F27 row + `PANEL-TOAST` / namespace A | PASS after AD-97-01 — F27 free in both namespaces (no collision); F27 row (`:28`) + `PANEL-TOAST` (`:72`) added; **title correction load-bearing** ("In-App Toast Notification Preferences", not "Native Windows Toast Notifications") |
| B2 | Existing notification infrastructure | PASS after AD-97-01 — in-app `ShowToast` sets ToastMessage.Text/ToastIcon.Text (frozen `:6299-6311`; on disk `:6371`/`:6382-6383`); `CompletionOutbox.cs:68+`, `CompletionActionDispatcher.cs:25-60` exist; full-repo grep OS toast namespaces → ZERO (no native OS toast); "F25 effective-cap popover toast" phrase imprecise (F25 = Watchdog), not load-bearing |
| B3 | No new notification framework | PASS after AD-97-01 — no OS API/new framework/dependency; reuse in-app ShowToast + outbox; native OS toast CANNOT / RES-97-02 DEFERRED (package identity/COM activation); hook existing dispatcher timer, no second loop |
| B4 | No new polling loop | PASS — strictly event-driven from shipped CompletionOutbox/dispatcher delivered edge (`ToastEventHook`, `CompletionActionDispatcher.cs:39,:130`); pre-existing DispatcherTimer (`:36,:94-104`) disclosed, hooked not duplicated; stress S1 `background_polling=0` |
| B5 | No post-close delivery (OQ7) | PASS (DP-10 runtime pending) — in-app toast surface lives in the app window; no out-of-process/OS queue; `ProcessEvent` null after dispose; DP-10 requires REAL app-close witness |
| B6 | User-initiated display preference only | PASS — `RequestToggle` requires user source + master enabled + valid config (`ToastPreferencesService.cs:52-68`); no automatic display mutation |
| B7 | No AT-13 rebind | PASS — new ids only; existing AutomationIds untouched (`Views/ToastPreferencesPanel.xaml`) |
| B8 | No fabricated notification state | PASS — `ProcessEvent` called only from the real dispatcher hook; `os_api=false`, `framework="in_app_ShowToast"` (`ToastPreferencesService.cs:95-99`) |
| **B9** | **PRODUCTION COMPOSITION ROOT (GOV-83-03, mandatory)** | **PASS at source; DP-07 runtime pending** — `SettingsService.cs:209` ctor `ToastPreferences = new ToastPreferencesHost(ProfileRoot.Root, _journal)`, property `:375`, dispose `:469`; `MainWindow.xaml.cs:2499-2504` panel open, `:2546-2550` gate helper, `:2527` dispatcher hook `ProcessEvent`, `:2799`/`:9621` toggle-edge subscribe/unsubscribe; additive `CompletionActionDispatcher.cs:39,:130` hook; shipped in-app rendering via existing ShowToast/TextBlocks. Constructor/test usage alone NOT a pass |
| B10 | C1 no contributor | PASS — UI integration only; no `ICapContributor`/`GlobalApplier` |
| B11 | Atomic versioned store + JournalRedactor | PASS — new `ToastStore.cs` version-guarded temp-file + File.Replace/Move atomic write; `JournalRedactor.cs` unchanged |
| B12 | Linter classes F10 | PASS — F10 present; no new class |
| B13 | TorrentBuildOrder.Phases | PASS (NOTE: no new phase) |
| B14 | AT-01 golden-map + exact hint; AT-13 | PASS — verbatim (pins R-97-36/41/42) |
| B15 | Test harness / baseline | PASS — baseline Core 2864 + Installer 4 (2864 = 2815 + 49 Task096 methods, diff +49/0, zero new owner tests — carried as pre-existing non-Task097). Post-0.97 expected 2864 + 49 Task097 methods = 2913 |
| B16 | AD-82-02 / GOV-83-03 / GOV-85-03 verbatim | PASS — soak deferral RES-97-01; native OS toast deferral RES-97-02 (owner decision); wiring mandate, self-audit held |
| B17 | 0.91–0.96 patterns | PASS — mirrored: additive preference gating over shipped path, hook existing timer, versioned store, new UI affordance, no new engine |
| B18 | Encoding integrity | CLEAN — 7 hits on definition line only (line 35 v1.0 → line 37 v1.1, +2 shift noted) |

Conflict rule honored: one contradiction at binding (no native Windows toast framework shipped) → one CR before code → APPROVED amendment; no new notification framework/OS API, new rendering path, second loop, C1/hold, lane change or AT-13 rebind.

## §5 pins (50 rows; wired / view-model-only / unit column)

Abbreviations: **U** = `src/Gannet.Core.Tests/ToastPreferences/Task097ToastNotificationTests.cs` (35 unit-file methods), **I** = `src/Gannet.Core.Tests/ToastPreferences/Task097IntegrationTests.cs` (14 integration-file methods). Full detail with file:line in `build/pin-manifest.md`. Frozen integration set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}` (14). **50/50 pins PASS; 49 distinct methods**; frozen shared method `Toast_NoNewNotificationFramework` (`U:387`) covers R-97-19 + R-97-44 — ONE method, disclosed (0.91–0.96 precedent), not deleted. 0 missing, 0 duplicate ID. Frozen pin-name/scope mismatches (`Toast_OutputViaWindowsToast` R-97-18, `Toast_ReusesCompletionActionPolicy` R-97-16) retained as IDs with in-app scope disclosed (0.90 `HoldReason.Scan` precedent). Safety cores built first: R-97-09/10/11 and R-97-19/45 — all PASS.

## §6 DP matrix (20 rows)

Full tiers/reasons/verdicts in `build/dp-matrix.md`. Tally: **6 UI PASS** (DeskPet foreground UIA + OCR) · **6 REAL-ENGINE PASS** (`Q97-engine-proofs.json` overall PROVEN, 6/6: DP-07 shipped wiring, DP-08 persisted toggle, DP-09 real event/no fabrication, DP-10 real app-close witness with POST_CLOSE_OUTBOX_STATUS=Pending and no DeliveredUtc, DP-11 no new loop, DP-12 AT-13) · **8 API PASS** = 6/6/8. `INJECTED_SOURCE` is a source label, never a tier. No verdict self-accepted.

## §7 exchanges (2 required) — TO BE FILED

Both exchanges are specified in spec §7 but **not yet filed**; they are not self-accepted.

- **Pre-run — semantics (TO BE FILED).** Claim: toast delivery is event-driven only; no automatic display mutation; no new notification framework; no post-close delivery; AT-13 compliance preserved. `expected_failure_class: automatic_display_mutation` (secondary `new_notification_framework`, `post_close_delivery`). `manual_check`: R-97-09/10/11/19/22 pins + discriminating cases — (a) completion events arrive but no user display toggle ⇒ existing UI continues, no automatic display mutation; (b) existing AutomationIds preserved, no rebind; (c) Gannet closes ⇒ no post-close toast delivery.
- **Post-run — wiring and integration (TO BE FILED).** Claim: the toast logic is instantiated and subscribed in the shipped app; in-app ShowToast is actually gated by per-event toggle from completion/outbox events; no new polling loop occurs. `expected_failure_class: unwired_production_entry_point` (secondary `new_polling_loop`, `ui_not_driven`). `manual_check`: DP-07 (shipped composition root + real UI integration), DP-18 (0 background polling). A harness-only trace does not satisfy this exchange (G13).

## §9 bounded stress

- **S1** (`integration/Q97-stress-S1.json`, 200 event-driven completion/outbox deliveries with per-event-type gating): `events=200, processed=200, delivered=134, suppressed=66, journal_delivered=134, journal_processed=66, background_polling=0` → **PASS** (134/66 per defaults: Completion=true, Error=true, Warning=false).
- **S2** (`integration/Q97-stress-S2.json`, 200 rapid config edits 50 ms apart, 250 ms debounce + trailing settle): `edits=200, debounce_ms=250, settle_events=1, journal_config_changed=1` → **PASS**.
- Soak: **DEFERRED** to final integrated validation per AD-82-02; recorded once as **RES-97-01 DEFERRED-BY-OWNER** (recorded, **not waived**). Covers §9 soaks only — not §6 functional DPs or UI observation.
- Native OS toast: **DEFERRED** — **RES-97-02** (owner decision required: package identity / COM activator registration + new notification dependency); distinct from RES-97-01; **not waived**.

## Guards

`build/guards.md`: AT-01 golden-map byte equality, factory `follow-torrent=mem`, exact hint verbatim, AT-13 new ids only; F27 guards — user-initiated per-event toggles only, no automatic display mutation, no post-close delivery (real DP-10 witness pending), no new notification framework/OS API (existing ShowToast/outbox reused), no new polling loop (pre-existing dispatcher timer disclosed), no fabricated toasts, master off / invalid / newer store inert, default unchanged (`ShowWarningToast=false` default disclosed), F27 title-anchored with name/scope mismatches disclosed. All PASS at evidenced source/pin/stress/scan level; production composition root PASS at source (DP-07 runtime pending). Test-mode `--smoke-toast-report` / `--smoke-toast-event` / `--smoke-toast-toggle` switches disclosed (`App.xaml.cs:500-502`, gates `:569`/`:583`/`:597`/`:612`; `ToastPreferencesSmoke.cs`; internal child close-probe env var `GANNET_TOAST_SMOKE_CLOSE_PROBE=1` at `:35`/`:254`/`:315-316`) — event-injection sources, never tiers; `INJECTED_SOURCE` labelled a test-mode source, never a tier; inert on normal launches. Production files touched by implementation are listed in `build/guards.md`; no changes by this evidence filer.

## Redaction

`build/redaction.md` + `build/redaction-scan.txt`: full recursive byte-level scan over `docs/evidence/TASK-0.97/`, excluding the two scan artifacts, using `JournalRedactor` (`JournalRedactor.cs:13-16,19-25`) secret-key families plus transport-credential and magnet-with-passkey shapes (P1…P6, ≥6-char value, terminated at whitespace/quote/comma/`}`/`&`/`;`). Result: **0 credential hits** over 47 files / 4,347,228 B at the final scan (all DeskPet/engine artifacts included); strict P1=0…P6=0. A loose diagnostic pass produced 25 raw hits, all non-secret: 24 in pre-existing baseline test names in `TASK-097-core.trx` (22 synthetic 30-hex magnet infohash fixtures + 2 `token=1` example.com URL fixtures) and 1 self-referential classification string in this bundle's own `RESULTS.md`. Pinned by `Toast_JournalRedactionZeroHits` R-97-40 (`U:622`). The `+49` arithmetic and RES-97-02 are test-count/deferral strings, not secrets.


> **Errata (2026-11-23):** the scan coverage metadata in this bundle was previously quoted as 40 files / 4,525,691 B (TASK-0.93 counts from a mistakenly reused scanner). Correct authoritative coverage: **47 files / 4,347,228 B, 0 credential hits** — re-scanned 2026-11-23 with the same exclusions and pattern families. Substantive verdict unchanged. See docs/evidence/REDACTION-COUNT-ERRATA.md.
## Counts arithmetic

| Suite | Base | Added | Total | Passed | Failed |
|---|---|---|---|---|---|
| Core | 2864 (0.96) | +49 Task097 methods (50 pins via 1 shared method) | **2913** | 2913 | 0 |
| Installer | 4 | 0 | 4 | 4 | 0 |
| Release | 0 | 0 | 0 | 0 | 0 |

**Arithmetic note:** spec §0/B15 projected post-0.97 Core **2914 = 2864 + 50**. Actual Core = **2913 = 2864 + 49 Task097 methods** (35 U + 14 I; 50 pins via the one disclosed shared method `Toast_NoNewNotificationFramework`, `U:387`). TRX occurrence name-set diff 0.96→0.97 = **+49 added (ALL Task097) / 0 removed**, with **0 non-Task097 additions**. Zero baseline tests lost. Recorded identically in `binding-table.md` B15, `build/pin-manifest.md`, `build/ledger.md`, `build/g1-g15-attestation.md` G10.

TRX counters: Core `<Counters total="2913" executed="2913" passed="2913" failed="0" …/>`; Installer `<Counters total="4" executed="4" passed="4" failed="0" …/>`; Release 0/0; Task097 `testName` count 49 = 35 U + 14 I, all Passed. Sources: `build/TASK-097-core.trx` (SHA256 `153A42299690DC7276DA75908B36A49065C3EF8AEBC0F9C38D8E59E1BEDEF969`), `build/TASK-097-installer.trx` (SHA256 `D1157B75F7852744AA345822E1E5839B8BD07A8CDAE0B0F9DD819D7739A9DC4B`), baseline `docs/evidence/TASK-0.96/build/TASK-096-core.trx` (2,864; SHA in `TASK-0.96/RESULTS.md`).

## Environment

Windows; TRX counters as above; bundled ffmpeg / aria2 / yt-dlp unchanged. Disposable test profile only (`--test-mode --test-profile`); production profile untouched. DeskPet UI observation (`deskpet/UI-DP-OBSERVATIONS.md`, UI DP-01..06) and REAL-ENGINE engine package (`integration/Q97-engine-proofs.json`, DP-07..12 incl. DP-10 real app-close witness) landed from the parent / engine agents; their runtime verdicts are now folded into `build/dp-matrix.md` and `build/g1-g15-attestation.md` (20/20 PASS, 15/15 gates). No verdict self-accepted. No Git operations; production code unchanged by this evidence bundle.

## Ledger

`build/ledger.md`: RES-97-01 soak DEFERRED-BY-OWNER (AD-82-02); RES-97-02 native OS toast DEFERRED (owner decision); CR-97-01 APPROVED → AD-97-01 (re-scope + load-bearing title correction); GOV-97-01/02 NOTE; GOV-83-03/85-03 held; carried RES-96-01/95-01/94-01/93-01/92-01/91-01/90-01/89-01/88-01/87-01/86-01/85-01/84-01 and prior R records; 0.82–0.96 owner-acceptance-pending; F27/`PANEL-TOAST` allocation + title correction; arithmetic diff +49/0; shared pin `Toast_NoNewNotificationFramework` disclosed; AD-97-01 re-scope; pin-name/scope mismatches disclosed (no silent rename).

## G1–G15 attestation

`build/g1-g15-attestation.md`: **15/15 gates PASS**. G2 real app-close witness PASS (DP-10), G13 shipped-runtime PASS (DP-07 real outbox event + gated ShowToast). No gate self-accepted.

## Records

- `binding-table.md` — B1–B18 with file+line, shape, full SHA256; §0.5 self-audit; arithmetic note.
- `build/pin-manifest.md` — 50 rows with method + file:line; count verification; +49 diff/no-pre-existing-disclosure; shared pin + frozen name/scope mismatches disclosed.
- `build/guards.md`, `build/ledger.md`, `build/g1-g15-attestation.md`, `build/dp-matrix.md`.
- `build/redaction.md`, `build/redaction-scan.txt` — archived byte scan; `build/encoding-scan.txt` — §0.4 archive.
- `CR-97-01.md`, `spec-freeze.txt`, `qwen/governance-adoption.txt`, `integration/Q97-stress-S1.json`, `Q97-stress-S2.json`, `build/TASK-097-core.trx`, `TASK-097-installer.trx`, `build/binding-hashes.txt`.
- DeskPet UI observation `deskpet/UI-DP-OBSERVATIONS.md` (UI DP-01..06, pending from parent) + REAL-ENGINE engine package (DP-07..12 incl. DP-10 real app-close witness, pending from engine agent) — referenced, not fabricated; no runtime verdict self-accepted here.

**REVIEWER-PENDING. No self-acceptance. Owner acceptance pending.**
