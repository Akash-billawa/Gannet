# Torrent v1 — Implementation Pass 5: aria2 Engine Architecture Resolution

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass establishes the shared-engine foundation without pretending the entire
Torrent v1 lifecycle is complete.

## Updated baseline

- Branch: `master`
- HEAD: `b1aa8f5` (uncommitted tree preserved)
- Before this pass: 635/635 Core tests.
- After this pass: **640/640 Core tests** (new aria2 engine suite plus preserved baseline).
- Release build: **PASS**, 0 errors / 0 warnings.
- No commit created.
- No installer rebuilt.
- No payload downloaded.
- No user files were deleted.

## Architecture selected: Option B (shared long-lived aria2 engine)

Current app **before** this pass launches one `aria2c.exe` child process per job.
That model cannot honestly deliver:

- global apply scope,
- `changeGlobalOption`,
- shared DHT/peer queue,
- shared port/seed state,
- `.onBtDownloadComplete` vs `.onDownloadComplete`,
- restart/recovery to same jobs,
- single resumed torrent state,
- global live speed-limit updates.

Option B is therefore selected as the foundation for v1 completion.

## Implemented in this pass

New type: `src\Gannet.Core\Engine\Aria2Engine.cs`

It implements a controlled shared-engine client:

- starts one **owned** `aria2c.exe`,
- loopback-only RPC listener,
- forbidden remote RPC, `--rpc-listen-all=false`,
- random per-session RPC secret unless caller supplies one,
- authenticated `aria2.getVersion`,
- structured JSON-RPC calls only; no shell command construction,
- version/feature discovery,
- `aria2.addUri`,
- `aria2.addTorrent`,
- `aria2.tellStatus`,
- `aria2.getFiles`,
- `aria2.changeGlobalOption`,
- `aria2.changeOption`,
- `aria2.forceRemove`,
- `aria2.remove`,
- `aria2.forceShutdown` on dispose,
- drain of stdout/stderr so the child never blocks,
- no passkey/token leakage helper (`RedactForLog`) for callers using secrets.

## Verification against the actual bundled binary

Using `C:\REA\Gannet\publish_out\aria2c.exe`:

```text
aria2 version 1.37.0
SHA-256: BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2
Enabled features: Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS,
Message Digest, Metalink, XML-RPC, SFTP
```

Focused test run: `Aria2EngineTests` → **5/5 pass**.

Test results captured:
- `GetVersionAsync_ReturnsAria2Version` — captures version and `BitTorrent` feature.
- `RpcWithoutToken_UsesTokenAndFails` — rejects wrong RPC token.
- `AddUriAsync_QueryStatusAndForceRemove_ShouldOperateOnOwnedJob` — add a URI, round-trip GID/status/files and verify owner-only forceRemove.
- `GlobalOptionChange_IsAcceptedByEngine` — global option RPC accepted.
- `StopAsync_ShutsEngineDown` — owned child is shut down cleanly.

No payload bytes were requested; no video/magnet payload was downloaded.

## What this pass does not complete

Do not claim v1.1 or v2 work here. Still required for v1:

- Migrate torrent rows from child-process launcher to shared engine.
- Convert metadata probe and payload jobs to owned engine GIDs.
- Persist `DownloadId ↔ GID ↔ infohash ↔ select-file indices`.
- Per-job vs global option mapping with effective read-back.
- Live/new-torrent/restart-torrent scope badge reading actual engine state.
- Engine restart flow: pause → persist → stop → start → restore → resume.
- `.onBtDownloadComplete` / `.onDownloadComplete` split.
- Payload completion actions with seeding continuation.
- Duplicate actions complete across active/restored states.
- `bt-remove-unselected-file` per-torrent opt-in guard.
- Tracker-health UI and real `tellStatus`/`announceList` verification run.
- AT-01 through AT-14 against the packaged application.
- Packaged installer release verification.

## Safety caveats

The application is still **credit-limited** in the Torrent v1 sense: the engine
foundation exists but is not yet wired to prefer the shared engine for DownloadManager
rows. Torrent v1 must remain **IN PROGRESS**.

Do not delete existing process-per-job code yet. It is still the only path that
performs real torrent transfers today. It remains the fallback until migration can be
closed with packaged app verification.
