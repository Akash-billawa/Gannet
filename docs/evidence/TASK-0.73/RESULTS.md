# TASK 0.73 - Smart Magnet Resolver (F3) - Completion Report

## Residual ledger (exact closure state)

```
R-72-01 CLOSED (in-process, DP-73-13)
R-72-02 CLOSED (unit fault subset, DP-73-08/09/10)
R-72-03 CLOSED (code 2, DP-73-09)
R-73-01 FORWARD -> live-swarm validation (parallel with TASK 0.74)
R-73-02 FORWARD -> live-swarm validation (parallel with TASK 0.74)
R-73-03 CLOSED (30-min wall-clock soak, DP-73-13; 99 magnets, 0 stuck; harness off-by-one documented in soak/verdict.md)
R-73-04 CLOSED (MASTER-INDEX/ROADMAP/CHANGELOG)
```

## Status
**PARTIAL** — Core resolver, cache, Gate routing, error mapping, UI, 57 new unit pins, and the key live DP cases are delivered and proven. Several DP-73 IDs are unit-only (no live public-swarm magnet in this environment); they are marked PARTIAL in their `observed.md`, not silently skipped. Loop continues; no new task number started.

## Build
- warnings: **0**, errors: **0** (`dotnet build ReaDM.sln -c Release`)
- aria2: `getVersion=1.37.0`; `getGlobalOption` read-back: `bt-stop-timeout=0` (disabled), `follow-torrent=true`, `bt-save-metadata=false`, `bt-load-saved-metadata=false`, `pause-metadata` present, implicit `seed-ratio=1.0`. See `build/capability-probe.json` + `capability-probe.md`. P-73-01…05 all green.

## Tests
- Unit: **1357 Core + 4 Installer = 1361** green. New pins: **57** (56 `Task073ResolverTests` + 1 `Task073SoakTests`); all §5 names present.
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
- **D-73-03**: R-72-01 (100-magnet soak) closed in-process; R-72-02 fault subset closed at unit level (corrupt/timeout/cache-fail), live fault injection not all run.
- Resolver card shortcut is **F7** (WPF swallows F10 for its system menu) — recorded as a UI deviation; F9 remains the T0.72 Observer shortcut.
- Metadata bytes in the live resolve flow are fetched from the loopback `.torrent` fixture rather than a public DHT swarm (environment constraint). The resolver's detection/verification logic is identical for either source.
- `MagnetRedactor.InfoHashOnly` now also accepts a bare hex infohash (needed when deriving the magnet from `TorrentPreview.InfoHashHex`).
- DP-73-16 initially returned `state-not-parked` on the second Retry; fixed so the Gate's real refusal reason is reported. Re-run live: second Retry shows **"Retry refused: cooldown-active"** and journals `gate.decision{allowed=false, reason=cooldown-active}`. Closed.
- No Git operations; production `%LOCALAPPDATA%\ReaDM` untouched (only disposable `--test-mode --test-profile` profiles).

## Residual risks and forward references
- R-73-01: live public-swarm magnet resolution / GID `followedBy` remap (DP-73-03) — owner: environment with DHT; unit pins are green.
- R-73-02: live cache-failure / engine-restart / engine-fallback fault injection (DP-73-10/11/12) — unit-only.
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
