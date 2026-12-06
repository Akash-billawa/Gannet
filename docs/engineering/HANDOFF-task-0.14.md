# HANDOFF - TASK 0.14: D-027 Tracker-Passkey Persistence Eliminated

Date: 2026-11-13 - Executor: OpenCode - Status: **COMPLETE - control returned to ChatGPT**

Objective: tracker passkeys must never be persisted in plaintext in Gannet's row store, backups, settings, exports, or diagnostic output, while authenticated trackers remain usable after a restart. **No other task was started. No git operations. No installer rebuild. R-01 not actioned. D-023..D-026 untouched. AT-11 untouched.**

---

## 1. D-027 disposition: VERIFIED

Both required legs are evidenced: (a) persistence inspection across every persistent JSON and backup file, and (b) runtime behavior of an authenticated tracker across a full application restart.

## 2. Root cause and exact files changed

**Root cause:** the product had no protection or redaction step for tracker credentials anywhere on the persisted-output path. `SecretProtector` only DPAPI-protected stored passwords/proxy secrets; tracker `passkey=` (inside the magnet `tr=` value or on the tracker URL itself) flowed verbatim into the row store, the history settings file, exports, diagnostics and row error messages.

**New files:**
- `src/Gannet.Core/Models/TrackerSecret.cs` - protect/unprotect/redact for query-parameter credentials (nested `tr=` values supported, depth-bounded; idempotent; `Windows DPAPI DataProtectionScope.CurrentUser` via the existing `SecretProtector`; `Redacted = "***"`).
- `src/Gannet.Core/Models/TrackerSecretListConverter.cs` - settings `UrlHistory` converter (protect on write, unprotect on read).
- `src/Gannet.Core.Tests/TrackerSecretTests.cs` - focused D-027 suite (synthetic credentials; exact secret strings asserted).
- `docs/engineering/evidence/task-0.14-d027-2026-11-13/` - evidence bundle (EVIDENCE.md, redacted export + smoke report, UI screenshots).

**Changed files:**
- `src/Gannet.Shell/DownloadModels.cs` - `DownloadStore.Save` protects row `Url`/`Referrer`/`ParentUrl`/`SourceUrl` on persist; `DownloadStore.Load` unprotects rows, runs legacy migration (`MigratePlaintextSecrets`: detect plaintext in `downloads.json`/`.bak`, protect atomically, audit `migrated-tracker-secrets`, then re-write the backup from the protected store so the backup cannot resurrect plaintext); `AppSettings.Load` rewrites legacy plaintext history entries (atomic save); `AppSettings.Save` is now atomic (temp + replace); `SetTerminated` redacts the stored row error message.
- `src/Gannet.Shell/MainWindow.xaml.cs` - export URL list redacts (`RunExport`); smoke/diagnostic report `HIST0=` sample redacted.
- `src/Gannet.Shell/FileInfoDialog.xaml.cs` - URL-history dropdown shows redacted entries (`passkey=***`) with a display-to-real lookup so a picked entry still authenticates (in memory only).
- `src/Gannet.Shell/GrabberProjectStore.cs` - crawl results and sync manifests protect URLs on write and restore them on load.

**Docs changed:** `DEFECT-REGISTER.md` (D-027 -> VERIFIED), `SECURITY-REGISTER.md` (S-004 -> VERIFIED), `TEST-RESULTS.md` (TASK 0.14 section), `TEST-ISOLATION.md`, `REQUIREMENTS-TRACEABILITY.md`, `ROADMAP.md`, `RELEASE-CHECKLIST.md`, this file; new evidence folder.

## 3. Protection mechanism and migration design

