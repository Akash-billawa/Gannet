# DP-79-14 — resolver regression (0.73) — observed

Specific per-DP reason (not a group residual): the resolver path is **not touched by F9**. The
0.79 change set adds profile types, cascade, switcher, hysteresis, recovery, importer/exporter,
and an F15 panel; no resolver source file was modified. The regression evidence therefore remains
the authoritative 0.73 live DP: `docs/evidence/TASK-0.73/deskpet/DP-73-14/observed.md` (magnet
resolution / 100-magnet budget), plus the unchanged `Gannet.Core.Resolver` test suite which is green
in the 1735-test 0.79 run.

Additionally, `Task079PinTests.Resolver_InflightMagnetsSkipped` pins the one interaction point
between F9 and the resolver (in-flight magnets are excluded from the cascade and surfaced in the
preview), and `Linter_ImportScopeIsolated` confirms import does not mutate engine state.

Verdict: **CLOSED — regression evidence carried from DP-73-14; no F9 resolver change to re-run.**
