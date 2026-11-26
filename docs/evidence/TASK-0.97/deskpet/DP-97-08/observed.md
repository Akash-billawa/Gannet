# DP-97-08 — Real display preference persists and applies

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:41:11Z` (scenario B) / `2026-11-22T22:42:23Z` (scenario C)
- Raw witnesses: `docs/evidence/TASK-0.97/deskpet/raw/scenario-B-report.json`, `scenario-C-report.json`, `scenario-{B,C}-panel.png`

## Measured (verbatim from reports)

Scenario B — `--smoke-toast-toggle warning:on --smoke-toast-event warning`:

```json
"TOGGLE_TYPE": "Warning",
"TOGGLE_VISIBLE": true,
"TOGGLE_REQUEST_CREATED": true,
"TOGGLE_SOURCE": "toast-panel",
"TOGGLE_COUNT_DELTA": 1,
"TOGGLE_STATIC_SUBSCRIBER_COUNT": 1,
"LATEST_TOGGLE_EVENT_TYPE": "Warning",
"TOGGLE_PERSISTED": true,
"GATE_COMPLETION": true,
"GATE_ERROR": true,
"GATE_WARNING": true,
"GATE_TOGGLED_TYPE": true,
"PANEL_OPENED": true
```

Scenario C — `--smoke-toast-toggle error:off --smoke-toast-event error`:

```json
"TOGGLE_TYPE": "Error",
"TOGGLE_VISIBLE": false,
"TOGGLE_REQUEST_CREATED": true,
"TOGGLE_SOURCE": "toast-panel",
"TOGGLE_COUNT_DELTA": 1,
"TOGGLE_PERSISTED": true,
"GATE_ERROR": false,
"GATE_TOGGLED_TYPE": false
```

Scenario A default note (verbatim): `"DEFAULT_WARNING_NOTE": "Frozen config default has ShowWarningToast=false (spec §2.1): the duplicate-link Warning toast is gated off until the user enables it; Completion/Error defaults stay on."`

## Readback (on disk + UIA)

Scenario B profile `toast-preferences.json` (verbatim):

```json
{
  "Version": 1,
  "MasterEnabled": true,
  "ShowCompletionToast": true,
  "ShowErrorToast": true,
  "ShowWarningToast": true,
  "IsValid": true
}
```

Scenario C profile `toast-preferences.json` (verbatim):

```json
{
  "Version": 1,
  "MasterEnabled": true,
  "ShowCompletionToast": true,
  "ShowErrorToast": false,
  "ShowWarningToast": false,
  "IsValid": true
}
```

- DeskPet UIA `snap_362` + `scenario-B-panel.png`: Warning toasts checkbox visually **CHECKED**.
- DeskPet UIA `snap_370` + `scenario-C-panel.png`: Error toasts checkbox visually **UNCHECKED** (Warning remains unchecked at its default).
- `PANEL_OPENED=true` and the 8 new panel AutomationIds were observed through the shipped `PANEL-TOAST-MENU -> OnOpenToastPreferences -> ToastPreferencesPanel` edge (`deskpet/raw/deskpet-uia-observations.json`).

## Reason

A user-initiated toggle via the shipped host edge (`source=toast-panel`) persisted through the versioned atomic `ToastStore` and changed the real gate (warning default-off -> on; error on -> off). Persistence is an on-disk readback, not an in-memory assertion; the panel readback is both a UIA observation and a visual screenshot. No automatic/system source mutates display state. Owner acceptance pending; no self-acceptance.
