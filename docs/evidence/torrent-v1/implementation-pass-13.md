# Torrent v1 — Implementation Pass 13: Lifecycle Integration & Verified Session Recovery

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

This pass verifies real aria2 session restore behavior and records lifecycle semantics. It does **not** complete the Torrent v1 specification.

## Verified bundled binary

```text
aria2 version 1.37.0
SHA-256: BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2
Enabled features: Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS, Message Digest, Metalink, XML-RPC, SFTP
```

## What is now actually verified against the binary

New xunit test:
- `Aria2EngineTests.SessionRestore_RestoresPausedJobWithSameGid`

What it does:
1. starts an engine with `--pause=true` and `--save-session=<session file>`
2. submits a paused HTTP job
3. pauses the restored/waiting job through authenticated RPC
4. calls `aria2.saveSession`
5. stops the owned engine
6. creates a second engine with `--pause=true` and `--input-file=<saved session>`
7. verifies the restored job is present and still state `paused`
8. verifies the original GID is reused

Observed result:
- session file is honorable and reusable;
- `pause=true` survives restart;
- same GID survives session restore;
- local/HTTP fixture does not request user data.

## What remains incomplete or unverifiable

- `onBtDownloadComplete` / `onDownloadComplete` semantics were not verified end-to-end against a locally seeded torrent.
- No controlled local BitTorrent swarm was created for lifecycle tests.
- Recovered jobs are not yet proven to write progress back through the actual app code path after Gannet restart.
- Recovery code has not been exercised with a full portable app instead of unit-level RPC calls.
- Manual pause/competition for same job from a previous session has not been demonstrated.
- `tellStatus` for BitTorrent jobs reports BitTorrent fields, but app payload/verify/seed lifecycle still needs final plumbing.
- No payload was downloaded for verification.
- No user files were modified or deleted.
- Deskpet was not used.
- Installer was not rebuilt.
- Changes were not committed.

## Test result

- Core test suite: **641/641 passing**
- Build: **0 errors, 0 warnings**
- Session restore RPC test: **PASS** (real bundled binary)

## Honest criteria

| Requirement | Status |
|---|---|
| Actual session restore with same GID | PASS |
| Resume vs pause persistence | PASS |
| onBtDownloadComplete vs onDownloadComplete | NOT VERIFIED |
| Payload completion distinct from seeding | FAIL |
| Completion notification dedup | FAIL |
| Recovery of magnet payload from previous app session | FAIL/NOT VERIFIED |
| AT-01 to AT-14 | NOT RUN |
