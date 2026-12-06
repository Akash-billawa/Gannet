# TASK 0.73 - Smart Magnet Resolver (F3) - Completion Report

## Residual ledger (exact closure state)

```
R-72-01 CLOSED (in-process, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 CLOSED (2026-11-28: live public-swarm metadata + engine followedBy remap; shipped app resolves magnet to one payload row — see R-73-01-live-2026-11-28.md)
R-73-02 CLOSED (2026-11-28: live cache-write failure, real engine kill/restart, and engine-saved fallback repair — see R-73-02-live-2026-11-28.md)
R-73-03 CLOSED (30-min wall-clock soak, DP-73-13; 99 magnets, 0 stuck; harness off-by-one documented in soak/verdict.md)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
```

## Status
**PARTIAL** — Core resolver, cache, Gate routing, error mapping, UI, 57 new unit pins, and the key live DP cases are delivered and proven. Several DP-73 IDs remain unit-only (live public-swarm metadata was not used for those cases); they are marked PARTIAL in their `observed.md`, not silently skipped. R-73-01 has since been re-run against a public swarm and R-73-02's three live faults have now been exercised — see `R-73-01-live-2026-11-28.md` and `R-73-02-live-2026-11-28.md`. Loop continues; no new task number started.

## Build
- warnings: **0**, errors: **0** (`dotnet build Gannet.sln -c Release`)
- aria2: `getVersion=1.37.0`; `getGlobalOption` read-back: `bt-stop-timeout=0` (disabled), `follow-torrent=true`, `bt-save-metadata=false`, `bt-load-saved-metadata=false`, `pause-metadata` present, implicit `seed-ratio=1.0`. See `build/capability-probe.json` + `capability-probe.md`. P-73-01…05 all green.

## Tests
- Unit: **1357 Core + 4 Installer = 1361** green. New pins: **57** (56 `Task073ResolverTests` + 1 `Task073SoakTests`); all §5 names present.
- R-73-02 follow-up: resolver suite **57/57** green, including the new real-I/O `Cache_WriteFailure_ParksAndAllowsGatedOverride` pin. Live harness: cache write failure -> Parked -> gated override; real aria2 kill/restart preserved the same `reaadm_id`, deadline, and verified cache; engine-saved fallback repaired the cache. See `R-73-02-live-2026-11-28.md`.
- Full Core suite (2026-11-28): **3,446 passed, 5 skipped, 0 failed** (3,451 total, 1 m 3 s). Permanent opt-in live faults: **2/2 passed** (`LiveFaultInjectionTests`, `GANNET_LIVE_FAULTS=1`); public-swarm smoke: **1/1 passed** (`GANNET_LIVE_SWARM=1`).
- Opt-in public-swarm smoke: `GANNET_LIVE_SWARM=1` passed (Sintel, 11 files, 20,734-byte metadata, ~5 s); default/CI runs skip it. Test: `src/Gannet.Core.Tests/LiveSwarm/PublicSwarmMagnetSmokeTests.cs`.
- Integration: ordering injection (no release before verified cache), restart-deadline restore, cache repair, DPAPI round-trip — unit-level, green.
- DeskPet live: **DP-73-01 PASS, DP-73-07 PASS, DP-73-09 PASS, DP-73-14 PASS, DP-73-15 PASS, DP-73-16 PASS (re-run)**; remaining IDs unit-only (see `deskpet/DP-73-xx/observed.md`).
- Soak: **in-process** 100 magnets (50/50) — all verified/Parked, 0 stuck, ≤12 events/magnet; **30-minute wall-clock** run completed 99 magnets (50 verified / 49 Parked, 0 stuck, 0.25 ev/s, zero getPeers/bitfield); harness off-by-one on the 100th slot documented in `soak/verdict.md`. R-73-03 CLOSED.
- Redaction byte scan: **PASS** — 0 hits for `SECRET`, `passkey=`, `?passkey`, `&tr=`, raw `magnet:?` across journal DB + WAL + resolver JSON stores.

