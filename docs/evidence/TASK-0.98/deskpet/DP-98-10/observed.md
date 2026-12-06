# DP-98-10 — Real disposable profile confinement

- Verdict: **PROVEN** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-22T23:56:31.5220220Z` (A) / `2026-11-22T23:59:18.7530373Z` (B)
- Raw witnesses: `deskpet/raw/fs-confinement-readback.json`, `deskpet/raw/scenario-A-report.json`, `deskpet/raw/scenario-B-report.json`

## Measured (verbatim from reports)

```json
"PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915",
"PROFILE_RUN_ID": "9465e0bc2a5143cc9f72a844224ea915",
"TEST_MODE_ENABLED": true,
"PROFILE_UNDER_AUTHORIZED_TEST_ROOT": true,
"PROFILE_IS_PRODUCTION": false,
"SOAK_STORE_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915\\soak-config.json",
"SOAK_STORE_EXISTS": true,
"SOAK_STORE_PERSISTED_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915\\soak-config.json",
"SOAK_STORE_UNDER_PROFILE": true,
"JOURNAL_PATH": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915\\journal\\observer-journal.db",
"JOURNAL_UNDER_PROFILE": true,
"DOWNLOADS_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915\\downloads",
"DOWNLOADS_UNDER_PROFILE": true,
"PROD_SENTINEL_PRESENT": false
```

`CONFINEMENT_DISCLOSURE` (verbatim): "Every new file written by the soak path is resolved under ProfileRoot.Root, a validated --test-mode run root under %TEMP%\\Gannet-TestRuns. The production profile is read only for before/after hashing and is never a write target."

## Readback (real FS observation, outside the app process)

- `mkprofile` created `...\\Gannet-TestRuns\\9465e0bc2a5143cc9f72a844224ea915` (scenario A) and `...\\Gannet-TestRuns\\13421e98886f485ba69b2c24ab494cc3` (scenario B), each with a `test-run.json`.
- Profile A on disk: `soak-config.json` (261 bytes, written 2026-11-22T23:56:31Z), `journal\\observer-journal.db` (110592 bytes, 23:56:31Z), `speed-graph.json` (124 bytes), `downloads\\`, `settings.json`, `queue.db`, `caps.db`, etc. — all under the disposable root.
- `SOAK_STORE_PERSISTED_PATH` read back from the on-disk `soak-config.json` equals the file path under the disposable profile.
- Production root has **no** `soak-config.json` (external check `Test-Path` = false).

## Reason

Every soak-state write is confined to a fail-closed validated `--test-mode --test-profile` root under `%TEMP%\\Gannet-TestRuns`: the versioned soak store, the real journal, the speed-graph anchor state and the downloads root all resolve under that disposable root, and the in-app readback flags plus independent on-disk listing agree. The production profile is read only for hashing. No state from this run was written to the production profile. Owner acceptance pending; no self-acceptance.
