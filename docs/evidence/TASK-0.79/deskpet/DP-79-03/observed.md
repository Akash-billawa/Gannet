# DP-79-03 — RESTART-RESUME cascade + queue order — observed

Real bundled aria2 1.37.0, 7 real torrent descriptors, `--max-concurrent-downloads=2`
(2 active / 5 waiting). Disposable profile only. Same `engine079` harness as DP-79-02 leg 2.
Evidence: `integration/engine079.json`, `integration/engine079-journal.db`.

Setup: a profile whose per-torrent option `bt-tracker` is classified `RESTART_RESUME` by F7
(`OptionClassification.ClassifyGlobal`; note: global `bt-max-peers` is LIVE — the reviewer's
suggestion of `bt-max-peers` for this leg would exercise the LIVE path, so `bt-tracker` was used
to actually exercise RESTART-RESUME). Real GIDs from `aria2.tellWaiting` were passed to
`SwitchContext.EngineTargets`, and `PositionRestorer` was wired as `RestorePosition`.

Observed:
- `dp79_03_allowed=true`, `settings.restart_resume` count = 1.
- `dp79_03_position_restored=5` — every eligible waiting torrent went through the position
  restore seam after its option change + read-back.
- `dp79_03_order_unchanged=true` — waiting order identical before and after the cascade.
- Journal `position.restored {reaadm_id=reaadm-4, from_pos=4, to_pos=4, cause=resume_restore}`.

Caveat (required by DeepSeek's final classification): `from_pos = to_pos = 4` on this run is
consistent with **R-77-03** — the T3 front-jump does not reproduce naturally on bundled aria2
1.37.0 / 7 torrents / `-j=2`. The queue invariant is proven **independently** here by
`tellWaiting` order unchanged before/after and `position_restored=5` restorer invocations. The
mitigation fires when a jump exists (DP-78-04 manual POS_SET 0→2 real restore); this run confirms
the restorer does not perturb a stable order. R-77-03 stays OPEN as an engine-behavior caveat;
this DP does not re-close it.

Verdict: **CLOSED — PASS** (cascade + position-restorer integration, real engine, order kept).
