# TASK 0.20 — D-031 Evidence — 2026-11-14

Scope: D-031 — startup (and every non-engine-signal) payload verification must not lie about
payload completion; aria2 preallocates payload files to full declared size before pieces arrive,
so a size-based check cannot distinguish a partial from a finished payload.

Executor: OpenCode. Loopback only; synthetic fixtures.

## Fixtures

- `gannet-d026-big2.torrent` — single-file private, infohash `43d37fab…`, 16 MiB payload,
  payload SHA-256 `689fa60dddd…` (`689FA60D9318B009029A9E75673EA163C9D51F6D411E6AA96F45E9FBC8C1A37D`).
  Loopback passkey tracker 18904; throttled aria2c seeder (`--max-upload-limit=256K/1M`).
  Used in profile `bf7ae5ed…`, `dc912bf5…`, `78cb715a…`, `fb46ccc3…`.
- `gannet-d031-multi2.torrent` — two-file private, info dict name `gannet-d031-multi2`,
  files `gannet-payload-multi2-1.bin` / `gannet-payload-multi2-2.bin` (8 MiB each),
  infohash `fb8a202c…`; throttled seeder. Used for the multi-file leg.
- `gannet-d030-verify-query.torrent` (control payload).

## Evidence chain (what each leg showed)

| Leg | Profile | Result |
|---|---|---|
| Pre-fix single-file repro | `6fa9b957…` | partial payload (prealloc full size) at 15.6% interrupted; relaunch → recovery re-marked row **Completed** (Download Complete dialog replayed); payload SHA-256 `D5C4F4A6…` ≠ fixture |
| Post-fix single-file repro | `78cb715a…` | row interrupted at 76.5%, close → relaunch → row **stays Paused** with aria2 control file present; **no** completion dialog; `PayloadCompleteAtUtc=None`, `SeedingActive=False` |
| Poll-promotion at 67% pre-fix | `dc912bf5…` | row stamped at ~67% via `TryApplyTorrentSeedingFromPoll` (`seeder==true` + size pass) — the same verify hole, a second seam |
| Poll-promotion post-fix | `78cb715a…`, `fb46ccc3…` | promotion refused while row's aria2 artefact exists; no stamp on the partial |
| Resume post-fix | `fb46ccc3…` | Resume re-added the row (gid `a253e72`), engine re-verified pieces, payload reached 16 MiB; row → **Completed** with stamp; payload SHA-256 == fixture `689FA60D…` |
| Multi-file fixture | `bf7ae5ed…` | control artefact at `<dir>/<root>.aria2`; files preallocated lazily (0 bytes initially); single-file selection of one file observes the per-file size — no false complete today |
| Root-marker unit tests | `TorrentControlMarkersTests` | 4 facts pinning single-file and multi-file artefact conventions; suite **840/840** |

## Implemented guard

`Gannet.Core.Engine.TorrentControlMarkers.HasControlFile(targetPath, torrentRootFolder)`:

- single-file or flat out: `targetPath + ".aria2"`;
- multi-file out: `<dir>/<TorrentRootFolder>.aria2` (row-relative probe).

Applied at every verify seam that can stamp completion without an engine-final confirmation:

1. `TorrentRecoveryService.ReconcileAsync` — reconcile-not-retained branch: verify forced false
   → row goes to the honest `missing` path (Paused, "job not retained"), never Completed.
2. `TorrentRecoveryService.ReconcileAsync` — engine-complete branch: verify forced false →
   `engine job is complete but the selected payload is missing or incomplete on disk`.
3. `TorrentRecoveryService.ReconcileAsync` — destructive-guard early verify (`armedAndCompletedVerified`).
4. `DownloadManager.TryApplyTorrentSeedingFromPoll` — poll-time seed promotion.
5. `TorrentEngineCoordinator.ReconcileAsync` — notification-driven verification.
6. Engine-announced `onDownloadComplete`/seeding poll final paths deliberately untouched
   (engine piece-level integrity is authoritative; forcing false there would break legitimate
   completions).

No bypass or disable of the startup-recovery gate. Genuine interrupted recovery (row resume re-add)
remains intact and was verified end-to-end.

## Measured artefacts

- Interrupted single-file private payload (prealloc 16777216 bytes, `.aria2` control 66 B).
- Relaunch (post-fix): row State=2 Paused, `PayloadCompleteAtUtc=None`, `SeedingActive=False`;
  payload SHA-256 `58E496F5…` ≠ fixture `689FA60D…` — NOT Completed, NOT stamped.
- After Resume: row State=3, stamp set `2026-11-14T01:07:54Z`, payload SHA-256 == fixture
  `689FA60D9318B009029A9E75673EA163C9D51F6D411E6AA96F45E9FBC8C1A37D`; `.aria2` removed by aria2.
- Suite 840/840; Release build 0/0. Production `%LOCALAPPDATA%\Gannet` byte-identical (17/17 SAME).
- Canaries clean (`SYNTHETIC-PASSKEY`, `query-test`, `path-test`) in every verification profile.
