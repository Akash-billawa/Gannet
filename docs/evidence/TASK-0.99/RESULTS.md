# TASK 0.99 — Native Windows Toast Notifications (Opt-In) — evidence & report

> **Load-bearing scope:** F29 implements opt-in native OS toast notifications resolving RES-97-02. AD-F29-04 (direct inbox WinRT, superseding the unbuildable Windows App SDK path) and AD-F29-05 (scoped REAL-ENGINE proof with an honest PARTIAL readback sub-DP) govern. Default OFF ⇒ zero AUMID/COM/HKCU side effects and byte-identical in-app ShowToast behavior. Native toasts are ALONGSIDE the in-app path (AD-F29-02). No self-acceptance; owner acceptance pending.

## Status line
**IN PROGRESS — §7/§10 pending owner acceptance; no reviewer verdict self-attributed.** Spec v1.0 SHA `146F8A65CC04E48E6F58E4B5377146B03E5EBE6CA54674B071D81DEBF9615236` (16,345 chars / 16,591 B; adjudicated — supersedes drafts `35593D1C…` and `E890F831…`). §5 = 50 pins R-99-01..50 (36 unit + 14 integration, set `{06,09,12,15,18,21,24,27,30,33,36,39,42,45}`) — **50/50 PASS**. §6 = 20 DPs (6 UI / 6 REAL-ENGINE / 8 API, declared == enumerated) — see DP matrix. Build 0 errors. Core **3032/3032**, Installer **4/4**, Release 0/0. TASK 0.99 pins 49→50 PASS. Redaction TBD at final scan. G1–G18 attestation below. **No reviewer classification was issued for F29; the three ADs are adjudications of CRs only, not acceptance.**

## §0 binding (B1–B19)
F29 free in both namespaces (F28 last allocated); `FEATURE-ID-LEGEND.md` F29 row + `PANEL-NATIVE-TOAST` added. B3 locked by AD-F29-04: TFM `net8.0-windows10.0.19041.0`, NO `Microsoft.WindowsAppSDK` package, no self-contained, direct inbox WinRT `ToastNotificationManager` — build verified 0 errors. B5 F27 contradiction resolved by AD-F29-03 Option 1: F27 spec amendment A-97-02 + `ToastFacts.HonestLimitsDisclosure` scoped to in-app path; all frozen F27 pin substrings preserved, 49 toast tests pass. Reuse: `CompletionOutbox` + existing 500 ms dispatcher timer, `ToastPreferencesHost`, `TorrentJournal`, `SettingsService` composition root. Full detail `phase0-inventory.md`.

## CR → AD log
- CR-F29-01 → **AD-F29-01 APPROVED Option A** — later SUPERSEDED by AD-F29-04 (Option A unbuildable: missing VS AppxPackage MSBuild tasks on SDK 8.0.427; CR-F29-04 raised).
- CR-F29-02 → **AD-F29-02 APPROVED Alongside** (native in addition to in-app, never instead).
- CR-F29-03 → **AD-F29-03 APPROVED Option 1** (F27 disclosure amended/scoped — A-97-02 applied).
- CR-F29-04 → **AD-F29-04 APPROVED Option B′** (direct inbox WinRT, build-verified; TFM 19041, zero NuGet).
- CR-F29-05 → **AD-F29-05 APPROVED Option 1** (scoped REAL-ENGINE proof; `GetHistory` readback recorded as PARTIAL honest limit).
Reviewer responses filed at `reviewer/adjudication-response{,2,3}.txt`.

## §5 pins (50 rows)
`Task099NativeToastTests.cs` 36 unit + `Task099IntegrationTests.cs` 14 integration. PIN-F29-01..05 mapped to R-99-01/03, R-99-27, R-99-29/30, R-99-38/39, R-99-30/44 (B19). All PASS. One pin-authoring contradiction corrected (R-99-08: the "Core has no OS call" assertion had included the Shell adapter, which legitimately calls `CreateToastNotifier`; scoped to Core sources only — contract preserved, no weakening). F27 source-helper scoping fixed under A-97-02 (`*Toast*` glob excluded F29 files). Disclosed, not hidden.

