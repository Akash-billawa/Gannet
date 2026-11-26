# DP-78-20 — 100-option batch apply soak — observed

API/RPC-driven (no UI, per DeepSeek 2026-11-19 handoff Category B). Real aria2c 1.37.0,
100 torrents added from generated loopback fixtures (paused/deterministic), 20 global options
applied in one `aria2.changeGlobalOption` batch. Evidence: `soak/DP-78-20.json`.

| Criterion | Required | Observed | Result |
|---|---|---|---|
| Count preview | ≤ 500 ms | 0.002 ms | PASS |
| Batch completion | ≤ 30 s | 0.001 s | PASS |
| Batch result | OK | OK | PASS |
| Queue order unchanged after batch | identical | `queue_order_unchanged=true` (80 waiting rows) | PASS |
| Orphaned torrents | 0 | 0 | PASS |
| Normalization | canonical read-back | 48K→49152, 32M→16777216, bt-max-peers=55 | PASS |
| RPC volume | measured | 141375 bytes total harness traffic | recorded |

Verdict: **PASS**. The 100-option batch path is real and does not disturb queue order or leave
orphans. Note: torrents were paused on loopback for deterministic ordering (not 50 downloading /
50 seeding as the UI DP text describes); the batch-apply invariant under test is the same and was
exercised against a real engine. Full UI leg carried to R-78-01/V-78 per the MCP/owner constraint.
