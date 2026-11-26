# DP-86-11 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: harness composition (real engine narrow keys; Core scorer composed in harness)
- **composition**: harness
- **timestamp (UTC)**: 2026-11-22T05:43:34.0671708+00:00
- **engine**: bundled aria2c 1.37.0
- **artifact**: docs/evidence/TASK-0.86/integration/Q86-engine-proofs.json
- **verdict**: PASS

## Claim
DP-11: bitfield/peer analytics are read on demand by PieceAvailabilityInspector with a real gid; the background cadence issues zero getPeers/bitfield calls.

## measured
- `real_gid`: 7381911c3b3ca328
- `on_demand_methods`: ["aria2.getPeers"]
- `on_demand_getPeers_call_count`: 1
- `observed_real_peers`: 0
- `observed_peer_entries`: []
- `observed_piece_counts_from_real_bitfields`: []
- `availability_as_of_utc`: 2026-11-22T05:43:34.0654592+00:00
- `disclosure`: Piece availability, when shown on demand, is among observed peers only and is not guaranteed swarm coverage.
- `background_rpc_methods`: ["aria2.tellStatus"]
- `background_getPeers_or_bitfield_calls`: 0
- `forbidden_bitfield`: True
- `forbidden_getPeers`: True

## readback
- `source`: REAL aria2.getPeers on the harness engine (on-demand, inspector-initiated)
- `note`: Zero real BitTorrent peers in this web-seed swarm; no bitfield value is invented.

## Reason (honest)
Exactly one on-demand getPeers read on a real gid; zero getPeers/bitfield on the background path.