## §6 DP matrix (20 rows; 6 UI / 6 REAL-ENGINE / 8 API)
UI DP-01 Settings toggle / DP-02 Default OFF / DP-03 Toggle ON / DP-04 In-app toast unchanged when OFF / DP-05 AT-13 preserved / DP-06 Honest-limits verbatim — **6/6 PASS** per `deskpet/UI-DP-OBSERVATIONS.md` (DeskPet background mode, real shipped app, per-DP tier/reason/measured/artifact/verdict; test-mode-only panel switch disclosed). REAL-ENGINE DP-07 shipped-root emission (scoped proof: `EMIT_RESULT=true`, `NATIVE_EMIT_COUNT=1`, `AUMID_EXISTS_AFTER=true`, deterministic Tag/Group), DP-08 **PARTIAL honest limit** (`GetHistory` readback empty — CR-F29-05/AD-F29-05), DP-09 AUMID registry readback (PASS), DP-10 disposable profile confinement (PASS), DP-11 production registration untouched by teardown (PASS), DP-12 no new polling (PASS). API DP-13..20 config/store, OFF zero-side-effect, args validation, elevated/error fallback, no arbitrary execution, guards, redaction, default unchanged (PASS). `INJECTED_SOURCE` is a source label, never a tier.

## §7 exchanges (2 required)
Exchanges are specified in `../specs/TASK-0.99-SPEC.md` §7 (bounded execution / zero OFF side effects; shipped-app emission with scoped REAL-ENGINE proof). **No reviewer exchange decisions issued** — not self-accepted. Owner acceptance pending.

## §9 bounded stress / smoke
Real shipped `Gannet.Shell.exe` + disposable `--test-mode --test-profile`, `integration/native-toast-smoke.json`: `DEFAULT_OFF=true`, `SHOULD_REGISTER_OFF=false`, `AUMID_EXISTS_BEFORE=false`, `TRY_SAVE_ON=true`, `SHOULD_REGISTER_ON=true`, `EMIT_RESULT=true`, `NATIVE_EMIT_COUNT=1`, `AUMID_EXISTS_AFTER=true`, deterministic Tag/Group, activation valid + bad rejected, `AUMID_EXISTS_AFTER_TEARDOWN=false`, `TEARDOWN_OK=true`, `PRODUCTION_PROFILE_UNTOUCHED=true`. `READBACK_TAG_COUNT=0` / `READBACK_HAS_EMITTED_TAG=false` — raw `RESULT=fail` on that check, retained per AD-F29-05. No 24h run; no new polling (single bounded 750 ms settle in test-only smoke).

## Honest limits (AD-F29-05)
The REAL-ENGINE claim is scoped to Show() acceptance + AUMID registration + deterministic Tag/Group + activation validation + clean teardown. `History.GetHistory(_aumid)` readback returned zero — recorded as a PARTIAL sub-DP / OS-environment limit tied to CR-F29-05. No fabricated or implied OS-readback claim. Elevated/admin, OS suppression (Focus Assist / GPO), Windows < 1809, and cold-start COM activator are disclosed CANNOTs in `NativeToastFacts.HonestLimitsDisclosure` and spec §2.5.

## Counts arithmetic
Baseline Core 2976 + Installer 4. Adding 50 Task099 pins (36 unit + 14 integration) → 2976 + 50 = **3026**; plus 6 owner tests added to the workspace concurrently → **3032**. TRX diff to be filed with the final TRX. Zero baseline loss. Installer 4/4. Release 0/0.

## Evidence/records
`phase0-inventory.md` · `cr/CR-F29-01..05.md` · `reviewer/adjudication-response{,2,3}.txt` · `spec-freeze.txt` · `../specs/TASK-0.99-SPEC.md` · `integration/native-toast-smoke.json` (raw fail witness) · `deskpet/UI-DP-OBSERVATIONS.md` + `deskpet/DP-99-01..06/` (UI tier 6/6) · Task099 test files · `FEATURE-ID-LEGEND.md` F29/PANEL-NATIVE-TOAST · F27 amendment A-97-02 (`../specs/TASK-0.97-SPEC.md` + `ToastFacts.HonestLimitsDisclosure`).

**No self-acceptance. Owner acceptance pending.**
