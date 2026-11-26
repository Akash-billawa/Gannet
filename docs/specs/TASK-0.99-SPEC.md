TASK 0.99 — Native Windows Toast Notifications (Opt-In)
Spec ID: TASK-0.99-SPEC · Version: 1.0 (DRAFT — freeze pending CR→AD adjudication) · Drafted by: OpenCode · Classifier: TBD · Date: 2026-11-23
Feature anchor: F29 (free in both legend namespaces; F28 last allocated) with PANEL-NATIVE-TOAST (proposed, subject to §0 B1). Anchor by title + namespace + task.
Resolves: RES-97-02 — owner decided to implement (owner-acceptance.md), overturning the earlier deferral.
Planning basis: Gemini research + ranked recommendation captured in docs/evidence/TASK-0.99/phase0-inventory.md.

STATUS: ADJUDICATED — CR-F29-01/02/03 resolved to AD-F29-01/02/03 (reviewer response filed at `docs/evidence/TASK-0.99/reviewer/adjudication-response.txt`); F27 amendment A-97-02 applied. §0 ACCEPTED by the reviewer's conditional gate is still required before code per author/classifier separation — see `docs/evidence/TASK-0.99/ADJUDICATION-REQUEST.md`. Reviewer stated: once the F27 amendment and the three AD bindings below are on disk, no further adjudication round is required and implementation may proceed. NO SELF-ACCEPTANCE.

AD BINDINGS (locked, no branching):
- AD-F29-01 (APPROVED Option A) — **SUPERSEDED by AD-F29-04**: Option A was applied but is unbuildable on this machine (missing VS AppxPackage MSBuild tasks; CR-F29-04 filed). AD-F29-04 APPROVED Option B′: target net8.0-windows10.0.19041.0 with **no** Microsoft.WindowsAppSDK package, no self-contained requirement; use direct inbox WinRT `Windows.UI.Notifications.ToastNotificationManager`. Build-verified 0 errors.
- AD-F29-02 (APPROVED Alongside): when EnableNativeWindowsToasts=true, native OS toasts are emitted IN ADDITION TO the existing in-app ShowToast path (never instead of it). Default false ⇒ zero Register()/HKCU writes.
- AD-F29-03 (APPROVED Option 1): F27 disclosure amended and scoped to the in-app path (A-97-02 applied); F29 has its own honest-limits disclosure in §2.5.

§0 — Freeze, binding, governance (MANDATORY FIRST)
§0.1 Freeze
Record SHA256 / char / byte of this file in docs/evidence/TASK-0.99/spec-freeze.txt once accepted. §5 IDs frozen; deviations require CR-99-xx raised before code, adjudicated, appended as a dated amendment.

§0.2 Binding pass (deliverable §0 of RESULTS.md)
B1 FEATURE-ID-LEGEND F29 row + PANEL-NATIVE-TOAST — confirm free in both namespaces; anchor by title.
B2 RES-97-02 owner decision to implement — owner-acceptance.md; 0.98 rollup updated.
B3 TFM + packaging — AD-F29-04 locked (supersedes AD-F29-01): net8.0-windows10.0.19041.0, NO Microsoft.WindowsAppSDK package, no self-contained, direct inbox WinRT ToastNotificationManager. Build-verified 0 errors; zero NuGet, zero AppxPackage MSBuild tasks.
B4 Dependency — AD-F29-04: direct inbox WinRT (zero NuGet); reject Microsoft.WindowsAppSDK (unbuildable here), CommunityToolkit.WinUI.Notifications (deprecated) and tray balloons.
B5 F27 frozen-disclosure contradiction — AD-F29-03 Option 1 applied: A-97-02 amendment to F27 spec + ToastFacts.HonestLimitsDisclosure; frozen pin substrings preserved; 49 toast tests pass.
B6 Reuse existing ShowToast gate (ToastShouldDeliver, MainWindow.xaml.cs:2995), CompletionOutbox + CompletionActionDispatcher 500 ms DispatcherTimer (:99), ToastPreferencesHost (SettingsService.cs:209/383/479), journal/store patterns.
B7 Test-mode smoke dispatch at App.xaml.cs:507-514/631/644, gated on --test-mode AND ProfileRoot.TestModeEnabled; new --smoke-native-toast-* scenario only.
B8 No new polling in production code; no new validation engine; no fabricated toast state.
B9 Default behavior unchanged when feature OFF; existing AutomationIds unchanged (AT-13).
B10 Production composition root (GOV-83-03 carried): host instantiated in SettingsService + consumed by MainWindow; constructor/test usage alone is not a pass.
B11 C1 no contributor — F29 is notification-only; no caps/Gate/hold contribution.
B12 AT-01 golden maps, factory follow-torrent=mem, exact hint verbatim (standing).
B13 Linter classes F10 unchanged.
B14 TorrentBuildOrder.Phases unchanged.
B15 Baseline: Core 2976 + Installer 4 (post-0.98 + localization + 1 late owner test).
B16 AD-82-02 / GOV-83-03 / GOV-85-03 carried verbatim.
B17 Encoding integrity §0.4 scan.
B18 Gemini research basis — ranked recommendation and CANNOTs recorded in phase0-inventory.md.
B19 Feature ID mapping — Gemini's PIN-F29-01..05 mapped into the frozen 50-pin §5 set (disclosed at freeze).

