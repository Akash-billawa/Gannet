# Torrent v1 — P0 Code-Check Audit

Evidence scope: repository at `C:\REA\Gannet` on 2026-11-12, plus the bundled
`aria2c.exe` binary actually installed/distributed by Gannet.

This audit follows `Gannet_Torrents_Upgraded_Spec_Complete.pdf` §4 and §6–12.
It is evidence, not a release pass. The v1 release remains **IN PROGRESS**.

## OQ-01 / P0 — aria2 process architecture

### Code actually inspected

- `src\Gannet.Core\Engine\BitTorrentDownloader.cs` `RunAsync` creates one
  `Process` per torrent invocation.
- `src\Gannet.Core\Engine\MagnetMetadataProbe.cs` creates another one-off
  `aria2c.exe` for the metadata-only probe.
- `src\Gannet.Shell\DownloadManager.cs` `RunMagnetRowAsync` and
  `RunTorrentRowAsync` call `BitTorrentDownloader.RunAsync` per row.
- `ResolveAria2cPath()` resolves the process-local bundled binary first,
  falling back to the installed app path and the development copy.
- No RPC/control socket is created by Gannet. There is no shared `aria2`
  process, no persistent GID map, no `aria2.removeDownloadResult` call.

### Bundled binary check

- Published: `C:\REA\Gannet\publish_out\aria2c.exe`
  - SHA-256: `BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2`
- Installed: `%LocalAppData%\Programs\Gannet\app\aria2c.exe`
  - SHA-256: same
- Version: `aria2 version 1.37.0`
- Enabled features: `Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS,
  Message Digest, Metalink, XML-RPC, SFTP`

### Decision

Gannet is **one aria2 process per job**, not one long-lived engine. Therefore:

- "Live" settings cannot be applied to running torrents without changing
  running aria2 jobs; the implementation is not evidence-capable of applying
  some changes invisibly.
- "Engine restart" cannot mean "restart the one shared engine" because there
  is no shared engine.
- Each aria2 process owns its own queue, DHT listener, tracker state, speed
  settings and `bt-max-*` values.
- Adapter binding cannot be shared safely by every torrent without a shared
  engine or equivalent per-process binding.

### Implementation direction

For v1, Gannet serializes options per job. That permits correct per-torrent
behavior but not global hot-reload of a shared engine. All apply-scope tests
must verify per-process behavior rather than a common RPC engine.

### Required v1 change

Do not claim a global long-lived aria2 engine exists. The settings page and
release gates must report the actual one-process-per-job architecture. Any
feature that truly requires a shared engine stays **IN PROGRESS / blocked**
until an EngineClient is integrated.

---

## OQ-02 / P0 — engine communication and secrets

### Observed

- Child-process transport only.
- No RPC endpoint is opened by Gannet.
- No loopback/random secret is used because no RPC socket exists.
- aria2 output is parsed from stdout/stderr text by `TryParseProgressLine`.
- aria2 child process is killed on cancellation by `MagnetMetadataProbe`.
- `BitTorrentDownloader.RunAsync` relies on process exit code, file presence,
  selected size and bencode-shape checks.
- No secrets are passed on the aria2 command line except URLs and file names;
  saved magnets may contain tracker passkeys, but they are never logged by the
  parser.
- Existing settings/log paths already require redaction for
  passkeys/tokens; however, the current torrent process arguments do not have
  a redaction boundary.

### Decision

Transport is **child-process**, not RPC.

### Required v1 change

1. No loopback RPC is introduced in this v1 milestone.
2. If/when RPC is added, it must be loopback-only with a random per-session
   secret, or a separate process manager must be introduced.
3. Add a redaction boundary for option maps/logs before v1 ships.
4. Do not add an unauthenticated RPC endpoint.

---

## OQ-03 / P0 — exact bundled aria2 binary

### Observed

Both copies tested:

```text
aria2 version 1.37.0
SHA-256: BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2
Enabled features: Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS,
Message Digest, Metalink, XML-RPC, SFTP
```

`aria2c --help=#bt` output is available from shipped binary and used for
option discovery. No separate developer/system aria2 version is used for these
checks.

### Decision

The capability report for v1 must be captured against this exact binary. The
spec's `aria2.getVersion`/RPC-based capability check cannot be implemented on a
child-process-only transport without adding RPC. For v1 the capability report
will be `--version` + `--help=#bt` transport-based evidence.

### Required v1 change

1. Packaged-build capability probe will enumerate the help tags relevant to
   torrent options and verify arguments are accepted.
