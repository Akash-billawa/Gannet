# Torrent v1 — Implementation Pass 9: Engine Recovery Foundation

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 9 extends the owned shared engine with session restoration and input-file anchoring. It does not claim complete startup reconciliation or completion lifecycle handling.

## Verified bundled aria2 behavior

Bundled binary:
- `publish_out\aria2c.exe`
- `aria2 version 1.37.0`
- SHA-256: `BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2`
- Enabled features: `Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS, Message Digest, Metalink, XML-RPC, SFTP`

Confirmed against the binary output:
- `--save-session` writes error/unfinished downloads to a file that can be passed to `--input-file`.
- `--save-session-interval` writes the session periodically.
- `--input-file` loads a saved session.
- `aria2.saveSession` exists in authenticated JSON-RPC.

## Implemented in this pass

- `SharedAria2Engine.StartEngineAsync` now creates the session directory, validates it is not a reparse point, and passes:
  - `--save-session=<path>`
  - `--save-session-interval=30`
  - `--pause=true`
  - `--input-file=<path>` when the session file exists and is non-empty
- Restored jobs come back in the **paused** state rather than secretly running.
- Every startup reuse goes through one shared process.
- `Aria2Gid` is persisted and restored with rows.

## Practical startup semantics

If aria2 loads the saved session from Pass 8 onward, the restored jobs remain paused. A resume operation must therefore rejoin/reconcile the job rather than submit a duplicate payload. The current app does **not** yet have the required Unpause/Start payload path for restored rows, so the dependency remains.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **640/640 passing**
- No Deskpet use.
- No installer rebuilt.
- No commit created.
- No payload downloaded.
- No user files were deleted.

## Not implemented in this pass

- startup reconciliation query of restored jobs
- GID-to-row mapping rebuild
- orphan/missing/conflicting job detection
- resume restored magnet payload without duplicate
- explicit recovery-state UI
- payload-complete vs seeding-complete lifecycle events
- completion notification rules
- AT-01 through AT-14 acceptance matrix
- packaged application verification

## Honest criteria

- Session save and load mechanisms: **PARTIAL**
- Controlled engine restart: **FAIL/NOT VERIFIED**
- Paused jobs survive restart: **PARTIAL**
- GID reconciliation: **FAIL**
- Payload vs seeding completion: **FAIL**
- AT-01 to AT-14: **NOT RUN**
