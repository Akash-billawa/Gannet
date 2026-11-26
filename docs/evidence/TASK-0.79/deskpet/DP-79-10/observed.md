# DP-79-10 — per-torrent Locked survives switch — observed

Live via real `OverrideRepository` / `OverrideStore` with a Locked override, wired into
`ProfileSwitcher` as the F8 precedence predicate. Disposable profile.
Evidence: `integration/dp7910.json`.

- Locked override `bt:abc / bt-max-peers = 500`, `is_locked=true`.
- Target profile wants `bt-max-peers=60`.
- After switch: `locked_after=500` (unchanged), `changed_keys=[]` (never sent to engine).
- Journal `settings.profile_switched {..., skipped=1, skipped_locked=1}`.

Verdict: **CLOSED — PASS** — F8 Locked beats the profile layer; the skip is journaled.
