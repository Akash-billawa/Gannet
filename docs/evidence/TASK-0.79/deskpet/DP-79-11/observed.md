# DP-79-11 — snapshot rollback of failed key only — observed

Real bundled aria2 1.37.0; two LIVE options, with the upload-option change deliberately failing
while the download-option change goes to the real engine. Disposable profile.
Evidence: `integration/closure079b.json`.

- `dp79_11_failed=1`.
- Engine `max-overall-download-limit`: `0 → 1048576` (successful key stayed applied).
- Engine `max-overall-upload-limit`: `0 → 0` (failed key restored to snapshot value, not changed).
- `settings.profile_partial_rollback` journaled once.

Verdict: **CLOSED — PASS** — rollback is per-key, never a blanket revert.
