# DP-97-07 — WIRED-PRODUCTION (GOV-83-03/G14, load-bearing)

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:39:42Z`
- Raw witness: `docs/evidence/TASK-0.97/deskpet/raw/scenario-A-report.json`

## Measured (verbatim from scenario-A-report.json)

```json
"DONE": 1,
"HOOK": "ToastPreferencesSmoke/AutoSmokeToastReport",
"HOOK_REVISION": "TASK-0.97/F27 (test-mode-only: shipped host + dispatcher hook + gate)",
"TEST_MODE_ENABLED": true,
"PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f317dd82e0b24ffb9e3eee93001b9332",
"CLOSE_PROBE_ROLE": "parent",
"HOST_WIRED": true,
"MASTER_ENABLED": true,
"CONFIG_VALID": true,
"STORE_EXISTS": false,
"DISPATCHER_HOOK_SUBSCRIBER_COUNT": 1,
"REAL_OUTBOX_ACTION_ID": "toast-smoke:dispatcher-e421f85bd2f1433d83e0a3090a73ba21|74cefb9f6c0f4d36a7c00603c0080b12|PayloadComplete|CompletionExtras",
"REAL_OUTBOX_STATUS": "Delivered",
"REAL_OUTBOX_MAPPED_TYPE": "Completion",
"REAL_DISPATCHER_PROCESSED_DELTA": 1,
"LAST_DELIVERY_EVENT_ID": "toast-smoke:dispatcher-e421f85bd2f1433d83e0a3090a73ba21|74cefb9f6c0f4d36a7c00603c0080b12|PayloadComplete|CompletionExtras",
"LAST_DELIVERY_DELIVERED": true,
"LAST_DELIVERY_REASON": "enabled_by_preference",
"GATE_COMPLETION": true,
"NO_NATIVE_OS_TOAST_API": true,
"NO_NEW_NOTIFICATION_FRAMEWORK": true,
"NO_NEW_RENDERING_PATH": true,
"NO_NEW_POLLING_LOOP": true,
"NO_AT13_REBIND": true,
"NO_POST_CLOSE_DELIVERY": true
```

`SOURCE_ANCHORS` (verbatim): "SettingsService.cs -> ToastPreferencesHost (composition root); CompletionActionDispatcher.TickAsync -> ToastEventHook -> MainWindow.OnToastDispatcherEvent -> ToastPreferencesHost.ProcessEvent -> ToastPreferencesService; MainWindow Finished(:3318)/Failed(:3345)/Duplicate(:4036) -> ToastShouldDeliver -> ShowToast(:6299); MainWindow.xaml PANEL-TOAST-MENU -> OnOpenToastPreferences -> ToastPreferencesPanel; host.ToggleRequested -> MainWindow.OnToastToggleRequested."

## Readback

- Profile `completion-outbox.json` record with `REAL_OUTBOX_ACTION_ID` has `Status=Delivered` on disk.
- Profile `toast-preferences.json` versioned atomic store exists after the run (on-disk readback).
- `docs/evidence/TASK-0.97/deskpet/raw/static-source-checks.json` confirms exactly one pre-existing `new DispatcherTimer` in `CompletionActionDispatcher.cs` and zero OS toast API hits in production sources.

## Reason

The shipped composition root is live in the shipped executable: a REAL `CompletionOutbox.EnqueuePayloadComplete` action was claimed and `MarkDelivered` by the PRE-EXISTING guarded dispatcher `TickAsync`, which invoked the additive `ToastEventHook` (1 subscriber) and the shipped host gated the shipped in-app `ShowToast` via `ShouldDeliver`. No new framework, no new rendering path, no native OS toast API, no second polling loop. `INJECTED_SOURCE` labels injected id+event-type only and is never a tier; the dispatcher/gate/rendering path is shipped code. Owner acceptance pending; no self-acceptance.
