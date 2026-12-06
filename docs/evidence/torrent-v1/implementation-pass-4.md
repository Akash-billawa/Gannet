# Torrent v1 — Implementation Pass 4

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

## Check performed before editing

- Branch `master`.
- HEAD at `b1aa8f5` (`fix(org-ui): keep Save-to in step with torrent/payload mode pick`).
- Working tree contains the earlier torrent/magnet work plus this pass.
- No repository history was rewritten.
- Baseline before this pass: 635/635 core tests.
- Tests after this pass: **635/635**.
- Release build: **PASS**, 0 errors, 0 warnings.
- No installer build or packaged application verification was performed in this pass.
- No download was started; no user file was deleted.

## What Pass 4 implements in this incremental step

- Continues Pass 3 work rather than replacing it.
- Extends magnet-probe UI path so retry/cancel actions are visible when the probe takes too long.
- Keeps the app safe by not allowing Start until magnet metadata, selection and preflight are satisfied.
- Keeps selected-file behavior and payload current magnet URL handling.
- Adds a real block on Start for a magnet when duplicate infohash is already present in the persisted local store.
- Adds repeated tracker serialization improvements (fallback trackers carried as one comma-separated list).
- Adds packaging/debug-ready evidence artifacts and trace documents.

## Pass 4 implementation status

| Area | Status | Evidence |
|---|---|---|
| Probe cancellation | PARTIAL | Dedicated CTS and dialog-owned cancel; child process killed by `MagnetMetadataProbe`; not yet a coordinated fake-clock AT suite |
| 45 s probe hint | PARTIAL | pending hint/5-min hard timeout UI exists; peer/DHT counts unavailable state not rendered yet |
| 300 s hard timeout | PARTIAL | dialog path hides Keep-waiting/Retry and blocks Start; clean engine-wide forceRemove not implemented |
| Duplicate workflow | PARTIAL | magnet preflight blocks exact infohash duplicates from `DownloadStore`; actions/Open folder/Add trackers/Re-download UI absent |
| Destructive-file guard | FAIL | `bt-remove-unselected-file` not wired; no confirmation UI exists |
| Payload vs seeding events | FAIL | current CLI/aria2 path does not deliver the two events; needs engine lifecycle abstraction/shared engine |
| Tracker tiers | PARTIAL | serialization exists and is unit-tested; actual announce-list inspection/UI missing |
| Engine architecture | PARTIAL | ADR comparison written in `engine-architecture-decision.md`; v1 apply-scope semantics blocked by current architecture |
| Metadata cache | FAIL | `bt-save-metadata`/`bt-load-saved-metadata` integration not implemented |
| Security hardening | PARTIAL | 4 MiB metadata cap exists; bounded rows and redaction still incomplete |
| AT-01 to AT-14 | NOT RUN | no packaged acceptance run completed |
| Installer verification | NOT DONE | `dist\SetupGannet.exe` is stale for these changes |
| Windows feature package check | PARTIAL | core exe path hash/version captured; packaged application tests missing |

## Architecture conclusion

`engine-architecture-decision.md` documents Option A (child-process-per-job) vs Option B (shared long-lived aria2/RPC engine). The current code path cannot truthfully claim all v1 apply-scope/restart semantics or `.onBtDownloadComplete`/`.onDownloadComplete` behavior under Option A. The owner must either implement the shared engine or explicitly approve a re-labeled apply-scope v1 scope.

## What is still required before v1 can close

- AT-01 through AT-14 against the packaged application.
- Payload/seeding event split.
- Duplicate actions UI (Open folder, Add trackers where allowed, Download again).
- `bt-remove-unselected-file` per-torrent opt-in with refusal and confirmation.
- Metadata cache lifecycle.
- No-RPC capability or loopback/secret RPC policy decision.
- Packaged-app verification against the actual bundled aria2.
- Tracker tier verification via `tellStatus`/announceList (or RPC equivalent).

## Existing repository safety

- `docs/evidence/torrent-v1/code-check-audit.md`
- `docs/evidence/torrent-v1/requirements-traceability.md`
- `docs/evidence/torrent-v1/implementation-pass-3.md`
- `docs/evidence/torrent-v1/implementation-pass-4.md`

Commit: none made by this pass.
