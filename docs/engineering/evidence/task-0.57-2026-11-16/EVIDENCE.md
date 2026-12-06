# TASK 0.57 (Feature F16/C1, spec - "Separate Torrent Engine Process") - evidence (2026-11-16)

Release stays **NOT GO**. All verification ran inside disposable `--test-mode --test-profile` profiles against loopback fixtures only. No production profile launched or written. Protected orphans 21064 / 28728 / 23384 never touched (re-verified ALIVE). No Git operations. `dist\SetupGannet.exe` untouched (358,108,663 B, mtime 2026-11-12 16:52:54). Suite **1115/1115** (+5 task-0.57 pins); build **0 warnings / 0 errors** incl. Installer. Production `%LOCALAPPDATA%\Gannet` **13/17 byte-identical** vs `task023-prod-baseline.json`; zero 0.57 markers; installer untouched.

## What shipped (Group C / v2 kickoff)

- **Core (new):** `Aria2EngineRole.cs` - `public enum Aria2EngineRole { Torrent = 0, Http = 1, MetadataProbe = 2 }`.
- **Core (new):** `HttpEngineStartupOptions.cs` - `SessionFileName(role)` / `SessionFilePath(root, role)` / `Build(sessionFilePath, interfaceOverride?)` returning the HTTP slot's role-defining args: `--enable-dht=false --enable-dht6=false --bt-enable-lpd=false --enable-peer-exchange=false --pause=true --save-session=<forward-slash>`. No RPC flags (launcher owns them); no BitTorrent surface (verified by unit pins incl. absence of `dht.dat`, `listen-port=`, `rpc-*`).
- **Core (changed):** `Aria2Engine.cs` - `Aria2EngineOptions.Role` (default `Torrent`) + `Aria2Engine.Role`.
- **Shell (rewritten):** `SharedAria2Engine.cs` dual-slot manager - independent slot state, lazy per-slot spawn, per-slot pid records (`_pidRecordTorrent`/`_pidRecordHttp`), Torrent-only `ActiveEngineSettingsSnapshot` + `engine-session.lock` sentinel, lazy session file migration (`aria2-session.txt` -> `torrent-engine.session`), dual-slot `Shutdown()` (save + sanitize + dispose both children + drop both records + delete sentinel), `EnsureHttpEngineStartedAsync(ct)`, `RestartTorrentEngineAsync(reason)`, `RestartHttpEngineAsync(reason)`, deterministic role-tagged audits.
- **Shell (in-task fix):** `EngineOrphanCleanup.cs` - `Cleanup(..., IReadOnlyCollection<int>? protectedPids = null)`; each slot passes the other's live pid so a co-instance's record is never reaped (caught live killing this instance's own freshly spawned HTTP engine).
- **Shell (live-options scope):** all `changeGlobalOption`/`changeOption` pushes (`TorrentLiveOptions`, Speed-schedule, per-torrent overrides) bind via `TryGet()` (default Torrent) - the HTTP slot can never receive torrent live settings.
- **Unit pins (5):** `Aria2EngineRoleAndHttpArgsTests.cs` (ordinals; HTTP flag contract; session lanes disjoint; forward-slash session path verbatim; interface override). Suite **1115/1115**.

## Live verification (disposable profiles `51739de624a04bbb96a5c6cb24389ef6` + `a15c0ff35153465c868d8ca70398fc7c`, --test-mode; loopback HTTP 41802 / tracker 18999 / seeder 6977)

- **TEST A (dual-engine isolation) PASS.** HTTP slot spawned first via the test-mode-only env hook (`Gannet_TEST_HTTP_ENGINE_ON_START=1`): flags `--enable-dht=false --enable-dht6=false --bt-enable-lpd=false --enable-peer-exchange=false --pause=true --save-session=.../http-engine.session`, own loopback port (56339 -> 30140 -> 53515), own random 32-hex secret, no `--listen-port`/`--dht-listen-port`, no dht.dat. Torrent slot spawned lazily on first job add: `--enable-dht=true --listen-port=6881-6999 --dht-listen-port=6881-6999 --dht-file-path=<profile>\dht.dat --bt-detach-seed-only=true --disk-cache=16M`, `torrent-engine.session` (0 B restored placeholder; payload fetched byte-identical, SHA-256 `e0749ac908cdeb9a6cfb870df47981342a518b2aadd82042584e0156190211f7`). Both lanes answer `aria2.getVersion` with their own secrets (HTTP 200 x2, version 1.37.0).
- **TEST B (v2 gate - engines restart independently) PASS both directions:**
  - **Torrent leg** (`Gannet_TEST_ENGINE_RESTART_ON_START=torrent`): `engine-restart: role=torrent reason=test-hook oldPid=37292 newPid=13512 httpPid=19408 httpUntouched=true` - torrent lane respawned; HTTP lane pid UNCHANGED and RPC-live afterwards.
  - **Http leg** (`Gannet_TEST_ENGINE_RESTART_ON_START=http`): `engine-restart: role=http reason=test-hook oldPid=27424 newPid=24676 torrentPid=2324 torrentUntouched=true` - HTTP lane respawned; torrent lane pid UNCHANGED and RPC-live (same process as before the restart).
- **Clean shutdown PASS:** closing the app saved + sanitized + stopped BOTH children; both pid records dropped; both session files written; `engine-session.lock` gone; no stray test engines; protected orphans untouched.
- **TEST C PASS:** fixtures stopped; ports 41802/18999/6977 clean; no stray test engines; production 13/17 byte-identical (4 known rollover files); zero 0.57 markers (incl. `engine-test-hook`); production `sessions/` still carries only the pre-existing legacy `aria2-session.txt` + prior-era pid record (never launched/migrated); suite 1115/1115; build 0/0 incl. Installer.

## Artifacts (this directory)
- `f16-dual-engine-processes.txt` - live command lines of both slots with secrets masked (`<32-hex-REDACTED>`); torrent slot: dht/lpd/6999/dht.dat present as designed; HTTP slot: carved flags only.
- `f16-rpc-probes.txt` - `aria2.getVersion` results for both slots (role/pid/port/HTTP 200, version 1.37.0, same feature set).
- `f16-restart-audit.txt` - audit-log excerpts proving both restart legs (`role=torrent ... httpUntouched=true`, `role=http ... torrentUntouched=true`) and the test-hook firings.

## Environment incidents & honest notes

1. **Pre-existing startup-recovery double-spawn race** leaked an untracked torrent engine (pid 29012) during the run (engine spawned by startup recovery and concurrently by the F1 restart flow). It was killed by the operator during the task. NOT caused or made worse by F16; predates this feature; flagged for a follow-up fix outside F16 scope.
2. **`EngineOrphanCleanup` false-orphan kill** (found live): on first job, the Torrent slot's cleanup pass reaped this instance's own freshly spawned HTTP slot pid record/process. Fixed in-task via `protectedPids`; re-verified across the subsequent runs (every later startup logged `skipped own managed engine pid=<own pid>`).
3. **The HTTP lane has no non-torrent job consumers wired yet** (spec slot contract only; it spawns lazily via `EnsureHttpEngineStartedAsync()` / test hook, is restart-capable and isolated; e2e wiring arrives with later Group C features). Plain HTTP downloads still use HttpClient; media uses yt-dlp; torrent jobs bind the Torrent slot.
4. **TEST-MODE-ONLY env hooks** (`Gannet_TEST_HTTP_ENGINE_ON_START`, `Gannet_TEST_ENGINE_RESTART_ON_START`) used solely for the live independence legs - inert without `ProfileRoot.TestModeEnabled`.
5. **Torrent slot keeps lazy spawn-on-first-job** (pre-existing behavior); eager spawn only happens via the test hook.
6. **AT-15 PASS/VERIFIED stands** (F16 is outside its eight features); AT-13 unchanged; AT-11 unchanged; release stays **NOT GO** (AT-01 awaits owner authorization). Zero open P0/P1/P2 defects.
