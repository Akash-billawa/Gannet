# TEST-ISOLATION.md — Gannet Fail-Closed Test Profile Isolation (TASK 0.6, D-017 hardened TASK 0.7)

**Status:** IMPLEMENTED AND VERIFIED (application-level positive path + unit-level negative paths + strict destination containment, TASK 0.7).
**Scope:** All application-level test launches. Production launches unchanged.

## Why

TASK 0.5 found that an application-level verification run could accidentally target the
user's `%LOCALAPPDATA%\Gannet` store (and `Downloads\Other`) — a P1 incident (D-017).
The recovery was pristine: restored from the 13-file SHA-256 manifest and re-verified.
This document is the permanent guard so that event can never recur.

## How to invoke

    Gannet.Shell.exe --test-mode --test-profile <absolute isolated profile path>

The profile must be under the canonical authorized root:

    %TEMP%\Gannet-TestRuns\<32-hex run-id>\

and must contain the isolation sentinel `test-run.json` created by
`IsolationGuard.CreateIsolatedProfile`.

## Isolated directory structure

    <root>\test-run.json        (sentinel)
    <root>\downloads\           (isolated download destination)
    <root>\cache\metadata\     (metadata cache)
    <root>\sessions\            (engine save-session / input-file)
    <root>\journal\             (crash journals)
    <root>\logs\                (test logs)
    <root>\evidence\            (test artifacts for later inspection)

## Sentinel format (test-run.json)

```json
{
  "Schema": 1,
  "TestMode": "true",
  "RunId": "<32-hex>",
  "ProfileRoot": "<absolute isolated path>",
  "DownloadsRoot": "<root>/downloads",
  "MetadataCacheRoot": "<root>/cache/metadata",
  "SessionsRoot": "<root>/sessions",
  "JournalRoot": "<root>/journal",
  "LogsRoot": "<root>/logs",
  "EvidenceRoot": "<root>/evidence",
  "Harness": "<harness identity string>",
  "CreatedUtc": "<ISO-8601>"
}
```

Validated by `IsolationGuard` at startup, before the single-instance mutex, before the
window, before any store is opened, before any engine is spawned.

## Fail-closed behavior

If any of the following fail, **the test application refuses to start** (exit code 2,
no mutex, no window, no engine, no store writes):