- **Mechanism:** Windows DPAPI, `DataProtectionScope.CurrentUser` (the store lives in the user's own `%LOCALAPPDATA%\Gannet` and the product runs as the interactive user - the correct scope; a store copied to another Windows account cannot decrypt the credential). Protected values are URL-encoded inside the same query parameter, so parameter names, their order and the rest of the URI stay byte-identical; the parameter list is `passkey, authkey, apikey, api_key, token, access_token, secret, secret_key, password, passwd, pd_key, auth, key` (case-insensitive, name side only).
- **Nested URLs:** magnet `tr=` values carry the tracker URL one level down; the helper recurses (bounded depth 3) so a passkey inside an embedded tracker URL is protected too.
- **Runtime:** in-memory row models keep the clear (decrypted) URL for the engine and for duplicate detection; DPAPI ciphertext is randomised per call and is never used for equality or comparison.
- **Migration:** at `DownloadStore.Load()` / `AppSettings.Load()`, legacy plaintext values are detected (`ContainsPlaintextSecret`), protected, and re-written atomically (GUID temp + `File.Move(overwrite: true)`); idempotent (already-protected values untouched); the `.bak` is re-synced from the protected store only when the store verifies clean, otherwise the backup is kept as-is (never discards the only copy); on any protection failure the credential is left untouched and an audit line is written without the credential (`migrate-tracker-secrets-failed`/`-partial`); atomic writes mean a crash cannot leave a half-written file and a backup cycle cannot resurrect plaintext.
- **Invariants verified in tests:** (1) protected output contains neither the exact secret nor any substring of it; (2) second save/backup cycle stays plaintext-free; (3) malformed protected values degrade to an unauthenticated announce (`hadFailure=true`), never to thrown exceptions or silent credential swap; (4) protection failure never silently erases the credential.

## 4. Before/after persistence evidence (synthetic credentials)

Profile `%TEMP%\Gannet-TestRuns\e12ac9a415fc745feef4fc46cf1dd28f` (`gannet-task-0.14-d027`, valid 32-hex sentinel) was seeded with a pre-migration build storing the synthetic magnet. **Before relaunch:** plaintext `<synthetic token>` present in `downloads.json`, `downloads.json.bak`, `settings.json` (3/3). **After relaunch (migration):** zero plaintext hits in all three; `dpapi-v1` markers present (row `Url`, history entry); `store-audit.log` shows `migrated-tracker-secrets` x2. Normal save path afterwards (Redownload) re-wrote the row without plaintext, twice. Full plaintext scan of the whole profile after the normal save path reports hits only in the three swarm metadata/session copies (see §9).

Stored (truncated) row `Url` after migration:
`magnet:?xt=...&tr=http%3A%2F%2F127.0.0.1%3A18903%2Fannounce%3Fpasskey%3Ddpapi-v1%2F...`

## 5. Backup, export, logging and diagnostic redaction results

- Backup: post-migration `downloads.json.bak` is plaintext-free and carries the marker (re-synced from the protected store during the same migration pass).
- Export (`RunExport`, smoke `--smoke-export-path`): `passkey%3D%252A%252A%252A` (i.e. `***`); no credential; file verified.
- Diagnostics: smoke report `ALL_URLS` / `SELECTED_URLS` carry the same redaction; `HIST0=` (URL-history sample) redacted; both verified plaintext-free in the captured report file.
- Row error messages: redacted at `SetTerminated`, so engine/parse errors quoting the URL carry no credential (the report's `ERROR=`/`ERRORS=` lines included).
- Logs: `store-audit.log` records only neutral audit words (`migrated-tracker-secrets`, `skip-empty-clean`); no credential.
- UI summaries: history dropdown shows `passkey=***`; the editable URL field shows the user's own input (input surface - documented boundary).

## 6. Restart and authenticated loopback-tracker verification

- Loopback fixture: passkey-requiring tracker `local_tracker_auth.py` (127.0.0.1:18903; HTTP 403 on missing/wrong passkey - confirmed by direct wrong-passkey probe); local aria2c seeder; generated `gannet-d027-auth.torrent` (same `info` dict as `gannet-test-private.torrent`, infohash `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435`, announce rewritten to the auth tracker).
- Flow: add magnet -> Start Download -> payload completes (hash == fixture) -> app closed -> **relaunch** -> payload deleted from disk -> row action **Redownload** -> engine announced at 21:46:09 (`left=65536 event=started`, new peer id) and re-downloaded the payload; SHA-256 == fixture (`AA3019A6...`). No re-entry of the credential was required - the decrypted credential came from the protected store.
- URL-history dropdown: redacted entry picked -> announce accepted at 21:50:14 (lookup works).
- Wrong-passkey negative control held throughout (tracker 403), so an accepted announce is meaningful evidence that the decrypted credential reached the engine.

## 7. Build and full-suite results

```
dotnet build -c Release  -> 0 Warning(s), 0 Error(s)   (rebuilt after the converter fix)
dotnet test  (net8.0)    -> Passed!  Failed: 0, Passed: 801, Skipped: 0, Total: 801 (58 s)
```

Honest note: the first suite run ABORTED - `TrackerSecretListConverter.Read` passed its own `options` back into `JsonSerializer.Deserialize`, recursing until stack overflow (the app's attribute-converter path was unaffected, which is why the app was never observed broken). Fixed by reading the JSON array manually. A second run gave 800/801 - six D-027 assertions were written against unescaped strings while the implementation percent-encodes query values (by design, for correct nesting); the assertions were made escape-aware (and one marker assertion now uses the double-escaped form). Final run: **801/801**.

## 8. Production-isolation checks (before/after)

**ISOLATION INCIDENT - reported honestly:** two of this task's `--test-mode --test-profile` launches carried an INVALID isolation sentinel (runId not 32 hex - a harness mistake during profile setup; both were refused before any payload/store work). The app's refusal path nonetheless wrote into the PRODUCTION profile `%LOCALAPPDATA%\Gannet` (all read-only-verified afterwards):

- `cli-errors.log` - 2 appended lines (refusal text + test path; pids 34744/25656; 21:33:38 / 21:34:00 local). Earlier lines of the same class (13:48:52, 13:50:30, 14:11:26, 17:05:40) pre-existed from earlier tasks' refusals.
- `store-audit.log` - 2 appended `skip-empty` lines (16:03:38Z pid=34744, 16:04:01Z pid=25656).
- `settings.json` - LastWriteTime bumped to 21:34:01 local (no test markers found; normal DPAPI-protected secrets only; byte-level comparison impossible without a baseline - content NOT verified byte-identical, but no test data present and no data loss evidenced).

All three affected files were LEFT IN PLACE (rule: never restore/rewrite production; R-01 evidence chain preserved). No fixture, payload, credential or test data reached the production profile; the production profile was NOT migrated (all migration evidence comes from the disposable profile); the stray writes are append-only diagnostics from the refusal path. Filed as **D-028** (OPEN, P1 isolation, NOT fixed - out of D-027 scope; also matches the pre-existing refusal-path class). All OTHER launches in this task (valid-sentinel isolated profile) wrote ONLY to the isolated roots.

| Check | Result |
|---|---|
| `%LOCALAPPDATA%\Gannet` | NOT migrated; NOT read for D-027 logic; **3 files appended/bumped by the two refused launches (see above); otherwise unchanged; left untouched** |
| Real Downloads directory | untouched (newest mtime 16:36:55, user workbook) |
| Browser host manifests (`com.gannet.host*.json`) | untouched: `677876B9...` / `206B35A3...` (byte-compare, before vs after) |
| HKCU `...\Run\Gannet` | untouched: installed production exe |
| Gannet test processes | none left running by this task (isolated instances closed; seeders/trackers are fixture processes on loopback) |
| Installer | not rebuilt, not redeployed |
| R-01 | not investigated, not attributed, not actioned (the 21:34:01 prod writes are fully attributed to this task's two refused launches via pid/timestamp correlation) |
| Git | no git operation of any kind; all changes remain in the working tree |
| Fixtures/payloads/credentials escaped roots | none to production roots; all test artifacts inside the isolated profile or the fixture scratch directory |

## 9. Remaining risks and next smallest task

**Remaining risks / limits (recorded, not fixed):**
1. The swarm's own copies - `cache\metadata\<infohash>.torrent`, `journal\<id>.state.json.torrent` and `sessions\aria2-session.txt` - still embed the magnet/announce-list verbatim (this fixture's announce URL carries the passkey). They are swarm metadata/session state, not JSON, and are required by the aria2 re-add/session-restore path (D-001 sibling-descriptor design). A follow-up task should strip/encrypt credentials in stored descriptors/session state or store a sanitised announce list with a side-channel recovery - **recommended next smallest task: harden the stored-descriptor path** (or, first, a decision on descriptor sanitation).
2. Path-embedded credentials (`/announce/<key>`) cannot be told apart from ordinary path segments; not protected.
3. DPAPI `CurrentUser`: a store moved to another Windows account degrades to an unauthenticated announce (never leaks) - documented in code and registers.
4. Exported URL lists are redacted: re-adding an exported list loses the credential; it must be re-entered (by design).
5. The editable URL field and Properties dialog show the user's entered URL (input surface, not a summary) - documented boundary.
6. Legacy plaintext in the user's production profile was NOT migrated (task rule); it remains verbatim until the user authorizes the production migration.
7. **D-028 (OPEN):** the test-mode refusal path wrote diagnostics into the production profile during this task (see §8). Left unfixed (D-027 scope). Until D-028 is fixed, ANY refused test-mode launch can touch the production profile - the user/ChatGPT should treat refused launches as production-writes.
7. Grabber protection was code-audited (unit-of-work pattern identical to the store path) but not driven end-to-end live; export redaction was verified via the smoke path, not the interactive file picker.
8. AT-14 was NOT formally re-run as an acceptance criterion; the persistence/redaction legs are app-verified, the rest of the AT-14 matrix is unchanged from TASK 0.13.

**Next smallest task (if authorized):** descriptor-store credential hardening (risk 1), or authorization to migrate the production profile's legacy plaintext values with the same code path.

## 10. Confirmation

- The production profile was NOT migrated and NOT read for the D-027 fix; however, two REFUSED test-mode launches appended diagnostics into it (cli-errors.log, store-audit.log, settings.json mtime) - see §8; files left in place; filed as D-028 (OPEN, not fixed).
- Installer not rebuilt, not deployed.
- No git operations or commits; uncommitted work preserved (all changes are working-tree edits).
- No other task started: D-023/D-024/D-025/D-026 untouched; AT-11 not implemented; no new acceptance campaign; R-01 not actioned.
- Control returned to ChatGPT.