Conflict rule: any contradiction ⇒ STOP, raise CR-99-xx, await adjudication. No code on an unadjudicated contradiction.

§0.3 Governance
GOV-99-01 author = classifier (separate parties); GOV-99-02 selection without repo access; GOV-83-03 carried mandatory (B10 + wired-production DP); GOV-85-03 carried standing (pre/post self-audit).

§0.4 Encoding integrity (pre-freeze)
Scan for mojibake/tool artifacts; zero hits outside the fenced pattern definition. Archive output.

§0.5 Self-audit (at freeze)
§5 = 50 pins (36 unit + 14 integration); §6 = 20 DPs (6 UI / 6 REAL-ENGINE / 8 API) declared == enumerated; retained-unmapped none.

§1 — Scope
§1.1 Slices
Opt-in native Windows toast notifications for real download completion/failure events, emitted through the real Windows Notification Center via Windows App SDK, driven by the existing CompletionOutbox path; in-app ShowToast remains the default and the fallback.

§1.2 In scope
EnableNativeWindowsToasts setting (default false); INativeToastService + WinRtToastService adapter (direct inbox WinRT Windows.UI.Notifications.ToastNotificationManager); AUMID/COM Register()/Unregister() lifecycle; structured activation args validated against known download IDs; deterministic Tag/Group; real ToastNotificationManager.History.GetHistory(aumid) + HKCU AUMID readback smoke; honest CANNOT disclosure; Settings UI toggle with new AT-13 ids only.

§1.3 Non-goals
N1 No deprecated CommunityToolkit / tray balloons.
N2 No new polling loop (reuse CompletionActionDispatcher timer).
N3 No production-profile mutation; disposable --test-profile only.
N4 No fabricated toast state; real OS readback required.
N5 No C1/caps/Gate/hold contribution; AT-13 no rebind.
N6 No change to default behavior when OFF.
N7 No arbitrary path/command execution from toast args.

§1.4 Measurement discipline
Harness state is labelled; OS delivery is engine-actual via ToastNotificationManager.History.GetHistory(aumid) / AUMID readback. A native toast that is not read back from the real OS is never rendered as valid. Focus Assist/GPO suppression is disclosed — history readback proves Notification Center ingestion, not on-screen banner visibility.

§2 — Model and semantics
§2.1 Config
NativeToastConfig { Version:int; MasterEnabled:bool (default true for the feature); EnableNativeWindowsToasts:bool (default false); TestGroup:string } — validated; invalid ⇒ inert + Doctor + journal, never silent clamp.

§2.2 Semantics
- OFF (default): zero AUMID/COM registration calls, zero HKCU writes, ShowToast unchanged.
- ON + not elevated + supported OS: register AUMID (and COM activator for cold start) once; emit native toast with deterministic Tag/Group alongside in-app toast; ToastNotification.Activated subscribed before registration.
- ON + elevated/failure/unsupported OS: degrade to in-app ShowToast, journal the reason.
- Teardown (test mode only): RemoveByGroupAsync(testGroup) + Unregister(); production registration untouched.

§2.3 Integration with existing path
Reuse CompletionOutbox + CompletionActionDispatcher (no new timer), ToastPreferencesHost persistence, TorrentJournal, SettingsService composition root, MainWindow ShowToast gate.

§2.4 Disposition (honest limits)
Validated: real OS readback proves native toast emitted (History.GetHistory Tag/Group + HKCU AUMID). PARTIAL: OS registration observed but readback incomplete, with reason. CANNOT: elevated process / OS suppression / unsupported OS — degraded to in-app toast with journal reason (not a failure).

