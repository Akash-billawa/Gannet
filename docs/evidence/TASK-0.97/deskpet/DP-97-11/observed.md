# DP-97-11 — No new polling loop

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T22:42:11Z`
- Raw witnesses: `docs/evidence/TASK-0.97/deskpet/raw/static-source-checks.json`, `scenario-B-idle-stability.json`

## Measured (verbatim from reports/witnesses)

`PRE_EXISTING_TIMER_DISCLOSURE` (verbatim from every report): "CompletionActionDispatcher.Start (lines ~73-78) creates a 500 ms DispatcherTimer and the single guarded TickAsync claim/deliver loop (lines ~94-104). Both PRE-DATE 0.97 (F7/F11) and are unchanged. 0.97 adds only the ToastEventHook invocation AFTER a real MarkDelivered; no second timer, no new loop, no delivery-policy change."

Static source scan (`static-source-checks.json`):

```json
"new_timer_pattern_hits_in_f27_sources": [],
"new_timer_pattern_hit_count": 0,
"timer_patterns_checked": ["new DispatcherTimer", "DispatcherTimer(", "new Timer", "new PeriodicTimer", "PeriodicTimer(", "System.Timers", "Task.Delay"],
"dispatcher_new_dispatchertimer_count": 1,
"dispatcher_timer_line": "_timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)",
"dispatcher_hook_line": "ToastEventHook?.Invoke(action.Id, ToastEventTypeFor(action.ActionType));",
"os_toast_api_hits_in_production_src": [],
"os_toast_api_hit_count": 0
```

Idle stability (`scenario-B-idle-stability.json`, verbatim values):

```json
"dispatcher_interval_ms": 500,
"idle_window_seconds": 8,
"expected_timer_ticks": 16,
"t0": {
  "outbox_sha256": "D7B3A682EB6281BB5C36BEAD3FC86736C2069A3806FC1F164C8AB89A38924D99",
  "outbox_record_count": 1,
  "journal_db_len": 4096,
  "journal_db_lastwrite_utc": "2026-11-22T22:41:09.5388607Z",
  "journal_wal_len": 593312,
  "journal_wal_lastwrite_utc": "2026-11-22T22:41:16.6680300Z",
  "prefs_sha256": "F036D3BBAD8D04E0276E01BBA458EB82C7BD8C0764334DCE64652B65FF07158F"
},
"t0_plus_8s": {
  "outbox_sha256": "D7B3A682EB6281BB5C36BEAD3FC86736C2069A3806FC1F164C8AB89A38924D99",
  "outbox_record_count": 1,
  "journal_db_len": 4096,
  "journal_db_lastwrite_utc": "2026-11-22T22:41:09.5388607Z",
  "journal_wal_len": 593312,
  "journal_wal_lastwrite_utc": "2026-11-22T22:41:16.6680300Z",
  "prefs_sha256": "F036D3BBAD8D04E0276E01BBA458EB82C7BD8C0764334DCE64652B65FF07158F"
},
"outbox_sha256_unchanged": true,
"outbox_record_count_unchanged": true,
"journal_db_len_unchanged": true,
"journal_db_lastwrite_unchanged": true,
"journal_wal_len_unchanged": true,
"prefs_sha256_unchanged": true
```

Exact event counts (scenario A, verbatim): `"TOGGLE_COUNT": 1, "PROCESSED_COUNT": 2, "DELIVERED_COUNT": 2, "SUPPRESSED_COUNT": 0, "JOURNAL_EMISSION_COUNT": 3`.

## Readback / measurement note

Verbatim from idle witness: "observer-journal.db is held open by the live Gannet process (SQLite), so a file hash was not readable; lock-safe signals used instead: byte length + last-write UTC for the DB and WAL, plus a SHA-256 hash and record count of the plain-text completion-outbox.json and a SHA-256 of toast-preferences.json. All were identical across the idle window."

Pre-existing stress evidence `docs/evidence/TASK-0.97/integration/Q97-stress-S1.json` / `Q97-stress-S2.json` records `background_polling: 0` (context, not re-measured here).

## Reason

No new Timer/DispatcherTimer exists in any F27 source; the only DispatcherTimer is the disclosed pre-existing 500 ms guarded loop at `CompletionActionDispatcher.cs:94-104`, hooked additively after real `MarkDelivered`. An 8 s live idle window (~16 timer ticks) produced no new outbox claim, journal write or preference write, and exact event counts match the measured reports. Honest limit: the journal DB hash was unreadable while locked; byte size + last-write UTC were used as lock-safe proxies and were unchanged. Owner acceptance pending; no self-acceptance.
