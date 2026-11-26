# DP-79-08 — switching hysteresis — observed

Foreground DeskPet, same disposable test-mode app as DP-79-02 (pid 14324), immediately after
the first switch completed (active = `builtin-metered`).

Steps: select "Night / Silent" → **Switch to selected** (within seconds of the prior switch).

Observed (screenshot `hysteresis-refusal.png`, journal slice `../journal-slice.txt`):
- UI preview: **`Switch refused: cooldown:dwell`**.
- Status unchanged: `3 profiles; active: builtin-metered` — no switch occurred.
- Journal `settings.profile_switch_refused`:
  `{"reason":"dwell","remaining_s":164,"to":"builtin-night"}`
  — the persisted dwell timer (300 s min) reported the remaining 164 s countdown.

Verdict: **PASS (foreground)** — hysteresis blocks rapid switches, reports remaining time, and
is persisted (survives within the process; restart persistence covered by unit pin
`Hysteresis_PersistsAcrossRestart`). This is one of the task's two "whole reason" invariants.
