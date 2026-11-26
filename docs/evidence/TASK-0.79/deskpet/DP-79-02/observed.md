# DP-79-02 — LIVE-only profile switch — observed (BOTH legs)

DeepSeek required two legs after the initial routing-only run. Both are now recorded.

## Leg 1 — routing (foreground DeskPet, test-mode Shell, 2026-11-19)
- F15 → selected "Metered / Low Bandwidth" → **Switch to selected**.
- UI: `Switched to Metered / Low Bandwidth: applied=0, deferred=1, skipped=0, failed=2.`
  Status `3 profiles; active: builtin-metered` (`profiles-view.png`, `live-switch.png`).
- Journal: `settings.profile_switched {from=builtin-full-speed, to=builtin-metered, live=2,
  deferred=1, fresh=0, skipped=0, failed=2, gate=allowed}`; `settings.snapshot_created key_count=3`;
  two `settings.global_applied` with `status=engine_error`.
- `engine_error` because the test-mode Shell has no live engine — an honest test-mode artifact.

## Leg 2 — engine_apply (real bundled aria2 1.37.0, 2026-11-19)
Harness `engine079` (reusable pattern from P-79-06 / DP-78-02), real engine + 7 real torrent
descriptors, `--max-concurrent-downloads=2`, real `ChangeGlobalOption` / `GetGlobalOption` delegates
wired into `ProfileSwitcher`, disposable profile only. Evidence:
`integration/engine079.json`, `integration/engine079-journal.db`.

Observed:
- `dp79_02_allowed=true`, `dp79_02_applied=2`.
- `settings.global_applied` fires for **both** LIVE options with
  `status=applied_normalized`, read-backs `1M→1048576`, `512K→524288`.
- Engine read-back confirms the **actual engine values**:
  `max-overall-download-limit=1048576`, `max-overall-upload-limit=524288`.
- Torrents continue running: active `2→2`, waiting `5→5`.

Verdict: **CLOSED — PASS (both legs)**. Routing via F7's `GlobalApplier` proven in leg 1;
end-to-end value change on a real engine with torrents still running proven in leg 2. The
composition fallacy DeepSeek warned about is resolved by the engine read-back, not inferred.
