# DP-79-12 — crash mid-switch recovers on start — observed

Foreground DeskPet, disposable test-mode app (pid 14324).

Setup: before launch, a `Started`-phase profile-switch recovery marker was injected into the
test profile's `profile-recovery.db` (`op-simulated-kill9`, from `builtin-full-speed` to
`builtin-metered`) to simulate a kill -9 after switch start. This is a **crash marker**, not
fake torrent/active state. The app was then launched normally.

Observed (journal slice `../journal-slice.txt`):
- App launched cleanly (no hang, no crash).
- Journal `settings.profile_recovered`:
  `{"operation_id":"op-simulated-kill9","action":"rolled_back","phase":"started"}`
  — startup recovery converged the interrupted switch and rolled the active profile back to
  `builtin-full-speed` (confirmed by DP-79-01/02 grid showing Full Speed active at first F15).
- Marker cleared after recovery (no repeat on subsequent starts).

Unit pins covering all four recovery phases (`Task079ProfileTests`):
`CrashRecovery_MidSwitchKill9RecoveredOnStart`, `CrashRecovery_PhaseCompletedMarksRecovered`,
`CrashRecovery_PhaseStartedRollsBack`, `CrashRecovery_PhaseAppliedButNotSnapshottedRollsBack`.

Verdict: **PASS (foreground + unit)** — interrupted switches are persisted and recovered on
startup. This is the second of the task's two "whole reason" invariants.
