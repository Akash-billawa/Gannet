# DP-76-01 - observed

DeskPet: with a genuinely active seeder torrent (tellActive status=active), override panel F6 applied `bt-tracker=http://tracker.example/announce`.
Journal: `override.apply_deferred{option=bt-tracker, reason=RESTART_RESUME_forward_to_F7, next_effect=on next restart}`.
Classification fix: `bt-tracker` was misclassified ADD_ONLY; moved to RESTART-RESUME and re-run live.
No `changeOption` call for bt-tracker; torrent remained active.
Result: PASS (live).
