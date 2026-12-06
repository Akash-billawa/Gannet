# Torrent v1 — Implementation Pass 8: Persistence, Session & Recovery Foundation

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass adds the next persistence substrate and the session file owned by the shared engine. It intentionally does not claim restart recovery or lifecycle-event completion without an end-to-end run.

## Architecture assumption verified

Bundled `publish_out\aria2c.exe` was checked against `--help=#advanced`:

- `--save-session=FILE` and `--save-session-interval=SEC` are supported.
- `--input-file=FILE` can load a saved session.
- `aria2.saveSession` is supported through authenticated JSON-RPC.
- `aria2.forceShutdown` exists and is invoked by the shared engine on shutdown.
- `--rpc-listen-all=false` keeps the engine loopback-only.

## Implemented in this pass

### Persistent torrent row identity

`PersistedDownload` now carries an optional `Aria2Gid` field.

- Saves `Aria2Gid` when rows are persisted.
- Restores the last known GID into `DownloadRow.Aria2Gid`.
- Keeps storage additive; older rows without the field remain valid.

This provides a session-local recovery anchor. It does not prove the GID is usable after engine or process restarts.

### App-owned shared engine session

`SharedAria2Engine` now:

- creates `%LOCALAPPDATA%\Gannet\sessions\`,
- rejects using session directory if it is a reparse point,
- passes `--save-session=<path>` and `--save-session-interval=30` to aria2,
- calls `aria2.saveSession()` on application shutdown before disposing the engine,
- exposes `SessionDirectory` and `SessionFile` internally for diagnostics,
- keeps the same no-RPC-secret and loopback-only constraints as before.

The session file is outside the user’s Downloads directory.

### Security

- RPC secret is still random per app-owned engine process.
- RPC is still loopback-only.
- No tracker passkey or magnet secret was written to logs.
- No arbitrary remote RPC endpoint was exposed.

## Explicit non-completions

This pass does **not** claim:

- engine restart with same-job resume works,
- persisted rows resume the restored aria2 session,
- orphaned engine jobs are detected,
- missing engine jobs are detected,
- previously paused jobs stay paused through app restart,
- restart does not create duplicates,
- payload-complete vs seeding-complete lifecycle events are distinguished,
- AT-01 to AT-14 pass.

No session re-entry is wired to the download manager yet. Saved session files alone do not guarantee correct recovery or correct row mapping.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings.
- Core tests: **640/640 passing**.
- No payload was downloaded.
- No user files were modified or deleted.
- Deskpet was not used.
- Installer was not rebuilt.
- Changes were not committed.

## Honest status

| Requirement | Status |
|---|---|
| Torrent identity persisted | PARTIAL |
| Paused/completed rows survive reload | PARTIAL/not verified |
| `Aria2Gid` serialized and restored | PARTIAL |
| Session file created for shared engine | PARTIAL |
| Engine session save on shutdown | PARTIAL/unverified |
| Engine session restore on startup | FAIL |
| Controlled restart restores identical jobs | FAIL |
| GID reconciliation against engine | FAIL |
| Duplicate after restart | FAIL/NOT VERIFIED |
| Payload-complete vs seeding-complete events | FAIL |
| AT-01 to AT-14 | NOT RUN |
