# ADR — Torrent v1 §7 / OQ-01 / OQ-02

Decision date: 2026-11-12
Status: PROPOSED / REQUIRES OWNER APPROVAL FOR CONFORMANCE SEMANTICS

## Decision summary

Option A: retain **one aria2 child process per torrent job** for the v1 core, and do
not introduce a long-lived shared aria2 RPC engine in this pass.

This is the least disruptive option that preserves:
- existing command-line behavior,
- existing exit-code mapping,
- existing payload integrity completion behavior,
- explicit Start control,
- private-torrent tracker suppression,
- selected-file behavior.

It is not sufficient to satisfy the original long-lived-engine semantics exactly.

## Evidence from current implementation

`BitTorrentDownloader.RunAsync` creates a separate `Process` for each job. It does
not allocate a shared RPC port, does not persist a global `changeGlobalOption`
endpoint, and does not keep an `aria2` GID map in Gannet.

`DownloadManager` launches magnet and `.torrent` jobs separately. The metadata
probe also spawns a temporary aria2 process. Nothing starts one persistent
`aria2c` service when Gannet launches.

`ResolveAria2cPath` confirms process lifecycle through child process execution.

## Option A consequences

### Works now
- Per-torrent `select-file`, `index-out`, DHT/LPD/encryption flags are applied at
  job creation.
- Payload integrity verification is per job.
- Tracker suppression for private torrents is effective per job.
- A new setting takes effect for the next job.

### Does not honestly satisfy shared-engine claims
- No global queue in one process.
- Overall upload/download limits are per process, not across torrents.
- Live speed-limit changes cannot be sent to already-running independent
  processes through a persistent engine handle.
- Overall speed limit cannot be "global" across jobs unless each job is given
  matching explicit limits.
- `Max peers` changes are per job, not shared `changeOption` calls.
- Engine restart means restarting each relevant child process, not one engine.
- Same-job identity cannot be verified by GID; only target path and selected
  file set can be verified.

### Resume recovery
- Resume across restart already works by keeping the `.aria2` control file next to
  the intended target.
- An interrupted child process leaves the `.aria2` file intact and Gannet can run
  the same command again to resume.
- This is not GID resumption but is functionally supported today.

## Option B consequences

Requires:
- one persistent local aria2 `aria2c --enable-rpc` service,
- loopback-only binding,
- random secret per session,
- full RPC client implementation,
- session persistence and GID mapping,
- global limits and `changeGlobalOption`,
- runtime live settings,
- engine restart flow,
- migration/fallback semantics,
- conflict handling if the user still uses CLI-only paths,
- extensive tests to demonstrate no slow engine path fails silently.

Option B is a larger rewrite than v1. Introducing it now would be high-risk and
would violate the requirement to preserve working paths.

## Required v1 architecture statement

Until the owner explicitly accepts either:
- Option A with re-labeled scopes, **or**
- Option B implementation,

no apply-scope badge may claim "engine restart" or "Live" for settings that cannot
be applied without the shared engine.

The v1 UI must display actual behavior:
- global limits apply per job unless the engine is later shared;
- DHT/port settings apply to new aria2 engine starts;
- existing torrent processes keep their already-passed flags unless explicitly
  restarted;
- no settings change may claim to resume the same job without test evidence.

## Owner decision required

The following requirements are not honestly satisfiable with Option A as currently
implemented:

- Live global speed-limit changes across running jobs.
- One shared DHT/port configuration across all torrent jobs.
- Engine restart that resumes Gannet-managed jobs with a single RPC identity.

If Option B is chosen, it must be implemented as a separate engine lifecycle.
Until then, those v1 apply-scope claims remain **BLOCKED**, not PASS.
