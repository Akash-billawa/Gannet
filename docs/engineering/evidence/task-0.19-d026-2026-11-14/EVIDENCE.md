# TASK 0.19 — D-026 Evidence — 2026-11-14

Scope: D-026 — preflight-refused torrent rows must not be restored as Paused or enter the
incomplete startup-recovery gate; the recovery classification must distinguish never-submitted
terminal rows from genuinely interrupted payloads.
Executor: OpenCode. Loopback only; synthetic fixtures; disposable isolated profiles.

## Profiles

| Profile | Purpose |
|---|---|
| `89ce22a2df7f2ea33c348af75769c77f` | Reproduction (pre-fix build), 3 refusal fixtures |
| `9017cc77fe330719e3b5e5371ffdc06f` | Verification (post-fix build), refused + valid + interrupted |

Production `%LOCALAPPDATA%\Gannet` verified byte-identical to baseline (17/17 SAME, `check018.py`).
Canaries (`query-test`, `path-test`, `SYNTHETIC-PASSKEY`) scanned across both profiles: NONE.

## Fixtures

- `gannet-d026-con.torrent` — single-file, info dict name `CON` (reserved Windows name).
- `gannet-d026-illegal.torrent` — single-file, info dict name `gannet-d026:illegal?.bin`.
- `gannet-d026-traversal.torrent` — info dict with a path component `..` (traversal).
- `gannet-d030-verify-query.torrent` (infohash `dd3e2370…`, payload SHA-256 `AA3019A6…`).
- `gannet-d008-big.torrent` (infohash `c6cfe348…`, 8 MiB, sha256 `98eeeccc…`).
- `gannet-d026-big.torrent` (infohash `ecdd6041…`, 8 MiB).
- `gannet-d026-big2.torrent` (infohash `43d37fab…`, 16 MiB, sha256 `689fa60d…`).
- `gannet-d026-aux.torrent` (infohash `cfd46c62…`, 64 KiB, sha256 `103dcd7a…`).
- HTTP delivery of fixtures on 127.0.0.1:18908 (python `http.server`); loopback passkey tracker 18904 (and 18999 unencrypted prior tracker).

## Reproduction (pre-fix build, profile 89ce22a2…)

1. Submit the three refusal fixtures → three rows persist, all **State=5 (Error)** with original
   diagnostics:
   - CON: `The selected path component 'CON' uses a reserved Windows name.`
   - illegal: `destination cannot be canonicalized (ArgumentException)`
   - traversal: `Could not read the torrent descriptor to verify the payload: torrent file path contains a traversal component`
2. Graceful close. Rows unchanged on disk (Error).
3. Relaunch #1 (pid 30544): rows remained Error (recovery ran, `missing.Add`/`SetTerminated(Paused)`
   execute in memory but are **not persisted** by `ReconcileAsync` itself; gate closed meanwhile).
   Attempt the valid query payload: **silently refused** — `AddDownloadAsync` →
   `WaitForTorrentRecoveryAsync` ×2 → `StatusLine.Text = "Torrent recovery is incomplete…"` →
   `return null`. Zero rows created. State in a later action persisted the flip:
4. Relaunch #2 (pid 34032): downloads.json now shows the CON row as **State=2 (Paused)** with
   `Error=None` — the refusal diagnostic is wiped, exactly the reported AT-07 mechanism.
   Repeated valid-payload attempt: **silently refused again** (zero rows created).
5. Graceful close, relaunch #3: identical Paused outcome. Poison persists across restart cycles.

## The fix (src/Gannet.Shell/TorrentRecoveryService.cs)

New predicate, applied **before** any reconciliation bucket is computed:

```
static bool IsNeverSubmittedTerminal(DownloadRow row)
    => row.State is DownloadState.Error or DownloadState.Cancelled
       && string.IsNullOrWhiteSpace(row.Aria2Gid)
       && !File.Exists(row.TargetPath + ".aria2");
```

Both `rowsWithHash` and `missingNoHash` are computed from `candidatesAll = rows.Where(!IsNeverSubmittedTerminal)`.
Never-submitted terminal rows are therefore never counted as `missing engine job(s)` nor as
`row(s) with no infohash`; the recovery gate's formula (`missing.Count == 0 && conflicts.Count == 0
&& missingNoHash.Count == 0`) and genuinely interrupted payloads (gid persisted / `.aria2` present)
are untouched.

Nothing about the startup-recovery gate was bypassed or disabled.

## Verification (post-fix build, profile 9017cc77…)

- Refusal rows: all three persist as **State=5 (Error)** with their original diagnostics across
  three crash/restart cycles. The CON row **never** became Paused.
- Valid payload (private torrent via HTTP-fetchable descriptor): **downloads and completes** with
  the refusal rows present (pre-restart).
- Graceful close; relaunch; rows read back **Error/Completed exactly as persisted**; payload
  hashes match fixtures (`AA3019A6…`).
- New valid payload **after restart** (d008 big magnet): completes; State=3; hash `98eeeccc…`.
- Repeated restarts: no refused row re-entered the gate; completed rows stayed Completed.
- **Genuinely interrupted active payload:** partial private payload
  (`gannet-d026-big2`, 16 MiB, preallocated to full size by aria2, interrupted at 5–50%) was
  re-consumed at relaunch. See the discovering of a **separate defect (D-031)** below.
- Mixed rows (refused/completed/interrupted): no cross-contamination after the fix; refused rows
  never poisoned unrelated recovery.

## Discovered during verification — NEW defect, NOT fixed here (TASK 0.19 scope)

`VerifyPayloadSelection` (Core, `BitTorrentDownloader.cs`) verifies torrent payloads only by
**existence + byte length** (single-file: entire-file length; multi-file: per-file presence +
length). aria2 preallocates the payload file to its full declared size before all pieces arrive,
so an interrupted single-file payload falsely verifies as `Completed` at relaunch; the recovery
pass re-marks the row Completed and enqueues completion intents
(observed: stamp `2026-11-13T20:15:22Z`, payload SHA-256 `D5C4F4A6…` ≠ fixture `689fa60d…`,
stale 80 B `.aria2` left behind, completion dialog replayed though the content was never
received). Multi-file selection has the same class of check. Tracked as **D-031 (OPEN, TASK 0.19)**.

## Production isolation

- `%LOCALAPPDATA%\Gannet` all 17 tracked files byte-identical to task-start baseline (`check018.py`).
- Registry/autostart/browser manifests/Downloads untouched. No orphan aria2 killed (orphans are
  pids 21064/28728/23384, production-owned, observed only).
- Test apps launched with `--test-mode --test-profile <abs path>`; argument vector asserted before
  every launch; disposable profiles only.
- Suite: 836/836; Release build 0 errors / 0 warnings.
