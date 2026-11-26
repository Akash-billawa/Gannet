# DP-76-12 — Tracker rate-limited diagnosis — observed (CLOSED-API)

API-level: min_interval_s=1800, retry_after_s=1730, tracker_host=127.0.0.1 → Diagnose emits `tracker_rate_limited` with evidence {min_interval_s,retry_after_s,tracker_host}, one_test=TrackerInterval_Read. rate_limit_with_evidence=True. The live loopback tracker fixture (min interval 1800) supplies these values. Underlying behavior proven; UI leg deferred. CLOSED-API.

```json
{
  "dp": "DP-76-12",
  "causes": [
    "tracker_rate_limited",
    "swarm_tracker"
  ],
  "rate_limit_evidence": "{\u0022min_interval_s\u0022:1800,\u0022retry_after_s\u0022:1730,\u0022tracker_host\u0022:\u0022127.0.0.1\u0022}",
  "rate_limit_with_evidence": true,
  "one_test": "TrackerInterval_Read",
  "status": "CLOSED-API"
}
```