2. No feature is assumed solely from upstream 1.37.0 source.
3. `--help=#bt` is the v1 capability evidence; if packaged runs cannot execute
   `--help`, the v1 status stays blocked on capability verification instead of
   silently passing.

---

## OQ-04 / P0 — persistence and recovery

### Observed

- Gannet stores rows in a local persisted store (`DownloadRow.TorrentIsPrivate`,
  `TorrentPayloadIndex`, `TorrentFileSelection`, `TorrentSelectedFiles`, plus
  normal rows for the rest of the app).
- No stable `infohash` column existed before this audit; magnet infohash is
  parsed for display/selection but not persisted as the duplicate-detection
  identity.
- aria2 GIDs are not persisted.
- `.torrent` row identity is URL-based.
- Resume uses filesystem `.aria2` bitmaps next to intended payload files.
- Pause/resume does not talk to a running aria2 through an API; rows persist
  enough to restart the next run.

### Decision

Filesystem `.aria2` files, plus Gannet row paths, are the session recovery
mechanism. There is no GID mapping.

### Required v1 change

1. Add a normalized `TorrentInfoHash` to `DownloadRow` and `PersistedDownload`.
2. Duplicate detection must test queued/active/paused/completed/failed rows by
   normalized infohash.
3. `TorrentIsPrivate`, `TorrentSelectedFiles` paths and exact sizes are the
   verified identity once metadata is known.
4. The v1 acceptance duplicate test must include restarted Gannet behavior by
   persisting this identity.

---

## OQ-05 / P0 — actual default option map

### Observed before changes

The pre-existing builder in `BitTorrentDownloader.BuildArguments` produced,
with settings omitted:

```text
--dir=<dir>
--select-file=N
--index-out=N=<name>        (single selection only)
--follow-torrent=mem        (.torrent URLs only)
--file-allocation=none
--auto-file-renaming=false
--allow-overwrite=<true|false>
--check-integrity=true
--seed-time=0
--max-tries=5
--summary-interval=1
--console-log-level=warn
<URL>
```

It did **not** emit:

```text
dht-listen-port
listen-port
enable-dht
enable-dht6
enable-peer-exchange
bt-enable-lpd
bt-max-peers
bt-request-peer-speed-limit
bt-tracker-connect-timeout
max-overall-*
max-upload-limit
max-download-limit
bt-require-crypto
bt-min-crypto-level
seed-ratio
bt-detach-seed-only
auto-save-interval
disk-cache
bt-max-open-files
bt-tracker-timeout
```

New typed builder output (unit test baseline) adds:

```text
auto-save-interval=60
bt-detach-seed-only=true
bt-enable-lpd=false
bt-max-open-files=100
bt-max-peers=55
bt-min-crypto-level=plain
bt-request-peer-speed-limit=50K
bt-require-crypto=false
bt-save-metadata=true
bt-tracker-connect-timeout=60
bt-tracker-timeout=60
disk-cache=16
dht-listen-port=6881-6999
enable-dht=true
enable-dht6=false
enable-peer-exchange=true
file-allocation=none
follow-torrent=mem
listen-port=6881-6999
max-download-limit=0
max-overall-download-limit=0
max-overall-upload-limit=0
max-upload-limit=0
seed-time=0
```

### Decision

Old default was completely untyped and not pinned. The golden baseline is the
new TorrentSettings default map above, captured by
`TorrentGoldenOptionMapTests.Golden_DefaultProfile_MatchesCapturedBaseline`.

### Required v1 change

The packaged Gannet v1 behavioral default is that exact map, except for the
three temporary compatibility settings:

- `follow-torrent` only for non-magnet `.torrent` URLs.
- `select-file` / `index-out` only when a selection exists.
- `allow-overwrite=true` only for an explicitly confirmed replacement.

---

## OQ-06 / P0 — torrent parsing and private flag

### Bencode parser status

- File: `src\Gannet.Core\Engine\TorrentPreview.cs`
- Parser exists and is bounds-checked.
- 4 MiB preview cap enforced.
- Duplicate keys, invalid paths, traversal and malformed integer handling
  tested.
- `info.private=1` is now parsed into `TorrentPreviewResult.Private`.
- `info.name`, files, sizes and piece metadata are parsed.
- Path join must avoid `Path.Combine` on untrusted components; implementation
  currently never joins paths on parse success, which is safe but narrow.

### Infohash calculation status

