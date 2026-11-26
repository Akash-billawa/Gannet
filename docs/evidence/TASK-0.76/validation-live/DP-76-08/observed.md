# DP-76-08 — Paused(held) primary, no stall — observed (CLOSED-API)

API-level: DoctorEvaluator.Diagnose on a Paused(held) torrent. diagnoses=[not_stuck], verdictSummary=Likely torrent-side: not_stuck.. no_stall_diagnosis=true. Underlying behavior proven; UI leg deferred to V-78 (MCP/owner constraint). Status CLOSED-API (distinct from CLOSED-UI).

```json
{
  "dp": "DP-76-08",
  "evaluator_diagnoses": [
    "not_stuck"
  ],
  "verdictSummary": "Likely torrent-side: not_stuck.",
  "card": {
    "torrentId": "t1",
    "diagnoses": [
      {
        "cause": "not_stuck",
        "evidenceJson": "{\u0022state\u0022:\u0022Paused(held)\u0022}",
        "confidence": "High",
        "oneTest": "NotStuck_ReadState",
        "suggestedAction": "No action - torrent is in an expected hold state",
        "autonomySuggestion": "AdviseOnly",
        "sampleAgeS": 0,
        "forwardRef": null,
        "local": false
      }
    ],
    "verdictSummary": "Likely torrent-side: not_stuck."
  },
  "no_stall_diagnosis": true,
  "primary_is_hold": true,
  "status": "CLOSED-API"
}
```
