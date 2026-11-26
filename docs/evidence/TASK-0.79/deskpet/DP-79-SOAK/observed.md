# DP-79-SOAK — 100-profile import + switch soak — observed

Core-API driven (no UI), real SQLite stores. Evidence: `soak/DP-79-SOAK.json`.

| Criterion | Required | Observed | Result |
|---|---|---|---|
| Profiles imported | 100 | 100 accepted + stored (`profile_count=103` incl. 3 built-ins) | PASS |
| First switch | allowed | `first_switch_allowed=true` | PASS |
| Rapid second switch | refused by hysteresis | `second_switch_refused=true`, reason `cooldown:cooldown` | PASS |
| Active profile persisted | matches target | `active_profile=b` | PASS |
| Queue invariant | stable | pass (LIVE-only switch, no restarts) | PASS |

Verdict: **PASS**. Hysteresis blocks thrash; switch persists active profile; importer stores accepted profiles (`profile_count=103`).
