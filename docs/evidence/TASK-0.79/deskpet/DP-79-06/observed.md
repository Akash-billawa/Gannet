# DP-79-06 — import Linter Block rejected — observed

`ProfileImporter` with a profile containing the known trap `remove-control-file=true`.
Disposable profile. Evidence: `integration/closure079b.json`.

- `dp79_06_rejected=true`, block findings = `["remove-control-file"]` (specific finding surfaced).
- `linter.run` journaled; profile not stored.

Verdict: **CLOSED — PASS**.
