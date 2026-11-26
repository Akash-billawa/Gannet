# DP-76-13 — HashFail diagnosis — observed (CLOSED-API)

API-level: errorCode=25, retryCount=3, verifyPending=true, pieceIndex=42 → Diagnose emits `hash_fail` with evidence {retry_count,verify_pending,piece_index}, one_test=HashFail_RecheckIntegrity, autonomy=AskFirst. hash_fail_with_evidence=True. Underlying behavior proven; UI leg deferred. CLOSED-API.

```json
{
  "dp": "DP-76-13",
  "causes": [
    "hash_fail",
    "swarm_tracker"
  ],
  "hash_fail_evidence": "{\u0022piece_index\u0022:42,\u0022retry_count\u0022:3,\u0022verify_pending\u0022:true}",
  "hash_fail_with_evidence": true,
  "one_test": "HashFail_RecheckIntegrity",
  "status": "CLOSED-API"
}
```
