# DP-86-12 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: harness composition (real engine narrow keys; Core scorer composed in harness)
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T05:43:34.0632069+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.86/integration/Q86-engine-proofs.json
- **verdict**: PASS

## Claim
DP-12: a real torrent yields Partial confidence in v1; tracker health is Unknown (B5 CANNOT — no scrape RPC) and is never rendered healthy. No announce result is fabricated.

## measured
- `confidence`: Partial
- `unknown_factors`: ["tracker","swarm_age"]
- `tracker_factor_normalized`: (null)
- `tracker_factor_contribution`: 0
- `tracker_factor_available`: False
- `swarm_age_factor_normalized`: (null)
- `confidence_shown_in_view_model`: Partial
- `badge_shown_in_view_model`: 39
- `real_loopback_announce_http_hits`: 1
- `announce_fed_into_score`: False
- `honest_limits_text`: v1 background badge = seed ratio + transfer activity + connection health + progress. Tracker health and swarm age are Unknown; piece availability is on-demand only. No scrape RPC, no background bitfield/getPeers, no new polling loop.

## readback
- `source`: real tracker announce observed ONLY at HTTP counter level; NOT in snapshot (B5 CANNOT)
- `rule`: Unknown factor excluded from numerator, listed explicitly, never zero/healthy

## Reason (honest)
Partial confidence with tracker and swarm_age Unknown; badge shows a measured score with no fabricated announce data.