§2.5 Honest limits (verbatim, subject to CR-F29-03)
Native Windows toasts are opt-in and off by default. When off, no native API is touched and behavior is byte-identical to the in-app path. When on, the WinRT adapter creates an AUMID/COM registration under HKCU; real OS delivery is proven by ToastNotificationManager.History.GetHistory(aumid) and AUMID readback, not by a mock. Windows may suppress the visual banner (Focus Assist / Quiet Hours / enterprise policy) — History.GetHistory(aumid) proves Notification Center ingestion, not on-screen visibility. Elevated/admin processes, Windows below 10 1809, and registration failure degrade to in-app ShowToast and are journaled; exiting immediately after Show() can prevent the toast from being drawn. Test-mode runs use an isolated Group/Tag and unregister on teardown so production registration is never polluted. No fabricated toasts, no new polling, no C1/caps/Gate contribution, no AT-13 rebind. No self-acceptance — every verdict remains reviewer classification, owner acceptance pending.

§3 — Gates and invariants
G1 No unbounded runs. G2 No production-profile mutation; disposable profiles only. G3 No Git operations. G4 Production profile untouched. G5 No fixture seeding / fake OS state. G6 AT-01/map/hint verbatim. G7 DeskPet for every manual/UI test with per-DP tier+reason. G8 Redaction zero secret hits. G9 No self-acceptance language. G10 Release 0/0; full suite green; zero baseline loss (TRX diff). G11 No new polling loop in production. G12 Frozen §5 IDs; deviations only via CR. G13 Production composition root proven (B10 + wired-production DP). G14 Reuse existing reporting; no new validation engine. G15 Default behavior unchanged when OFF. G16 Zero AUMID/COM registration and HKCU writes when OFF. G17 Toast args validated; no arbitrary execution. G18 Test teardown restores production registration.

§4 — Contract (no C1)
F29 registers no C1 contributor and calls no GlobalApplier. It is notification integration: on a real completion/outbox event with the setting ON, it emits a native toast; on OFF/elevation/failure it leaves the in-app path untouched. Dispose unsubscribes NotificationInvoked and (test mode) unregisters.

§5 — Requirement list (FROZEN 50 pins; one pin each)
Files: Task099NativeToastTests.cs (36 unit) + Task099IntegrationTests.cs (14 integration). Integration set = {06,09,12,15,18,21,24,27,30,33,36,39,42,45}. Mapping of Gemini's named pins: PIN-F29-01→R-99-01/03, PIN-F29-02→R-99-27, PIN-F29-03→R-99-29/30, PIN-F29-04→R-99-38/39, PIN-F29-05→R-99-30/44.

5.1 Config & store
R-99-01 NativeToastConfig round-trips. R-99-02 Validate duration/group/path. R-99-03 Missing store ⇒ defaults. R-99-04 Versioned atomic write. R-99-05 Corrupt store rejected no-throw. R-99-06 Invalid config ⇒ inert + Doctor, no silent clamp. R-99-07 Newer version ⇒ inert + Doctor.
5.2 Gating semantics
R-99-08 OFF ⇒ zero AUMID/COM registration calls. R-99-09 OFF ⇒ zero HKCU writes. R-99-10 OFF ⇒ ShowToast path unchanged. R-99-11 ON ⇒ AUMID registered once. R-99-12 ON + elevated ⇒ degrade to in-app. R-99-13 ON + unsupported OS ⇒ degrade. R-99-14 Registration failure ⇒ degrade, no crash.
5.3 Native adapter / activation
R-99-15 ToastNotification.Activated subscribed before AUMID registration. R-99-16 Structured args parse. R-99-17 Args validated against known download IDs. R-99-18 Unknown download ID rejected. R-99-19 No arbitrary path/command execution. R-99-20 Deterministic Tag. R-99-21 Deterministic Group. R-99-22 WPF Dispatcher used. R-99-23 MainWindow focus/restore. R-99-24 Target download selected.
5.4 CompletionOutbox integration
R-99-25 Real completion event triggers native toast. R-99-26 Existing 500 ms timer reused. R-99-27 No new polling loop. R-99-28 No new validation engine. R-99-29 No fabricated toast state. R-99-30 Test-mode teardown removes test Group and unregisters. R-99-31 Production registration untouched by teardown. R-99-32 Journal events required fields. R-99-33 Journal change-only, no flood. R-99-34 Redaction zero secret hits.
5.5 Production wiring & lifecycle
R-99-35 Instantiated in production composition root. R-99-36 Consumed by MainWindow. R-99-37 Subscribe on enable. R-99-38 Unsubscribe on dispose. R-99-39 Graceful degradation journalled. R-99-40 Master off ⇒ inert. R-99-41 Existing UI flows preserved.
5.6 UI / reporting
R-99-42 Settings toggle displayed. R-99-43 Toggle default OFF. R-99-44 New automation ids only (AT-13). R-99-45 Honest-limits text verbatim. R-99-46 Panels preserved. R-99-47 Doctor cases have test/confidence/autonomy. R-99-48 Config events journaled.
5.49 Safety cores
R-99-49 Never claim OS delivery without readback. R-99-50 Never claim C1 contribution.