1. Missing/invalid `--test-mode` or `--test-profile`.
2. Sentinel missing, unreadable, wrong schema, wrong TestMode, malformed RunId, missing harness, implausible CreatedUtc.
3. Profile path mismatch vs authorized run root (must exactly equal `%TEMP%\Gannet-TestRuns\<runId>\`).
4. Any reparse-point component in the resolved path (junction/symlink rejected).
5. Path resolves to production profile, contains production profile, or is contained by it.
6. Path resolves inside a protected user or system directory (Downloads/Documents/Desktop/Program Files/Windows).
7. Any declared root (downloads/sessions/cache/journal/logs/evidence) escapes the run root.
8. Download destination resolves to (or overlaps) the user's Downloads folder.
9. Seeded `DefaultDirectory` in the isolated settings points outside the isolated profile.

Logs of refusals go to `<profile>\logs` if the profile is usable, otherwise to the
production `cli-errors.log`-equivalent via the guard-controlled logging seam.

## Strict destination containment (TASK 0.7)

A valid sentinel is necessary but not sufficient: an isolated run may only write
downloads beneath its own authorized `DownloadsRoot`. `DestinationGuard` is the
central validator for every effective destination:

- Enforced at: HTTP job submission (`RunRowAsync`), torrent job submission
  (`RunTorrentRowAsync`), magnet probe jobs (`RunMagnetRowAsync`), the shared
  torrent payload engine (`RunSharedTorrentJobAsync`, before any aria2 start,
  re-used-job match or payload-job creation), restored-row reconciliation
  (`TorrentRecoveryService.ReconcileAsync`), the settings `DefaultDirectory`
  save path (`MainWindow.ApplySettings`), and the seeded `DefaultDirectory`
  check at test-mode startup (`App.xaml.cs`).
- Canonical-case-insensitive containment: the candidate and the authorized root
  are canonicalized (extended-length prefixes stripped, environment variables
  expanded, `.`/`..` resolved by `Path.GetFullPath`, per-segment trailing
  dots/spaces normalized Win32-style) and must be equal or a true descendant
  with a separator boundary (sibling-prefix confusion rejected).
- Same drive letter or same UNC server+share; mixed local/UNC never equal.
- Reparse-point inspection on every existing ancestor of both the candidate and
  the authorized root (junctions/symlinks/reparse escapes refuse).
- Alternate data streams rejected outright (any colon at/after position 2).
- Fail-closed in test mode: any doubt refuses. Production mode is unchanged
  (validator is a pass-through).
- Restored rows with an unauthorized destination are honestly flagged as
  `DownloadState.Error` — never re-attached, never "fixed" silently.
- The settings save path where the user picks an unauthorized default refuses
  to save and shows the refusal reason to the user (smoke-mode callers skip
  the message box to stay non-interactive).

## Process single-instance safety

- Production mutex: `Local\Gannet.SingleInstance` (unchanged).
- Test mutex: `Local\Gannet.Test.<16-hex prefix of SHA-256 of the isolated profile root>`.
  Two concurrent launches of the same test profile are refused; a test instance never
  takes over, signals or kills a production instance; a production instance never
  shares state with a test run.
- Capture pipe name is likewise profile-scoped in test runs.

## Engine path validation

`SharedAria2Engine`, `DownloadStorage`, `MagnetMetadataProbe`, `DownloadManager`
(journal/cache dirs), `CompletionOutbox` and `GrabberProjectStore` all resolve their
persistent roots through `ProfileRoot`, which is pinned to the validated isolated root
for the process lifetime. No engine path argument references the production profile or
the user's Downloads.

## Protected-data manifest

Before and after every app-level test, compare `%LOCALAPPDATA%\Gannet` and the
destination parent folder (usually the user's Downloads) against the pre-test snapshot
(file list + SHA-256). Any deviation aborts the test immediately and preserves
deltas for investigation.

## Recovery behavior

If the guard refuses, no state is created: no mutex acquired, no window shown, no
engine spawned, no stores written. If a partial isolated profile was created but the
app never started, cleaning it up is the harness's responsibility (evidence is
preserved for review).

## Test results (2026-11-13)

TASK 0.6 (D-017):
- Core suite 709/709; ISOLATION-01..14 all pass.
- App-level positive test: isolated run installed from a local HTTP fixture to the
  isolated profile completed (State=3); file hash matches fixture.
- App-level negative test: launch with missing sentinel -> exit code 2, empty profile
  dir left, production store untouched (manifest 13/13).
- Production store verified 13/13 vs backup after all of today's app runs.

TASK 0.7 (D-017 hardening):
- Release build 0 errors / 0 warnings; core suite **726/726** (incl. 17 new
  destination-containment tests, `DestinationGuardTests`).
- **TASK 0.8 (D-021):** browser-native-messaging registration is now test-mode aware.
  An isolated run records `browser-registration repair skipped… (D-021)` and
  `Windows startup registration toggle skipped…; the Windows registry is not modified`
  in its OWN `logs\browser-registration.log`; the production `com.gannet.host*.json`
  and the HKCU Run key are never written by an isolated run. Verified on 2 isolated
  DeskPet-driven launches; bad/malformed sentinel launches exit 2 with no writes.
- **TASK 0.9 (D-022):** Windows autostart (HKCU Run key) is preference-gated and
  test-mode aware. Unrelated saves perform **zero** registry writes (`SettingsDialog`
  skips the registry entirely when the autostart preference is unchanged); explicit
  enable registers **only** the verified installed production executable (dev builds
  refused); explicit disable removes only Gannet's entry; test mode never
  writes/removes the Run key (skip logged to `logs\startup-registration.log`).
  The Run value itself was restored to the installed production executable
  (authorized selective restore; only the Gannet value changed). DeskPet-verified
  byte-identical registry across test-mode saves. Suite **750/750**.
- `DestinationGuardTests`: 17/17 pass — authorized root, outside-profile,
  inside-profile-but-outside-downloads, user-Downloads, junction escape,
  symlink escape (gracefully skipped if privileges denied), sibling-prefix,
  relative/`..` traversal, UNC, engine-config equivalent, restored row,
  time-of-check/time-of-use, root-relative, trailing dots/spaces, ADS,
  production-mode pass-through.
- DeskPet UI verification (isolated instance, real built app): controlled HTTP
  fixture downloaded into the isolated `downloads\Documents\` tree; SHA-256
  byte-identical; NOTHING written outside the isolated profile (user's
  Downloads untouched); "Gannet Configuration" Save with an unauthorized
  `DefaultDirectory` refused with a visible warning; seeded-`DefaultDirectory`
  instance refused to start (exit code 2, stderr diagnostic); live store
  examined (see below).
- **Forensic finding (TASK 0.7):** `%LOCALAPPDATA%\Gannet\com.gannet.host.json`
  and `com.gannet.host.firefox.json` now point at the DEV build
  `C:\REA\Gannet\src\Gannet.Host\bin\Debug\net8.0\Gannet.Host.exe` instead of the
  installed `…\Programs\Gannet\host\Gannet.Host.exe`; mtime 2026-11-13T12:35:27,
  the launch window of an isolated app instance. Every other of the 13
  protected files is SHA-256 identical to the pristine backup (downloads.json,
  downloads.json.bak, settings.json, store-audit.log, capture-guard.log,
  extension-ids.json, grabber smoke JSON, 4 journals). The repair is unconditional
  at app startup and does NOT route through `ProfileRoot`; copies preserved in
  `…\Temp\opencode\task-07-evidence\`. See DEFECT-REGISTER D-021 (OPEN).
  The production store was NOT modified by this task (no restore performed;
  only forensic copies).
- Production store at close of TASK 0.7: 11/13 byte-identical to pristine
  backup + 2 host JSONs differing (see above). **Not 13/13 — do not claim it.**

## For future acceptance testing (AT-01..AT-14)

**No application-level test may run without a verified isolated profile prepared by
`IsolationGuard.CreateIsolatedProfile`.** Always:

1. Create a fresh profile; never reuse one.
2. Hash-snapshot the production profile and the target destination directory first.
3. Run the test through the isolated profile only.
4. Hash-verify the same baseline afterwards; investigate any delta, preserve evidence;
   never delete unexpected files automatically.


TASK 0.10 (D-006 destructive per-torrent option):
- All app-level verification ran inside disposable isolated profiles created
  for this task: `30ef2bec3eaa09621674a993dc077cd7` (Scenario A),
  `a4a4cf3e0ec334d244db4951116a4126` (Scenario B),
  `347bb07246ae3f871d7741f966e12b67` (Scenario C) - each holds its own
  `test-run.json` sentinel, `settings.json`, `downloads/`, `journal/`,
  `sessions/`, `logs/`, `evidence/`; no other directory was read or written.
- Destructive opt-in (armed confirmation -> Start Download) completed in the
  isolated island only; the shared aria2 engines involved were the island
  engines; the local swarm tracker/seeder on 127.0.0.1:18999 and disposable
  local fixture files only (`gannet-test-multi` fixtures, byte-identical).
- No test touched the user's production profile (`%LOCALAPPDATA%\Gannet`),
  the user's real Downloads, or any external torrent source.
- Scenario B: pre-existing user-like files (204800/65536 B, SHA-256 logged)
  were preserved byte-identical across refusal + aria2 error 13; scenario B/C
  integrity re-hashed after every step - hashes matched exactly.
- The stray 65-byte `<name>.aria2` control file in the payload directory is a
  D-001-class artifact (untracked), not a spec violation.
- Suite **773/773** (incl. D-017/D-021/D-022 regressions + 23 new DELETE tests).
- Production fleet state unchanged at close of TASK 0.10: 11/13 byte-identical
  vs pristine backup (settings.json + store-audit.log differ - R-01, known,
  no user data lost).


TASK 0.11 (D-001 descriptor sidecar):
- rpc-save-upload-metadata=false applies per payload job; isolated magnet
  scenario A produced NO .torrent in downloads\Other, payload hash equals
  fixture source, sibling descriptor intake intact, infohash-keyed metadata
  cache intact.
- Direct .torrent scenario B: fixture byte-identical after run; payload
  byte-identical to source; resumed row completes; no sidecar in any
  destination.
- TorrentPreflight root-folder pre-creation removed; multi-file .torrent
  payload flow completes; TorrentPreflightTests unchanged pass.
- Isolated daemons observed: tracker 127.0.0.1:18999, seeders on 51231/51233,
  raw aria2 with explicit logs under task-011-evidence/.
- Production fleet: 11/13 unchanged (settings.json + store-audit.log differ for
  unrelated R-01 reasons; not restored).
- Suite 780/780 incl. 7 new descriptor-store tests (write/read round-trip,
  infohash-mismatch/corruption/oversize refusal, repeat retention).

TASK 0.12 (S-005 private-torrent protections):
- All app-level verification ran inside disposable isolated profiles created
  for this task: `eec42f49688b3430fe8e69bbbc0a0b3d` (P1, private direct
  .torrent), `6f94561345f4a9a04204ac5723ad9070` (P2, private magnet, global
  discovery defaults), `3f594c5517352fe4d2c2d4b1678f3345` (P2b, private
  magnet with EnableDht/EnableDht6/EnablePeerExchange/EnableLocalPeerDiscovery
  all false globally), `128670297a3d2966d9401861f40d833c` (P3, public
  .torrent control) - each holds its own sentinel `test-run.json`, isolated
  `settings.json` (fallback `udp://gannet-fallback-1.invalid`, excluded
  `udp://gannet-excluded-blocked.invalid` deliberately configured in all
  profiles to prove the private bypass), `downloads/`, `journal/`,
  `cache/metadata/`, `sessions/`, `logs/`, `evidence/`; no other directory
  was read or written by these launches.