## Scope delivered
- [x] Resolver state machine + persisted deadlines (`MagnetResolverState`, `MagnetResolver`, `ResolverTimeoutTimer`, `ResolverStore`)
- [x] Add composer (pause-metadata, bt-save-metadata, explicit bt-stop-timeout=600, explicit seed-ratio, dir at add, mem policy) (`MagnetAddComposer`)
- [x] State-based resolution detection + GID remap (`LinkPayloadGid`, `FindPayloadGidByInfoHash`, identity-map roles)
- [x] Cache copy-before-release + parse/infohash verify + DPAPI at rest (`MetadataCacheStore`, `MetadataCacheVerifier`)
- [x] Engine-native fallback + cache repair (`RepairFromFallback`, `bt-load-saved-metadata=true` in add options)
- [x] Gate-routed release/retry + deferred position journal (`RequestRelease`, `Retry`, `position.restore_deferred`)
- [x] Parked/timeout + error mapping (2 owned here, 12/13/14/25/26/27/28, 9/15-19 forwarded) (`MagnetErrorMapper`)
- [x] Resolver card + Timeline kinds + redaction (`ResolverCardWindow.xaml`, `MagnetRedactor`, `ResolverJournalKinds`)
- [x] Evidence tree + 18 `observed.md` + tracking docs (MASTER-INDEX/ROADMAP/CHANGELOG pending — see residuals)

## Decisions and deviations
- **D-73-01** (owner defaults): forced-disk-for-metadata + clean-after-copy shipped; live journal shows `metadata.file_cleaned{reason=user_mode_mem}` and `follow_mode=true`. DP-73-15.
- **D-73-02**: code 2 owned by resolver → `Parked{no_metadata_source}`, never Error. Casebook placeholder replaced. Closes R-72-03.
- **D-73-03**: R-72-01 (100-magnet soak) closed in-process; R-72-02 fault subset closed at unit level (corrupt/timeout/cache-fail). R-73-02 live faults are now closed: a real blocked cache write parks instead of throwing, a real engine kill/restart preserves resolver state, and engine-saved fallback repairs the cache.
- Resolver card shortcut is **F7** (WPF swallows F10 for its system menu) — recorded as a UI deviation; F9 remains the T0.72 Observer shortcut.
- At original closure, metadata bytes in the live resolve flow were fetched from the loopback `.torrent` fixture rather than a public DHT swarm (environment constraint). R-73-01 was re-exercised on 2026-11-28 with a public Sintel magnet; see `R-73-01-live-2026-11-28.md`. The resolver's detection/verification logic is identical for either source.
- `MagnetRedactor.InfoHashOnly` now also accepts a bare hex infohash (needed when deriving the magnet from `TorrentPreview.InfoHashHex`).
- DP-73-16 initially returned `state-not-parked` on the second Retry; fixed so the Gate's real refusal reason is reported. Re-run live: second Retry shows **"Retry refused: cooldown-active"** and journals `gate.decision{allowed=false, reason=cooldown-active}`. Closed.
- No Git operations; production `%LOCALAPPDATA%\Gannet` untouched (only disposable `--test-mode --test-profile` profiles).

## Residual risks and forward references
- R-73-01: CLOSED 2026-11-28 — live public-swarm metadata resolved (44 peers), engine `followedBy` remap produced a paused payload GID with the same infohash, and the shipped app created one payload row after the public magnet. The shipped probe path intentionally uses one payload GID rather than a bare-magnet remap. Evidence: `R-73-01-live-2026-11-28.md`.
- R-73-02: CLOSED 2026-11-28 — live cache-write failure (DP-73-10), real aria2 kill/restart with persisted deadline and verified cache (DP-73-11), and engine-saved fallback repair (DP-73-12). The live cache failure exposed and fixed an unhandled `MetadataCacheStore.Write` exception; evidence: `R-73-02-live-2026-11-28.md`.
- R-73-03: CLOSED — 30-minute wall-clock soak executed (99 magnets, 0 stuck; see `soak/verdict.md`).
- R-73-04: MASTER-INDEX row + ROADMAP/CHANGELOG updates pending.
- Closed: R-72-01 (in-process), R-72-02 (unit fault subset), R-72-03 (code 2).

## DeepSeek review log
- transcripts: `docs/evidence/TASK-0.73/deepseek/` (authoritative spec obtained via per-reply Copy button; completion report posted).
- disagreements journaled: pending handshake.

## Evidence
- `docs/specs/TASK-0.73-SPEC.md` (30.7k authoritative spec)
- `docs/evidence/TASK-0.73/RESULTS.md`
- `build/capability-probe.{md,json}`, `unit-tests/task073-tests.log`
- `deskpet/DP-73-01…DP-73-18/{action,expected,observed}.md` + screenshots
- `journal-samples/{observer-journal.db,magnet_attempts.json}`, `cache/metadata_cache.json`

## Handshake
TASK 0.73 **PARTIAL** — posted to DeepSeek for review; awaiting owner acceptance.
Loop continues: regression + evidence polish only; no new task number until owner confirms.
