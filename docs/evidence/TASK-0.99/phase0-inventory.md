# TASK 0.99 (F29) — Phase 0 inventory & §0 binding (research only, no code)

Feature: Native Windows Toast Notifications (Opt-In), resolving RES-97-02.
Owner decision recorded: `docs/evidence/TASK-0.98/owner-acceptance.md` (owner chose implement over defer).
Planning source: Gemini (gemini.google.com) research + ranked recommendation + OpenCode instruction block, posted 2026-11-23 and captured in the conversation.

## B1 — Feature ID
- `docs/engineering/FEATURE-ID-LEGEND.md`: F26 (0.96), F27 (0.97), F28 (0.98) are the last allocated. **No `F29` anywhere in the legend** → F29 free in both namespaces. Allocate **F29 / PANEL-NATIVE-TOAST** (panel id proposed; subject to §0 B1 at spec freeze). Anchor by title, namespace, and task.

## B2 — Resolved obligation
- RES-97-02 was EXCLUDED from the 0.98 soak as an owner decision. Owner has now decided to implement. The 0.98 rollup is updated (`owner-acceptance.md`). This task is the implementation vehicle.

## B3 — Packaging / TFM (load-bearing finding)
- `src/Gannet.Shell/Gannet.Shell.csproj:5` = `<TargetFramework>net8.0-windows</TargetFramework>`. Windows App SDK requires `net8.0-windows10.0.19041.0` or higher and `<WindowsPackageType>None</WindowsPackageType>` for unpackaged Win32. **TFM change is required** — in CR-F29-01.
- No existing NuGet `PackageReference` in the Shell project — adding `Microsoft.WindowsAppSDK` is a new dependency (CR-F29-01).
- Installer scripts at `packaging/build-installer.ps1` — deployment mode (self-contained vs runtime installer) must be adjudicated.

## B4 — Existing insertion points (reuse, no new engine/loop)
- `ShowToast`: `src/Gannet.Shell/MainWindow.xaml.cs:6932` (multi-call-site in-app TextBlock toast). Gate helper `ToastShouldDeliver` at `:2995` delegates to `_liveSettings.ToastPreferences.ShouldDeliver(type)`.
- `CompletionOutbox` / `CompletionActionDispatcher.cs`: existing dispatcher `DispatcherTimer` (`:99`, 500 ms) claims and delivers actions; `CompletionOutbox.MarkDelivered/MarkRetry/MarkFailed`. This is the ONLY delivery loop — F29 must hook it, not add a new timer.
- Toast preferences store/service: `src/Gannet.Core/ToastPreferences/{ToastStore,ToastPreferencesService,ToastPreferencesModel,ToastDoctor}.cs`; host `ToastPreferencesHost` at `SettingsService.cs:209`, property `:383`, dispose `:479`.
- Settings persistence: `SettingsService.cs` composes hosts under `ProfileRoot.Root`; new `EnableNativeWindowsToasts` must persist in the disposable/test profile only.
- Smoke hooks: 11 shipped `*Smoke.cs` hooks + `ToastPreferencesSmoke.cs` (`AutoSmokeToastReport` — WARNING: it spawns a second process / can close the window; do NOT reuse directly for native-toast smoke) + `SoakSmoke.cs`. App dispatch at `App.xaml.cs:507-514, 631, 644`, gated on `--test-mode` AND `ProfileRoot.TestModeEnabled`. Reuse this pattern; add a `--smoke-native-toast-*` scenario.
- Journal/store patterns: `TorrentJournal` + `JournalEvent.Create`, per prior tasks.

## B5 — CONTRADICTION FOUND → CR required before code
The frozen F27 (0.97) pins assert, against `ToastFacts.HonestLimitsDisclosure`:
- `"no new notification framework"` (Task097ToastNotificationTests.cs:389, 713)
- `"not in the Windows Action Center"` (Task097IntegrationTests.cs:210)
- `"never delivered after Gannet closes"` (Task097ToastNotificationTests.cs:302, 724)
- `"no new rendering path"` (:381), `"no fabricated toasts"` (Integration:184)

Native OS toasts are precisely a new notification framework that renders in the Windows Action Center and can be delivered after app close. **Implementing F29 as-is breaks F27's frozen pins.** Per governance, this contradiction must be adjudicated before code → **CR-F29-03** (scope/disclosure reconciliation), in addition to Gemini's two CRs.

## B6 — Research conclusion (from Gemini, captured)
Ranked options: (1) **Windows App SDK `AppNotificationManager`** — recommended: no MSIX, no manual COM/AUMID shortcut, `Register()` auto-configures unpackaged COM + HKCU AUMID; built-in `NotificationInvoked` + `GetAllAsync()` readback. (2) Direct inbox WinRT `ToastNotificationManager` — zero NuGet but manual COM activator + AUMID shortcut. (3) CommunityToolkit.WinUI.Notifications — **reject, deprecated**. (4) Win32 tray balloons — **reject, ephemeral on Win11**.

Honest CANNOTs to disclose: elevated/admin process unsupported (degrade to in-app `ShowToast`); OS Focus Assist/Quiet Hours/GPO banner suppression (`GetAllAsync()` proves Notification Center ingestion, not on-screen visibility); process-exit draw race; Windows 10 1809+/Windows 11 floor; test-mode teardown must use isolated Group/Tag + `RemoveByGroupAsync()`/`Unregister()` so production registration is never polluted.

## Verdict
Phase 0 complete. No code written. Three CRs drafted in `cr/`; spec draft frozen as **PENDING ADJUDICATION**. Loop now pauses for CR → AD adjudication and author/classifier spec freeze, per the owner-supplied instruction.