§6 — DP matrix (20 DPs; 6 UI / 6 REAL-ENGINE / 8 API; declared == enumerated)
UI: DP-01 Settings toggle displayed — UI — affordance exists. DP-02 Toggle default OFF — UI — affordance exists. DP-03 Toggle ON state — UI — affordance exists. DP-04 In-app toast unchanged when OFF — UI — affordance exists. DP-05 Existing AutomationIds preserved (AT-13) — UI — affordance exists. DP-06 Honest-limits text verbatim — UI — affordance exists.
REAL-ENGINE: DP-07 Shipped-root native toast emission — REAL-ENGINE — shipped exe + real OS Notification Center only. DP-08 History.GetHistory Tag/Group readback — REAL-ENGINE — real OS store. DP-09 HKCU AUMID registration readback — REAL-ENGINE — real registry. DP-10 Disposable profile confinement — REAL-ENGINE — real FS observation. DP-11 Production registration untouched by teardown — REAL-ENGINE — real registry observation. DP-12 No new polling (timer identity) — REAL-ENGINE — runtime profiling.
API: DP-13 Config/store round-trip — API. DP-14 OFF zero-side-effect — API. DP-15 Args validation — API. DP-16 Elevated/error fallback — API. DP-17 No arbitrary execution — API. DP-18 Guards AT-01/mem/hint/AT-13 — API. DP-19 Redaction byte scan — API. DP-20 Default behavior unchanged — API.
Totals: 6 UI / 6 REAL-ENGINE / 8 API = 20 (declared == enumerated, CR-93-04 lesson applied). INJECTED_SOURCE is a source label, never a tier.

§7 — Exchanges (2 required)
Exchange 1: claim = opt-in semantics hold with zero side effects when OFF; expected_failure_class = side_effect_when_off (secondary new_polling, fabricated_toast); manual_check = R-99-08/09/10/27/29 pins + discriminating case (OFF ⇒ no Register/HKCU; ON+elevated ⇒ in-app fallback). transcript/journal required.
Exchange 2: claim = shipped app emits a real OS toast driven by existing reporting; expected_failure_class = unwired_production_entry_point (secondary fabricated_toast, registration_pollution); manual_check = DP-07/08/09/11 + teardown proof. Harness-only trace is a fail.

§8 — Journal, Doctor, redaction
Events: native_toast.config_changed, native_toast.registration_changed, native_toast.emitted, native_toast.activation, native_toast.degraded, native_toast.teardown, native_toast.invalid_store — fields ts/event/action/reason/disposition; change-only, no flood. Doctor cases: registration failed; elevated process; unsupported OS; OS suppression (confidence/autonomy, never auto-fix). Linter F10 unchanged.

§9 — Soaks
Bounded stress now (ordinary pins/integration, raw counts): 200 config toggles ⇒ zero Register calls while OFF, ≤1 publish per settled value; 200 completion events ⇒ 200 gating decisions, 0 new polling. No 24h runs. No new deferred soak obligation (0.98 was the final soak); this task is a new feature with its own pins.

§10 — Evidence and report
docs/evidence/TASK-0.99/RESULTS.md in order: status line; §0 binding B1–B19 with anchors/hashes; §5 manifest (50 rows, wired/view-model/unit column); §6 DP matrix (20 rows, 6/6/8); §7 exchanges; §9 stress raw counts; guards; redaction (pattern list, counts, archived output); counts arithmetic vs 2976 Core + 4 Installer; environment; ledger; G1–G18 attestation; records. Layout mirrors 0.98.

§11 — Definition of done
50/50 pins · 20/20 DPs with tiers/reasons incl. wired-production DP-07 · 2/2 exchanges · bounded stress raw counts · guards green · redaction zero hits · Release 0/0 · TRX reconciled, zero baseline loss · §0 binding complete with B10 satisfied in shipped app · §0.4 encoding clean · CRs adjudicated to ADs and applied · ledger updated · no self-acceptance. Then: posted to reviewer; owner acceptance pending.

End of TASK-0.99-SPEC v1.0 (DRAFT — pending AD adjudication and §0 acceptance).