- Magnet `urn:btih` infohash is parsed into `MagnetLinkInfo.InfoHash`.
- `DownloadResolver` / `MagnetLink` expose normalized infohash for magnets.
- `.torrent` files do **not** currently produce a canonical infohash inside
  `TorrentPreviewResult`.
- Paths are not canonicalized with a full dict iteration; the parser does not
   currently emit the raw `info` dictionary bytes needed for the standard SHA-1
   bencode hash.

### Decision

Private flag reading is valid. Magnet infohash identity is available.
`.torrent` infohash identity is **not implemented**.

### Required v1 change

1. Compute the canonical SHA-1 bencode hash for the `info` dictionary exactly.
2. Surface it as `TorrentPreviewResult.InfoHashHex`.
3. Persist it on the row.
4. Use it for duplicate detection and private-magnet confirmation.

---

## OQ-07 / P0 — lifecycle events

### Observed

- Child-process exit is the only engine completion event.
- `BitTorrentDownloader.RunAsync` does not see `.onBtDownloadComplete` vs
  `.onDownloadComplete`.
- aria2 output lines are parsed for progress only.
- `.torrent` completed payload triggers normal row completion; no separate
  payload/seed-completion split exists.

### Decision

The current architecture cannot distinguish payload-complete from
seeding-complete for a live seeding job.

### Required v1 change

1. Implement payload-complete vs seed-finish in one of two safe ways:
   - Run with `seed-time=0`/non-seeding defaults so there is no seed stage.
   - Or integrate a shared RPC/task-status client.
2. Until then, no seeding row is eligible for seeding completion; v1 release
   requires this evidence against the packaged binary.

---

## OQ-08 / P1 — precise application scopes

### Live options actually supported by aria2

From aria2 manual: `max-upload-limit`, `max-download-limit`,
`bt-max-peers`, `bt-request-peer-speed-limit`, and global rate limits can be
changed live through `changeOption` / `changeGlobalOption`.

From current implementation:

- Gannet launches child processes per job, so there is no live API.
- Gannet has no place to call `changeOption`.
- Every "Live" label in the current settings page is architectural debt:
  applied only to future process starts.

### New torrents

Correct as written: options are read when the child process is launched.

### Engine restart

Correct per current architecture: not applicable globally. Restart is only the
next child process.

### Gannet-only settings

Settings such as default payload mode, file-selection defaults and
auto-start apply correctly in Gannet because they are consumed before adding a
row.

### Decision

For v1, apply-scope labels must say:

- Most torrent-engine options apply on the next start, not retroactively.
- Overall and per-torrent speed limits are process-bound, not global-hot.
- The engine-restart flow that the specification requires is not implemented
  in this architecture and must be added or the v1 gate remains blocked.

---

## OQ-10 / P0 — Windows filesystem APIs

### Observed

- `DownloadManager.MakeTargetPathNamed` / `UniquifyTargetForFreshRun`
  previously relied on `File.Exists` only; after this work it also treats
  `Directory.Exists` as occupied for filenames with no extension.
- `Path.GetPathRoot` and `DriveInfo` are available through .NET.
- Reserved names are not currently validated for torrent file paths or target
  roots.
- 259-character threshold is documented by the spec as a warning, not a block.
- Free space is not checked before payload creation.
- Volume type is not checked.
- FAT32 4 GiB file limit is not checked.
- No safe-join helper exists for arbitrary torrent paths.

### Decision

Filesystem preflight is **not implemented**.

### Required v1 change

Implement Check 3, Check 4, Check 5 and Check 7 before any payload starts.

---

## OQ-11 / P0 — destructive selected-file behavior

### Observed

- `bt-remove-unselected-file` exists in aria2 and deletes unselected paths;
  request behavior is not yet wired into Gannet at all.
- Gannet is currently using `--select-file=N` and one-file `--index-out=`.
- Multi-file payloads leave directories to aria2 default layout; selected-file
  verification exists but does not remove unselected artefacts.
- No confirmation dialog exists for deleting unselected files.
- No per-torrent override for this setting exists.
- No evidence shows aria2 would preserve `--index-out` names of neighbouring
  files; the spec's piece-boundary caveat must be respected by keeping any
  deletion disabled.

### Decision

Do not expose `bt-remove-unselected-file` until the following are implemented:

1. Per-torrent toggle in row properties.
2. Explicit confirmation with file count and size.
3. Refusal when any unselected target path exists.
4. Bounds only inside the Gannet-selected torrent target folder.
5. Packaged-build test on a disposable directory.

### Required v1 change

AT-13 remains **failing by design** until those gates are satisfied in the
packaged app.