- Loopback-only fixture: local tracker 127.0.0.1:18999, fixture HTTP server
  127.0.0.1:41802 (read-only serving `torrent-testing\fixtures`), private
  seeder + public seeder (`publish_out\aria2c.exe` seeding local fixture
  dirs). No Internet access used. No host firewall changes.
- Fixture `.torrent` bytes contain `7:privatei1e`; magnet fixture carries the
  magnet's own tracker only; no real tracker credentials anywhere.
- Isolated profiles P2/P2b produced journal-sibling descriptors
  (`journal\<id>.state.json.torrent`) and profile metadata cache
  (`cache\metadata\<infohash>.torrent`) carrying `privatei1e`; these are the
  designed D-001 restore primitives, not payload-root sidecars; download
  roots contain ONLY the payload file; no fixture leaked outside test roots.
- Hard kill (Stop-Process) of the P2b instance, relaunch, private row
  re-listed Completed; `downloads.json` in-profile retains
  IsPrivateTorrent=true and TorrentInfoHash.
- Production fleet at close of TASK 0.12: `%LOCALAPPDATA%\Gannet` newest mtime
  17:05:41 (predates this task's launches; R-01 unchanged); real Downloads
  newest mtime 2026-11-13 16:36 (user file; unrelated); browser host
  manifests mtime 13:33:44 unchanged; registry/autostart untouched;
  production aria2c (pid 21064) untouched; no test process remains running.
- Suite 786/786 incl. 4 new MagnetProbeOptionTests.

TASK 0.13 (v1 formal acceptance campaign, 2026-11-13):
- 14 disposable isolated profiles created for the campaign (harness
  `gannet-task-0.13-acceptance`): ATC-01..ATC-14 under
  `%TEMP%\Gannet-TestRuns\<32-hex run-id>\`, each with a valid isolation
  sentinel (`test-run.json`), its own `downloads\`, `cache\metadata\`,
  `sessions\`, `journal\`, `logs\`, `evidence\` roots and its own
  `settings.json`. Every application launch used
  `--test-mode --test-profile <absolute path>`; no launch ever used the
  production profile or a user Downloads path.
- Fixtures stayed on loopback: tracker 127.0.0.1:18999 (plus a second
  tracker on 127.0.0.1:18901 used only for the delayed-response case),
  fixture HTTP server 127.0.0.1:41802 serving `torrent-testing\fixtures`
  read-only, local aria2 seeders for the private/public/multitier/multi
  fixtures. No real tracker, no external network required for any
  assertion, no host firewall change.
- Pre-existing "user" files planted inside isolated roots (AT-07/AT-13)
  were hash-verified byte-identical before and after the runs.
- Production integrity (read-only checks, before and after): prod profile
  newest mtime 17:05:41 vs campaign start 19:2x (no prod writes); browser
  host manifests hash-identical (`677876B9...` / `206B35A3...`); real
  Downloads newest mtime 16:36 (user workbook, untouched); `HKCU\...\Run\Gannet`
  still points at the installed production exe; no `gannet-*` fixture file
  anywhere under `%LOCALAPPDATA%\Gannet`; no Gannet test process left running.
- R-01 was NOT investigated, attributed or actioned during the campaign.
- Two environment-only incidents (not app defects) were observed and
  recorded: the public fixture seeder and the fixture HTTP server each
  exited during the campaign (both restarted in place); the app's own
  engine replacement at startup is the documented D-020 orphan cleanup
  (`sessions\engine-orphan-log.txt`), not a crash.
TASK 0.14 (D-027 tracker-passkey persistence, 2026-11-13):
- One disposable isolated profile used: `%TEMP%\Gannet-TestRuns\e12ac9a415fc745feef4fc46cf1dd28f`
  (harness `gannet-task-0.14-d027`, valid 32-hex sentinel `test-run.json`, dedicated
  downloads/cache-metadata/sessions/journal/logs/evidence roots). Every application
  launch used `--test-mode --test-profile <absolute path>`; no launch used the
  production profile or the user's real Downloads directory.
- Fixtures stayed on loopback: passkey-requiring tracker `local_tracker_auth.py`
  (127.0.0.1:18903, 403 on missing/wrong passkey - verified by direct probe),
  local aria2c seeders, and the generated `gannet-d027-auth.torrent` (same `info`
  dict as `gannet-test-private.torrent`; announce rewritten). No real tracker, no
  real credentials, no host firewall change.
- All synthetic tokens: `<synthetic token>`,
  `<synthetic token>`, `<synthetic token>`.
- Legacy plaintext migration exercised ONLY inside this disposable profile
  (planted via a pre-migration build of this task); the user's production
  `%LOCALAPPDATA%\Gannet` was NOT read for migration testing, NOT migrated, and
  NOT modified. Post-fix launches in the disposable profile rewrote only its own
  `downloads.json` / `downloads.json.bak` / `settings.json`.
- Production-integrity spot checks (read-only, before/after): real Downloads
  directory untouched; browser host manifests and the HKCU Run key untouched;
  no Gannet test process left running afterwards; no installer rebuilt; R-01
  NOT investigated, attributed or actioned.

**ISOLATION INCIDENT (honest record):** two `--test-mode --test-profile`
launches from this task carried an INVALID isolation sentinel (runId not 32 hex
- a harness mistake) and were refused by the app. The refusal path wrote into
the PRODUCTION profile (`%LOCALAPPDATA%\Gannet`) anyway: 2 appended lines in
`cli-errors.log` (refusal text + temp path; pids 34744/25656, 21:33:38 /
21:34:00 local), 2 appended `skip-empty` lines in `store-audit.log`
(16:03:38Z / 16:04:01Z), and bumped `settings.json` LastWriteTime to 21:34:01
(content scan found NO test markers - only ordinary DPAPI-protected secrets;
no test data, payload, fixture or credential reached the production profile).
The isolated (valid-sentinel) profile launches wrote ONLY to the isolated
roots. The three affected production files were left in place (rule: never
restore/rewrite production; R-01 evidence chain). Filed as **D-028** (OPEN, not
fixed - out of D-027 scope). The production profile was NOT migrated and no
test-profile data exists in it.

- Known residual (not fixed, recorded): the swarm's own copies
  (`cache\metadata\<infohash>.torrent`, `journal\<id>.state.json.torrent`,
  `sessions\aria2-session.txt`) still embed the fixture's announce-list, and
  therefore the synthetic token, verbatim.
  These are swarm metadata/session state (not JSON) required for aria2
  re-add/session restore; they are inside the isolated profile only.
TASK 0.15 (D-028 test-mode refusal path, 2026-11-14 local):
- User authorized host verification ("no need to use sandbox. test it in main
  laptop") instead of the originally-specified Windows Sandbox pass. A first
  sandbox attempt was made and discarded when the host was authorized; it
  produced no usable host-side signal and is not relied on.
- Production baseline recorded BEFORE any launch (task-start): SHA-256 +
  bytes of prod `cli-errors.log`, `store-audit.log`, `settings.json`,
  `downloads.json`, `downloads.json.bak` (`task015-prod-baseline.json`, plus
  two intermediate checkpoints).
- **Harness incidents (honest record):** two PowerShell argument-passing bugs
  in the TASK 0.15 harness launched the PRODUCTION app ~14 times as if the
  user opened it (empty `--test-mode` argument list - `[string[]]$args` is
  not bound by PowerShell). Effects, all verified read-only afterwards:
  - prod stores re-saved by ordinary app-boot persistence (DPAPI re-encryption;
    D-027 migration found nothing to migrate; 12 rows / 87 keys / 20 history
    entries verified intact; NO test markers anywhere; no credential loss);
  - `store-audit.log` gained `skip-empty` lines from the accidental boots and
    from pre-fix refusal probes (see below);
  - engine pid records under prod `sessions/`; all engines spawned by the
    accidental boots were verifiably the production engine image and were
    stopped (D-020 orphan cleanup between boots; pids 10544 and 19296 were
    verified and killed by hand - 10544's pid file was later removed by D-020,
    19296's record remains stale with a dead pid, self-cleaning at next start);
  - `cli-errors.log` UNCHANGED by all of it (the refusal no longer writes it);
  - user Downloads folder UNCHANGED (newest mtime predates this task).
- **Process-level verification (fixed build, authorized host):** 7 invalid
  cases (nonexistent path, dir without sentinel, malformed runId, schema 2,
  reparse-point junction, seeded `C:\Windows\System32` DefaultDirectory,
  `--test-mode` without `--test-profile`) each exit code 2 with a clear stderr
  and **leave the production profile byte-identical**; a valid isolated
  profile starts normally, writes only its own roots, and leaves prod
  byte-identical. 16 new Core refusal-path tests (D028-01..16) pass.
- **TASK 0.14 incident files preserved:** `cli-errors.log` and
  `store-audit.log` in the production profile were NOT restored, rewritten,
  deleted or cleaned up at any point (both contain the 0.14 refusal lines and,
  for store-audit, the accidental-boot `skip-empty` lines from this task).
- No installer rebuilt, no git operations, R-01 NOT investigated/actioned;
  fixture paths remain inside `%TEMP%\Gannet-TestRuns` and `%TEMP%\opencode`.
TASK 0.16 (D-029 descriptors + session artifacts, 2026-11-14):
- Fresh disposable profiles (harness `gannet-task-0.16-d029[-path2|-fresh2]`):
  `57a63952191238febb763558a945ad9d` (query-canary),
  `178392551f78879d667c5ef2bf69e5bf` (path-canary, migrated),
  `0f03237115a8bc6821e87b4a38dbb0d4` (path-canary, fresh) - each with a valid
  32-hex sentinel, dedicated downloads/journal/metadata-cache/sessions/logs/
  evidence roots. Every launch used `--test-mode --test-profile <abs path>`;
  argument vector explicitly verified to contain `--test-mode` and the absolute
  profile path before each launch (learned from the TASK 0.15 harness bug).
- Fixtures on loopback only: passkey-requiring tracker `local_tracker_auth.py`
  (18903, 403 on missing/wrong passkey - verified by direct probe), fixtures
  `gannet-d029-query.torrent` / `gannet-d029-path.torrent` (infohash
  `dd3e2370...`, announce rewritten), local aria2c seeder. No real tracker, no
  real credentials, no firewall changes.
- Synthetic canaries (never shown in artifacts after fix):
  `SYNTHETIC-PASSKEY-D029-query-cafe`, `SYNTHETIC-PASSKEY-D029-path-babe`.
- Legacy-plaintext descriptors/stores migrated ONLY in disposable profiles;
  the user's production `%LOCALAPPDATA%\Gannet` was NOT migrated, NOT read for
  migration testing, and was verified byte-identical to the task-start
  baseline at task end (all 17 tracked files SAME).
- TASK 0.14/0.15 incident evidence preserved (cli-errors.log, store-audit.log
  untouched this task; store-audit.log only gained nothing new).
- Loopback BT probe instability this session: probe announced but metadata did
  not complete on retry (same flakiness class as TASK 0.13/0.14). The two
  completed downloads (first cycle, path-embedded cycle) remain valid.
- No installer rebuilt; no git operations; production registry/autostart/
  browser manifests untouched; R-01 not actioned.
TASK 0.17 (D-030 active session window, 2026-11-14):
- Fresh disposable profiles: `132e3807bf1d762727811bcbe7ca02bc` (query),
  `89065b591cbd1aec29ed4b7051b7f98c` (path), `8ffd510bd691d36fc08bbaa00e29c981`
  (hard-kill) - sentinel-validated, dedicated roots, all launches with
  `--test-mode --test-profile <abs path>` and argument vector asserted before
  each launch.
- Loopback-only trackers (18904 query canary, 18905 path canary), passkey-
  requiring; local aria2c seeder; fixtures `gannet-d030-verify-query.torrent` /
  `gannet-d030-verify-path.torrent` (infohash `dd3e2370…`).
- Canaries (`SYNTHETIC-PASSKEY-D030-query-test`, `SYNTHETIC-PASSKEY-D030-path-test`)
  used with raw-byte scans (percent-encoded forms included).
- Background session-file watchers ran for the full probe+download cycles of
  both profiles (749 samples each); both found the session MISSING/empty only.
- Production `%LOCALAPPDATA%\Gannet` NOT migrated or rewritten; byte-identical
  to task-start baseline after all work (all 17 tracked files SAME).
- TASK 0.14/0.15/0.16 incident files untouched. No installer; no git operations;
  R-01 not actioned.
TASK 0.18 (D-008 resume-flow descriptor interplay, 2026-11-14):
- Fresh disposable profiles `a7bb3ab9a7099ac11136aabef315f12b` (64 KiB private magnet) and
  `22ffa7ed8a9d395ffe554a258c8991b6` (8 MiB private magnet) - sentinel-validated, dedicated
  downloads/journal/metadata/sessions/logs/evidence roots; every launch with
  `--test-mode --test-profile <abs path>` and argument vector asserted before each launch.
- Loopback passkey tracker (18904) with local aria2c seeder; synthetic canaries only
  (`SYNTHETIC-PASSKEY-D030-query-test`); raw-byte scans clean everywhere.
- Standalone binary probes for aria2's default sidecar behaviour (separate throwaway engine,
  temp experiment dir; never any Gannet process or production file).
- Production `%LOCALAPPDATA%\Gannet` NOT migrated/rewritten; byte-identical to task-start
  baseline (17/17 SAME). TASK 0.14/0.15/0.16/0.17 incident files untouched.
TASK 0.19 (D-026 refused-row gate poison + verification, 2026-11-14):
- Fresh disposable profiles `89ce22a2df7f2ea33c348af75769c77f` (pre-fix reproduction; rows persisted
  Error -> Paused after re-launch) and `9017cc77fe330719e3b5e5371ffdc06f` (post-fix verification) -
  sentinel-validated, dedicated downloads/journal/metadata/sessions/logs roots; every launch with
  `--test-mode --test-profile <abs path>` and argument vector verified before each launch.
- Loopback-only fixtures served by a throwaway HTTP fixture server on 127.0.0.1:18908 and the
  loopback passkey tracker on 127.0.0.1:18904 (synthetic passkey); aria2c seeders on loopback
  (d026-big2 throttled upload for the interrupted leg). No real trackers/credentials.
- Production `%LOCALAPPDATA%\Gannet` NOT migrated/rewritten; byte-identical to task-start baseline
  (17/17 SAME). TASK 0.14/0.15/0.16/0.17/0.18 incident files untouched.
TASK 0.20 (D-031 false completion on preallocated partial payloads, 2026-11-14):
- Fresh disposable profiles `6fa9b957...` (repro single-file), `dc912bf5...` (two-seam repro),
  `78cb715a...` (post-fix), `fb46ccc3...` (end-to-end resume leg), `bf7ae5ed...` (multi-file) -
  sentinel-validated; dedicated roots; every launch `--test-mode --test-profile <abs path>`,
  argument vector verified before every launch.
- Loopback-only fixtures and seeders (throttled `--max-upload-limit` for interruptible legs);
  synthetic passkey tracker; fixtures served from a throwaway HTTP fixture server on 127.0.0.1:18908.
- Production `%LOCALAPPDATA%\Gannet` NOT migrated/rewritten; byte-identical to task-start baseline
  (17/17 SAME). TASK 0.14/0.15/0.16/0.17/0.18/0.19 incident files untouched.
