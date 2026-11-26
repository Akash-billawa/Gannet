# DP-97-09 — Real completion event triggers in-app toast (no fabrication)

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:39:42Z` (A) / `2026-11-22T22:42:23Z` (C)
- Raw witnesses: `docs/evidence/TASK-0.97/deskpet/raw/scenario-A-report.json`, `scenario-C-report.json`

## Measured (verbatim from reports)

Scenario A — real delivered event:

```json
"REAL_OUTBOX_ACTION_ID": "toast-smoke:dispatcher-e421f85bd2f1433d83e0a3090a73ba21|74cefb9f6c0f4d36a7c00603c0080b12|PayloadComplete|CompletionExtras",
"REAL_OUTBOX_STATUS": "Delivered",
"REAL_OUTBOX_MAPPED_TYPE": "Completion",
"REAL_DISPATCHER_PROCESSED_DELTA": 1,
"LAST_DELIVERY_DELIVERED": true,
"LAST_DELIVERY_REASON": "enabled_by_preference",
"INJECTED_EVENT_PROCESSED": true,
"INJECTED_EVENT_DELIVERED": true,
"INJECTED_EVENT_REASON": "enabled_by_preference",
"JOURNAL_KIND_COUNTS": {
  "toast_display_toggled": 1,
  "toast_event_processed": 0,
  "toast_delivered": 2,
  "toast_config_changed": 1,
  "toast_flag_changed": 0,
  "toast_recovered": 0,
  "toast_invalid_store": 0
}
```

Scenario C — same shipped path with error disabled (real suppression):

```json
"REAL_OUTBOX_STATUS": "Delivered",
"REAL_DISPATCHER_PROCESSED_DELTA": 1,
"INJECTED_EVENT_PROCESSED": true,
"INJECTED_EVENT_DELIVERED": false,
"INJECTED_EVENT_REASON": "disabled_by_preference",
"LAST_DELIVERY_DELIVERED": true,
"LAST_DELIVERY_REASON": "enabled_by_preference",
"SUPPRESSED_COUNT": 1,
"JOURNAL_KIND_COUNTS": {
  "toast_display_toggled": 1,
  "toast_event_processed": 1,
  "toast_delivered": 1,
  "toast_config_changed": 1,
  "toast_flag_changed": 0,
  "toast_recovered": 0,
  "toast_invalid_store": 0
}
```

`INJECTED_SOURCE` (verbatim): "INJECTED_SOURCE (id + event type only): the smoke generates a unique 'toast-smoke:injected-*' id and passes it with the requested ToastEventType through the SHIPPED CompletionActionDispatcher.ToastEventHook static edge -> MainWindow.OnToastDispatcherEvent -> ToastPreferencesHost.ProcessEvent. The PROCESSING, delivered/suppressed counting, preference gating, persistence and journal emission are all real shipped code. The dispatcher probe below uses a REAL CompletionOutbox.EnqueuePayloadComplete action claimed by the SHIPPED dispatcher TickAsync — not a fabricated event count. No real download is synthesized and no OS toast is issued."

## Readback

- `REAL_OUTBOX_ACTION_ID` present with `Status=Delivered` in the profile `completion-outbox.json` on disk.
- Journal-kind counts in the reports are real emitted journal records (`toast.delivered`, `toast.event_processed`), not assertions.
- Default Warning off disclosed: scenario A `GATE_WARNING=false`, `ShowWarningToast=false`; no Warning toast was fabricated.

## Reason

The outbox action was claimed/delivered by the shipped dispatcher (real source), the additive hook published only AFTER real `MarkDelivered`, and the shipped service recorded `delivered=true / enabled_by_preference`. With error toggled off, the same shipped path recorded `delivered=false / disabled_by_preference` and journal `toast.event_processed=1` — a real gate suppression. No new toast control, no Windows Action Center entry, no new rendering path. `INJECTED_SOURCE` labels injected id+type only; it is never a tier and never upgrades a fabricated event into a real one. Owner acceptance pending; no self-acceptance.
