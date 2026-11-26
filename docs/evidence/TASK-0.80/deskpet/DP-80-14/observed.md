# DP-80-14 — redaction byte scan — observed (2026-11-19)

Live scan of all `.json`/`.md`/`.txt` under `docs/evidence/TASK-0.80/` for: passkey marker,
`rpc-secret`, `magnet:?`, `&tr=`, and a fixed secret token. The DeepSeek spec transcript and the
scan result itself are excluded (the former is the authoritative spec prose mentioning the
markers; the latter would self-flag). Evidence: `integration/DP-80-14-scan.json`.

- `scan_hits=0`, `verdict=PASS`.
- Redaction pins also pass: `Redaction_NoPasskeyInRatioLedger`, `Redaction_NoTrackerUrlInSeedJournal`,
  `Redaction_NoRawMagnetInSeedEvents`.

Verdict: **PASS**.
