# DP-86-09 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: harness composition (real engine narrow keys; Core scorer composed in harness)
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T05:43:34.0569370+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.86/integration/Q86-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: real torrent numSeeders/connections from aria2 tellActive/tellStatus is reflected in the Gannet score's seed factor and weighted contribution; no fabricated seed count.

## measured
- `real_narrow_keys`: [{"Key":"utc","Value":"2026-11-22T05:43:33.9839933\u002B00:00"},{"Key":"gid","Value":"7381911c3b3ca328"},{"Key":"numSeeders","Value":0},{"Key":"connections","Value":4},{"Key":"seeder","Value":false},{"Key":"status","Value":"active"},{"Key":"downloadSpeed","Value":461985},{"Key":"uploadSpeed","Value":0},{"Key":"completedLength","Value":458752},{"Key":"totalLength","Value":8388608}]
- `real_seed_ratio_numSeeders_over_connections`: 0
- `seed_ratio_reference_SeedRatioFull`: 0.3
- `seed_factor_normalized`: 0
- `expected_normalized`: 0
- `seed_factor_weight`: 0.3
- `seed_factor_contribution`: 0
- `expected_contribution`: 0
- `available_weight_mass`: 0.8
- `score`: 39
- `score_recomputed_from_factor_contributions`: 39
- `confidence`: Partial
- `band`: Poor

## readback
- `source`: REAL bundled aria2c tellStatus narrow keys (numSeeders, connections)
- `derivation`: Gannet HealthEvaluator seed factor (labelled derivation, not an aria2 fact)

## Reason (honest)
Real measured seed ratio drives the seed factor normalization and contribution; score decomposition reconciles exactly.

