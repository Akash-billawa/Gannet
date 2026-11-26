# DP-76-17 — mutating diagnosis AskFirst-gated — observed (CLOSED-API)

API-level: DoctorEvaluator.Diagnose with disk-full + linter finding. diagnoses=[local_disk_full,linter:remove-control-file]. AskFirst-gated causes=[local_disk_full] — mutating "Run the test" action is hidden behind AskFirst (requires user approval), no autonomous mutation. Underlying behavior proven; UI leg deferred to V-78. Status CLOSED-API.

```json
{
  "dp": "DP-76-17",
  "evaluator_diagnoses": [
    "local_disk_full",
    "linter:remove-control-file"
  ],
  "ask_first_gated": [
    "local_disk_full"
  ],
  "card": {
    "torrentId": "t2",
    "diagnoses": [
      {
        "cause": "local_disk_full",
        "evidenceJson": "{\u0022disk_full\u0022:true}",
        "confidence": "High",
        "oneTest": "DiskFull_ReadFreeSpace",
        "suggestedAction": "Free disk space on the target volume",
        "autonomySuggestion": "AskFirst",
        "sampleAgeS": 0,
        "forwardRef": null,
        "local": true
      },
      {
        "cause": "linter:remove-control-file",
        "evidenceJson": "{\u0022rule_id\u0022:\u0022remove-control-file\u0022}",
        "confidence": "Low",
        "oneTest": "Linter_ShowFinding",
        "suggestedAction": "Open the Linter finding",
        "autonomySuggestion": "Suggest",
        "sampleAgeS": 0,
        "forwardRef": null,
        "local": false
      }
    ],
    "verdictSummary": "Rule out your own side first: local_disk_full."
  },
  "mutating_test_hidden_when_askfirst": true,
  "status": "CLOSED-API"
}
```
