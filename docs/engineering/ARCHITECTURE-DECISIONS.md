# Architecture Decisions (ADR log)

Newest last. Each entry: context · decision · consequences · evidence.

## ADR-001 — One shared application-owned aria2 engine (Option B)

**Context.** Spec OQ-01: one long-lived process vs one process per download.
Process-per-download makes every "Live" apply-scope row fictional and breaks global limits/DHT/queue.
**Decision.** Single shared `Aria2Engine` owned by the app (`SharedAria2Engine`), loopback JSON-RPC.
**Consequences.** Live/global scopes become real; one DHT node, one port pair, one queue;
engine restart = pause/save/restart/resume flow (not yet implemented).
**Evidence.** `docs/evidence/torrent-v1/engine-architecture-decision.md`, `code-check-audit.md`.

## ADR-002 — WebSocket JSON-RPC notifications, not command hooks

**Context.** `aria2.onBtDownloadComplete`/`onDownloadComplete` are JSON-RPC *notifications*
delivered over WebSocket; `--on-bt-download-complete` are *argv callbacks* with user-influenced args.
**Decision.** `Aria2EngineNotification` WebSocket listener on the same engine; loopback only;
the existing random per-session secret model preserved; no argv hooks.
**Consequences.** Notification channel itself carries no secret handshake (unauthenticated WS
connect is accepted by aria2) — security rests on loopback-only binding (ADR-004, S-003).
Reconnection/deduplication not yet implemented; single listener enforced by `TorrentEngineCoordinator`.
**Evidence.** pass-15.md; swarm run shows both events + timestamps (`torrent-testing/results/lifecycle-run-1.json`).

## ADR-003 — Magnet probes are bt-metadata-only jobs; payload is a separate job

**Context.** Spec: probe downloads metadata only; payload added later with `select-file`.
**Decision.** `MagnetMetadataProbe` starts `bt-metadata-only=true, bt-save-metadata=true`,
`dir`=Gannet cache; payload rows created only on explicit Start from cached bytes.
**Consequences.** No payload transfer before selection; probe identity keyed by normalized infohash;
bare `.torrent` input skips probe (parsed locally, 4 MiB cap).
**Evidence.** swarm: `5ac76ae2…torrent` (1,367 B) cached, **zero payload bytes** before Start.

## ADR-004 — Local-only engine boundary + per-session secret

**Decision.** Loopback bind, random RPC secret per session, options as structured map,
never shell strings; no remote RPC; WS on the same loopback endpoint.
**Consequences.** Matches invariant 6. Secret never logged (redaction helper unit-tested).

## ADR-005 — Session restore anchors to infohash with `--input-file` and `--pause=true`

**Context.** Restart must resume the same logical job, same GID; never filename-matching.
**Decision.** `%LOCALAPPDATA%\Gannet\sessions\` + `--save-session` / `--save-session-interval=30`,
`--pause=true`, `--input-file` when non-empty.
**Evidence.** Engine-level: `SessionRestore_RestoresPausedJobWithSameGid` passes on the bundled binary.
App-runtime restore: NOT RUN.

## ADR-006 — `select-file` semantics kept honest

**Context.** Pieces span files; `select-file=2` still pulls the shared 8,192-byte boundary piece.
**Decision.** Option passed through unchanged; UI copy notes boundary bleed; preflight uses
selected sizes.
**Evidence.** swarm `select-file-run-1.json` (totalLength 212,992 = 204,800 + 8,192).

## ADR-007 — `bt-remove-unselected-file` per-torrent only, off default

**Decision.** Never in presets; per-torrent Live option; refusal guard at app level required
before activation if an unselected target path exists (guard NOT yet implemented end-to-end).
**Evidence (engine).** pre-existing file → aria2 error 13, user file preserved; clean run →
unselected placeholders deleted at completion, selected payload preserved.

## ADR-008 — rpc-save-upload-metadata gap (OPEN)

**Context.** Bundled aria2 writes `<sha1>.torrent` next to payloads on `addTorrent` unless
`rpc-save-upload-metadata=false`. Gannet does **not** set it today.
**Decision (pending).** Set it `false` in the shared engine option set unless evidence shows
a consumer of the files. Spec requires it (page 17).
**Status.** Closed 2026-11-13 (TASK 0.11). `rpc-save-upload-metadata=false` applied per payload job; observed sidecar `2a64bbab…torrent` (1,481 B, SHA-1 of upload bytes) equals documented aria2 behavior. Session-restore design covers unset `--save-session` retention (Gannet re-adds from `<journalPath>.torrent` sibling after verifying infohash). Suite 780/780.

## ADR-009 — Piece-boundary bleed acknowledged, not hidden

Any subset selection may transfer pieces touching unselected files. UI shows the note once
beside the file list (per spec). No behaviour change; verification done, copy present.
