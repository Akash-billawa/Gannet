# TASK 0.14 (D-027) — Evidence: Before/After Persistence & Runtime Verification

Date: 2026-11-13 — Executor: OpenCode — Profile: `%TEMP%\Gannet-TestRuns\e12ac9a415fc745feef4fc46cf1dd28f` (harness `gannet-task-0.14-d027`, valid isolation sentinel).
All credentials used here are synthetic (`<synthetic token>`, second `<synthetic token>`). No real credentials were used; no passkey appears in any screenshot, report, log or handoff.

## Loopback fixture

- Passkey-requiring tracker `local_tracker_auth.py` on 127.0.0.1:18903: refuses any announce whose `passkey` query parameter is missing or wrong (HTTP 403, verified by direct probe with a wrong passkey), returns 200 with compact peers otherwise.
- Seeder: local aria2c seeding `gannet-d027-auth.torrent` (private fixture, `info` dict identical to `gannet-test-private.torrent`; `announce` rewritten to `http://127.0.0.1:18903/announce?passkey=<synthetic>`). Infohash (unchanged): `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`.
- Payload: `gannet-payload-small.bin`, 65,536 bytes, SHA-256 `AA3019A6A8E779A939BB17DC47F8AC3BDB6DA4DAD7AD95A26EFF9A6487D431CD`.
- NOTE on fixture bug (not product): the shared `local_tracker.py` encodes compact peers via `bytes(int(x))`, which yields zero-filled arrays; `local_tracker_auth.py` uses `bytes([int(a),int(b),int(c),int(d)])` and is correct.

## 1. Persistence before / after migration (the AT-14 finding)

State captured on a profile where the row + URL history were stored **before** this task's build was applied (legacy plaintext):

| File (before relaunch) | Plaintext passkey |
|---|---|
| `downloads.json` | PRESENT |
| `downloads.json.bak` | PRESENT |
| `settings.json` (`UrlHistory[0]`) | PRESENT |

After simply relaunching the migrated build (no other user action), the migration ran at `AppSettings.Load()` / `DownloadStore.Load()`:

| Check (after relaunch) | Result |
|---|---|
| Plaintext passkey in `downloads.json` | ABSENT |
| Plaintext passkey in `downloads.json.bak` | ABSENT |
| Plaintext passkey in `settings.json` | ABSENT |
| DPAPI marker `dpapi-v1` in `downloads.json` | PRESENT (row `Url`) |
| DPAPI marker `dpapi-v1` in `downloads.json.bak` | PRESENT |
| DPAPI marker `dpapi-v1` in `settings.json` | PRESENT (`UrlHistory[0]`) |
| Audit log (`store-audit.log`) | `migrated-tracker-secrets` ×2 (pid 25284) |
| Atomic temp files left behind | none observed |

## 2. Normal save path (post-migration)

The row was deleted from disk and re-added via the UI / "Redownload" row action after the migration had run. The normal `Save()` path wrote the row again:

`downloads.json` (row `Url`, truncated prefix):

```
magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test-private&tr=http%3A%2F%2F127.0.0.1%3A18903%2Fannounce%3Fpasskey%3Ddpapi-v1%2F...
```

`plaintext = False`, `protected (dpapi-v1) = True`. Same result for a second save cycle. The in-memory row keeps the clear URL (engine auth + duplicate detection work on the clear value; DPAPI ciphertext is randomised so it is never compared for equality).

## 3. Restart + authenticated-tracker verification

After a full relaunch of the migrated app, the restored row was resumed via the row action "Redownload":

- Tracker log (loopback only) shows the app's announce at 21:46:09 (`left=65536 event=started`) with a **new peer id**, followed by announce stop, i.e. the restored row authenticated to the passkey-requiring tracker **without any re-entry of the credential**.
- Payload re-downloaded to the isolated profile; SHA-256 == fixture (`AA3019A6...`).
- A wrong-passkey probe of the tracker was refused with HTTP 403 throughout (negative control: the tracker requires the credential, so an accepted announce is meaningful evidence).
- Picking the redacted `passkey=***` entry in the URL-history dropdown authenticated successfully (announce at 21:50:14 accepted) — the display→real lookup maps the redacted UI entry back to the stored protected value (in memory only).

## 4. Files that still contain the token verbatim (documented limitation, not JSON)

The full-profile plaintext scan after the normal save path reports exactly three remaining hits:

- `cache\metadata\dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435.torrent`
- `journal\0bbd124a28534f8f86407346361a1be0.state.json.torrent`
- `sessions\aria2-session.txt`

These are the **swarm's own copies** of the torrent/magnet (byte-identical `.torrent` payload + the engine's session record, containing the `announce-list` — this fixture's announce list embeds the passkey). They are not JSON and are required by the aria2 re-add/session-restore path (as established in TASK 0.11 / D-001 handling of sibling descriptors). Protecting them would break resume integrity checking; they are outside the "persistent JSON / exports / logs" scope of this fix but are recorded here as a residual risk with a recommended follow-up (encrypt or strip the credential from stored torrent descriptors and the aria2 session record, or store descriptors referenced-not-copied — needs its own task).

## 5. Export / diagnostics redaction

`AutoSmokeExport` smoke run (`--smoke-export-report/--smoke-export-path`) against the migrated profile:

- `export-urls.txt`: `passkey%3D%252A%252A%252A` (i.e. `passkey=***`), `plaintext=False`.
- `smoke-export-report.txt` (`ALL_URLS` / `SELECTED_URLS` lines): same redaction, `plaintext=False`.
- `HIST0=` line (URL-history sample in diagnostics): redacted via `TrackerSecret.RedactUrl`.

Row error messages are redacted at assignment (`DownloadRow.SetTerminated`), so engine/parse errors that quote the URL cannot leak the credential into the UI, the store or reports.

## 6. URL-history UI

The history dropdown in the Add-URL dialog renders each entry redacted (`...passkey%3D%252A%252A%252A`); picking the entry maps back to the real stored value in memory. Screenshot: `at14-history-dropdown-redacted.png` (redacted `***` visible; no credential).

## 7. Isolation statement

Everything above was executed inside the isolated profile only: dedicated downloads/journal/metadata-cache/session/log/evidence roots, 32-hex isolation sentinel, `--test-mode --test-profile` launches. No fixture/payload/credential escaped the isolated profile's roots; no installer was rebuilt; no git operation performed; R-01 not actioned.

**Isolation incident (honest record):** two `--test-mode --test-profile` launches with an INVALID isolation sentinel (a harness mistake, runId not 32 hex) were refused by the app - but the refusal path wrote into the PRODUCTION profile anyway: 2 appended lines in prod `cli-errors.log` (refusal text + temp path, pids 34744/25656, 21:33:38 / 21:34:00 local), 2 appended `skip-empty` lines in prod `store-audit.log`, and `settings.json` mtime bumped to 21:34:01 local (content scan: no test markers - only ordinary DPAPI-protected secrets). No test data, payload, fixture or credential reached the production profile; the production profile was NOT migrated; the affected production files were left untouched (rule: never restore/rewrite production). Filed as **D-028** (OPEN, not fixed - out of D-027 scope). All valid-sentinel launches in this task wrote ONLY to the isolated roots.

## 8. Unit tests

New focused suite `src/Gannet.Core.Tests/TrackerSecretTests.cs` (15 tests; synthetic credentials only; exact secret strings asserted; escape-aware assertions for percent-encoded nesting). Full suite: 801/801 passed (net8.0). See `TEST-RESULTS.md` TASK 0.14 entry for counts.
