# DP-76-02 - observed

DeskPet: on the same active torrent, override panel F6 applied `dir=C:\Gannet-NewDir`.
Journal: `override.apply_deferred{option=dir, reason=RESTART_FRESH_forward_to_F20, next_effect=on next add}`.
No `changeOption` call for dir; payload path unchanged; no orphan created.
Result: PASS (live).
