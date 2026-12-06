# TASK 0.98 — §7 exchange SUBMISSIONS (v1.1, re-measured; decisions PENDING)

v1.1 re-filed against the re-measured 16-anchor soak evidence (`integration/v11/shell-soak-smoke-report.json`, `integration/v11/res-disposition-matrix-v11.json`, `build/res-per-obligation-linkage.md`). These are agent-authored submissions (claim / expected_failure_class / manual_check / transcript / journal), NOT reviewer decisions. `qwen/s7-exchanges.txt` remains a PENDING placeholder. No self-acceptance; owner acceptance pending.

Oracle independence: all readbacks come from a separately built shipped `Gannet.Shell.exe` run in a fresh disposable `--test-mode --test-profile` profile, parsed from the emitted JSON report and the per-segment real code paths — not from the claim's own assertions.

## Exchange 1 — pre-run semantics

- **Claim:** soak execution is bounded and event-driven; no unbounded runs; no production profile mutation; no new polling in production code; RES-97-02 excluded.
- **expected_failure_class:** `unbounded_soak_run` (secondary `production_profile_mutation`, `new_polling_in_production`).
- **manual_check (discriminating cases):**
  - (a) Both bounds with readback on the real shipped exe: Run A `workload_completed` / 200 events; Run B forced-predicate `duration_reached` / 10 events (workload NOT reached); `BOUNDS_ENFORCED_WITH_READBACK=true`; max workload 5000 and duration clamped 0.01–5.0 min — no unbounded path. Pins R-98-08/10/12/18/21 PASS.
  - (b) Disposable confinement: all state under the validated `--test-profile` root; `PROD_BYTE_IDENTICAL=true`, `PROD_SENTINEL_PRESENT=false`, 3 hashed production files byte-identical. DP-11 **scoped**: concurrent non-agent processes wrote the pre-existing production journal; the literal global "production untouched" claim is NOT made — only "this soak wrote zero production state; hashed files byte-identical."
  - RES-97-02 exclusion: `MATRIX_EXCLUDED_ID=RES-97-02`, never a row.
  - No new polling: `NEW_TIMER_FIELD_COUNT=0`, 0 background polling in stress S1/S2.
- **transcript:** `integration/v11/shell-soak-smoke-report.json` (keys above), `integration/Q98-stress-S1.json`, `S2.json`, `build/TASK-098-core-v11.trx`.
- **journal:** real `TorrentJournal` emission counts in the report; `soak.matrix_generated` now carries `disposition_counts` and a `per_res[]` array of `{res_id, disposition, reason}` — measured, not asserted.
- **Reviewer decision:** PENDING.

## Exchange 2 — post-run wiring and integration

- **Claim:** the soak harness is instantiated and subscribed in the shipped app; soak execution drives existing reporting from real components; the 16-row matrix includes all RES-82-01…RES-97-01 with dispositions derived from each obligation's own named feature anchor.
- **expected_failure_class:** `unwired_production_entry_point` (secondary `new_polling_loop`, `matrix_incomplete`, `blanket_disposition`).
- **manual_check:**
  - DP-07 shipped-root (GOV-83-03/G14): real shipped `Gannet.Shell.exe`, `HOST_WIRED=true`, `SOAK_DELEGATE_SUBSCRIBER_COUNT=1`, shipped SpeedGraph and Toolbar hooks anchored, `DONE=1`, `BOUNDS_ENFORCED_WITH_READBACK=true`. A harness-only trace does NOT satisfy this (G13).
  - AD-98-01 per-obligation anchors: `SEGMENT_COUNT=16`, `SEGMENT_PASSED_COUNT=16`, 16 distinct named anchors with genuine readbacks (`build/res-per-obligation-linkage.md`). Each matrix row's reason is `anchor=<named path>;readback=<measured value>` — `no_blanket_reason=true`, `MATRIX_DISPOSITION_COUNTS={discharged:16,partial:0,deferred:0}`. RES-97-01 now has a real toast-preference gating segment (`ToastFacts.EnabledFor`), not the harness-running claim.
  - DP-17: 0 background polling, no new validation engine, existing shipped smoke/reporting reused.
  - Matrix completeness: all 16 tracked obligations present, RES-97-02 excluded. This submission does NOT claim per-obligation self-acceptance — all dispositions remain reviewer classification.
- **transcript:** `integration/v11/shell-soak-smoke-report.json`, `integration/v11/res-disposition-matrix-v11.json`, `build/res-per-obligation-linkage.md`, `integration/Q98-engine-proofs.json` (v1.0 shipped-root; v11 re-measurement in the report above), `deskpet/DP-98-07..12/observed.md`.
- **journal:** `soak.matrix_generated` rows=16 with per_res reasons; static-edge subscriber count 1.
- **Reviewer decision:** PENDING.

## Standing note

No reviewer verdict is anticipated. Reviewer decisions originate from the reviewer, in sequence, after these submissions. Owner acceptance pending; no self-acceptance.
