# TASK 0.85 — F4 Swarm Balance Controller (Foundation Slice) — evidence & report

## Status line
**COMPLETE (Qwen reviewer classification, v1.2)** — owner acceptance pending. §7 **2/2 CONFIRMED**; AD-85-02 issued → spec **v1.2** (SHA
`BF060E00AFF14BE4C79B857FA7A28C111F836602146FAADF72483EB41F8ACF29`). 64/64 pins (40 unit + 24 integration,
R-85-20 retained-unmapped), Core 2139/2139 = 2075 + 64, Installer 4/4, Release 0/0. 22 DPs (8 UI / 8
REAL-ENGINE / 6 API per AD-85-02 ¶3), DP-09 shipped composition root PASS with real engine read-back 5→2.
Owner acceptance pending; no self-acceptance.

## Freeze
- Spec: `docs/specs/TASK-0.85-SPEC.md` v1.2 (author Qwen), hashes in `spec-freeze.txt`:
  - v1.0 `FFD837C2020D0F7EEEE13651CC2B28A6E7B58BBE9A147CFC2AD68E8AAC65F966` (31,275 chars / 31,601 bytes)
  - v1.1 `FB463E090826B41C00B78B169D93D3FCF2223CB9570A4A48F712F56677097284` (AD-85-01 re-scope)
  - v1.2 `BF060E00AFF14BE4C79B857FA7A28C111F836602146FAADF72483EB41F8ACF29` (AD-85-02, 36,861 bytes)
- Capture: existing Qwen conversation, `browse_eval` from "F4 Adaptive Peers (Foundation Slice)" through
  "Polling for the §0 binding pass." Legend: F4 title-anchored to **Swarm Balance Controller**.
- §5 IDs frozen: R-85-01…R-85-64 (64). R-85-20 retained-unmapped. §6 frozen at 22 DPs (8/8/6) per AD-85-02.
- §0.4 encoding scan: v1.2 0 hits outside the fenced definition block; see `build/encoding-scan.txt`.
- Soak deferred per AD-82-02 → **RES-85-01 DEFERRED-BY-OWNER** (recorded, not waived; §9 only).
- GOV-85-01/02 + carried GOV-83-03: B10 production composition root + DP-09 wired-production mandatory.

## §0 binding pass
B1–B22 complete with file:line anchors and full 64-hex SHA256 per source file (`binding-table.md`,
`build/binding-hashes.txt`). Go/no-go: B2 key set repo-confirmable for narrow keys but field-level getPeers
capture needs live probe (not asserted); B5 hard CANNOT documentation-derived; B6 **contradicted** →
CR-85-01 raised → APPROVED Option 1 re-scope (AD-85-01); B8 GO (`adaptive`/`balance` not matching latency filter);
B10 plan-only; B17 NOTE; B22 encoding scan. Legend `PANEL-PEERS` allocated.

## Implementation
- Core `src/Gannet.Core/Balance/`: config/model, frozen `BalanceSnapshot` (narrow keys only, no bitfield),
  pure `BalanceEvaluator` (seed ratio = numSeeders/connections, upload balance = upload/download, active count,
  persist-dwell stepwise release, all coincident journal kinds), atomic store, SOFT `balance.f4` contributor,
  Doctor/journal registry (`balance.*`), and `BalanceService` composition root (no timer/RPC).
- Shell: `BalanceHost` instantiated in `SettingsService` ctor (B13 shipped root), driven by
  `DownloadManager.BalancePollHook` from the real background `TellStatusAsync` poll (narrow keys only; zero new
  RPC, no getPeers/bitfield; off the UI thread). `PANEL-PEERS` panel with coverage-scoped badge, level, signal
  table, swarm metrics, master toggle (DP-03), effective-caps click-through and verbatim honest-limits text.
- Stress: S1 jitter, S1b persist-dwell stepwise transitions, S2 config flap, S3 coverage — all PASS.

## Gates
64/64 pins; Core 2139/2139; Installer 4/4; Release 0/0; TRX `build/TASK-085-core.trx` and
`TASK-085-installer.trx`; zero baseline loss. §5 arithmetic 2075 + 64 = 2139 with R-85-20 retained-unmapped.
Redaction: 36 files / 3,184,933 B; 0 secret hits (14 IPv4 hits are `127.0.0.1` loopback hosts, classified benign).

## DPs (22 = 8 UI / 8 REAL-ENGINE / 6 API per AD-85-02 ¶3)
- **DP-09 (load-bearing): PASS, tier REAL-ENGINE, qualifier "shipped composition root".** Shipped Release
  `Gannet.Shell.exe`, disposable profile, real torrent via `--smoke-info`, gid `27c5e115f8d02301`, real narrow
  keys from the shipped engine's own RPC (`numSeeders=0, connections=1, uploadSpeed=0, downloadSpeed=110138,
  activeTorrents=1` ⇒ poor). `caps.contributor_registered(balance.f4/SOFT)` → `caps.computed binding
  concurrent=["balance.f4"]` → `caps.applied cause=resolver` → `settings.global_applied read_back=2`;
  independent RPC read-back **5 → 2**. Zero getPeers calls, zero per-torrent writes (`bt-max-peers` 55→55,
  `bt-request-peer-speed-limit` 51200→51200). 8/8 REAL-ENGINE DPs PASS; DP-10…16 harness composition.
- UI DPs 01…08 observed on DeskPet (`deskpet/UI-DP-OBSERVATIONS.md`); DP-03 post-edit toggle captured.
- API DPs traced to pins and `integration/Q85-stress-*.json`. `build/dp-matrix.md` has all 22 rows.

## §7 exchanges — 2/2 CONFIRMED by Qwen
- Exchange 1 CONFIRMED: `per_torrent_write_bypasses_gate` not observed; case (a) distinctive non-zero
  `bt-max-peers=55` / `bt-request-peer-speed-limit=51200` unchanged on the real engine; case (b) unknown signal
  ⇒ Degraded. Derivation qualification recorded (Gannet-derived, never aria2 facts).
- Exchange 2 CONFIRMED: `unwired_production_entry_point` not observed; DP-09 shipped root + read-back,
  DP-11 separate baseline, DP-20 bounded jitter. Provenance one-liners filed per AD-85-02 ¶4:
  (a) DP-09's `balance.json` seeded `CautiousMaxConcurrent=2`, `activeTorrents=1` ⇒ Cautious ⇒ `-j` 2
  (Restricted would be 1); (b) `level_changed` counts as a status transition, and the one missing restoration is
  outside the 200-eval window (evaluation 199 Unknown, recovery at 200 not present).

## AD-85-02 (reviewer-issued, four items resolved)
1. R-85-63/64 ratified as unit guards; R-85-64 assertion = narrow-keys-only, zero getPeers/bitfield, zero
   per-torrent writes; 40 unit + 24 integration = 64; R-85-20 retained-unmapped.
2. §6 reconciled to 22 DPs at 8/8/6 (evidence-following, no padding) — `build/dp-matrix.md`.
3. Two Exchange-2 provenance one-liners above.
4. Spec re-frozen v1.2 with SHA recorded in `spec-freeze.txt`.

## Records
`build/pin-manifest.md`, `dp-matrix.md`, `guards.md`, `redaction.md`/`redaction-scan.txt`, `ledger.md`,
`g1-g14-attestation.md`; CR-85-01 APPROVED, AD-85-01+02 applied, CR-85-02 APPROVED by AD-85-02. CHANGELOG,
MASTER-INDEX, ROADMAP, FEATURE-ID-LEGEND updated. Soak deferred RES-85-01, recorded not waived.
