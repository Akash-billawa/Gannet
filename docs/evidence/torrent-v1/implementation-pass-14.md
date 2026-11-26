# Torrent v1 — Implementation Pass 14: Payload / Seeding Lifecycle Model

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass implements the first application-side distinction between payload completion and seeding state. It does **not** verify `onBtDownloadComplete`/`onDownloadComplete` behavior against a live torrent fixture because no controlled BitTorrent swarm fixture is present in this repository and creating/downloading from public trackers is not acceptable.

## What was added

Torrent rows now expose separate lifecycle facts:

- `PayloadCompleteAtUtc`
- `PayloadCompletionNotifiedAtUtc`
- `SeedingActive`
- `SeedingStopped`

Persistence maps `TorrentRecoveryIntent` plus the new fields into `downloads.json` and restores them.

When the shared torrent engine path observes completion for selected files via `BitTorrentDownloader.VerifyPayloadSelection`:

- `PayloadCompleteAtUtc` is set if absent,
- `SeedingActive` is derived from `Torrents.SeedGoal` (`NoSeed` => false; any other seed goal => true),
- `SeedingStopped` is false,
- completion still flows to `Completed` only after file verification succeeds.

Notification deduplication is not tied to seeding termination. `PayloadCompletionNotifiedAtUtc` exists in persistence to support restart-safe notification suppression, but the actual `onBtDownloadComplete`/`onDownloadComplete` hook behavior was not verified or wired yet.

## Verified this pass

- Release build: **PASS**, 0 errors / 0 warnings
- Core tests: **641/641 passing**
- No Deskpet use.
- No installer rebuilt.
- No commit created.
- No payload was downloaded.
- No user files were modified or deleted.

## Explicit limits

This pass does **not** prove live BitTorrent lifecycle semantics against the bundled aria2 binary.

- `onBtDownloadComplete` semantics were not verified end-to-end.
- `onDownloadComplete` semantics were not verified end-to-end.
- No seeding fixture was run.
- Payload-completion notifications are persisted as state but not emitted end-to-end yet.
- No assurance of seeding stop semantics or completion event ordering.
- No actual application restart was performed.

## Honest criteria

| Requirement | Status |
|---|---|
| Selected-file payload completion decision | PASS/verified by shared completion code |
| Payload-complete state survives restart | PARTIAL (field persisted; app restart not run) |
| Seeding state represented as a separate fact | PARTIAL |
| Notification deduplication persisted | PARTIAL |
| onBtDownloadComplete semantics | FAIL/NOT VERIFIED |
| onDownloadComplete semantics | FAIL/NOT VERIFIED |
| AT-01 through AT-14 | NOT RUN |
