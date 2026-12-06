# DP-97-10 — REAL no-post-close delivery (OQ7)

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:39:42Z`
- Raw witnesses: `docs/evidence/TASK-0.97/deskpet/raw/scenario-A-report.json`, `scenario-A-child.json`, `scenario-A-postclose.json`

## Measured (verbatim from scenario-A-report.json)

```json
"POST_CLOSE_PROBE": "REAL app-close observation (DP-10 / OQ7): a second SHIPPED Gannet process (the same executable) is launched with a fresh validated --test-mode profile, processes a real outbox event, queues a second real action and then exits via MainWindow.Close(). The parent reads that process's outbox AFTER exit: the still-Pending record with null DeliveredUtc proves no delivery after exit. This is a real process close, not the trivial in-app consequence.",
"CHILD_PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\b30ad971764f473a864342868f7702a0",
"POST_CLOSE_CHILD_EXITED": true,
"POST_CLOSE_CHILD_EXIT_CODE": 0,
"CHILD_DONE": true,
"CHILD_APP_CLOSE_INITIATED": true,
"CHILD_PROCESSED_COUNT": 2,
"CHILD_DELIVERED_COUNT": 2,
"CHILD_SUPPRESSED_COUNT": 0,
"CHILD_PREEXISTING_TIMER_DISCLOSED": true,
"POST_CLOSE_EVENT_ID": "toast-smoke:postclose-242d92f066bf48deb936bc320c0393df|af6d16e388554702b27de08fa1479223|PayloadComplete|CompletionExtras",
"POST_CLOSE_OUTBOX_STATUS": "Pending",
"POST_CLOSE_DELIVERED_UTC": null,
"POST_CLOSE_DELIVERED_AFTER_EXIT": false,
"POST_CLOSE_NO_DELIVERY_AFTER_EXIT": true
```

## Readback (child proof file + child report + child outbox, verbatim)

`scenario-A-postclose.json`:

```json
{
  "event_id": "toast-smoke:postclose-242d92f066bf48deb936bc320c0393df|af6d16e388554702b27de08fa1479223|PayloadComplete|CompletionExtras",
  "status_before_close": "Pending",
  "pid": 5900,
  "profile_root": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\b30ad971764f473a864342868f7702a0",
  "reported_utc": "2026-11-22T22:39:42.3456465+00:00"
}
```

`scenario-A-child.json` (verbatim excerpt): `"CLOSE_PROBE_ROLE": "child"`, `"POST_CLOSE_STATUS_BEFORE_CLOSE": "Pending"`, `"APP_CLOSE_INITIATED": true`, `"DONE": 1`.

Parent read the child profile `completion-outbox.json` AFTER child exit: matching record still `Status=Pending` with `DeliveredUtc=null`.

## Reason

This is a REAL process-close observation (Qwen AD-97-01 hard requirement), not the trivial in-app consequence: a second shipped Gannet process processed a real outbox event, queued a second real action, exited via `MainWindow.Close()` with exit code 0, and the parent read that process's outbox after exit — the record remained `Pending` with null `DeliveredUtc`. No dispatch, no toast and no OS notification is possible after the process is gone. Internal child close-probe uses env var `GANNET_TOAST_SMOKE_CLOSE_PROBE=1` (not a user switch). Owner acceptance pending; no self-acceptance.
