# DP-98-11 — Real production profile untouched (load-bearing safety DP)

- Verdict: **PROVEN (scoped)** · Tier: `REAL-ENGINE` · Composition qualifier: `shipped` · Measurement kind: `measured+readback`
- Captured UTC: `2026-11-23T00:03:00Z` (external readback after both runs)
- Raw witnesses: `deskpet/raw/fs-confinement-readback.json`, `deskpet/raw/scenario-A-report.json`, `deskpet/raw/scenario-B-report.json`

## Measured (verbatim from reports)

```json
"PROD_HASH_FILES": [
  "downloads.json",
  "downloads.json.bak",
  "settings.json"
],
"PROD_HASHES_BEFORE": {
  "downloads.json": "82C3E4B404D6DADC20ACF6C36A1B784F9D21B1A291996CD72B903CFC296974AA",
  "downloads.json.bak": "82C3E4B404D6DADC20ACF6C36A1B784F9D21B1A291996CD72B903CFC296974AA",
  "settings.json": "BBADC734819F54B69B62EB680EF4BF346E2470A0ADF27BA9F58CB025B454B1AE"
},
"PROD_HASHES_AFTER": {
  "downloads.json": "82C3E4B404D6DADC20ACF6C36A1B784F9D21B1A291996CD72B903CFC296974AA",
  "downloads.json.bak": "82C3E4B404D6DADC20ACF6C36A1B784F9D21B1A291996CD72B903CFC296974AA",
  "settings.json": "BBADC734819F54B69B62EB680EF4BF346E2470A0ADF27BA9F58CB025B454B1AE"
},
"PROD_BYTE_IDENTICAL": true,
"NO_PRODUCTION_PROFILE_MUTATION": true
```

Both scenario A and scenario B produced identical before/after hashes. External `Get-FileHash -Algorithm SHA256` was also taken immediately before each launch and after both runs; all three hashes were byte-identical across those independent observations.

## Readback

- In-process hashes (shipped smoke hook) and external PowerShell hashes agree exactly for all three files, in both scenarios.
- External `Test-Path C:\\Users\\Akash\\AppData\\Local\\Gannet\\soak-config.json` = `false`: no soak state was created in the production profile.
- `deskpet/raw/fs-confinement-readback.json` records the full before/after values and the agent process hygiene (only PIDs 47488 and 41568 were started and closed).

## Honest limit (disclosed, not concealed)

The production profile's pre-existing `journal\\observer-journal.db` has `LastWriteTimeUtc = 2026-11-23T00:00:58Z`, which falls inside the wall-clock observation window. That write is attributable to other Gannet processes that were already running (PID 26724, user-owned installed production app; PID 14520, r98ui-build UI-agent app); neither was started, focused, clicked or stopped by this evidence run. The soak's journal resolves to the disposable profile (DP-10 / `JOURNAL_PATH`), so this is not a soak write. Accordingly, this artifact does **not** claim the literal proposition "the production profile was entirely untouched"; it claims the scoped, measured proposition that **the soak wrote no state to the production profile and the three hashed production files are byte-identical before and after**.

## Reason

The load-bearing safety claim is supported by two independent hash observations (in-process and external), by the absence of any soak state file in the production root, and by code-path confinement (all soak writes resolve under the disposable `ProfileRoot.Root`). The concurrent journal write by non-agent processes is disclosed rather than hidden or misattributed. Owner acceptance pending; no self-acceptance.
