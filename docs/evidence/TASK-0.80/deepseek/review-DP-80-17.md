# deepseek.review — DP-80-17 (tracker vs local ratio)

- claim: Local ratio (`uploadLength / completedLength`) is not the tracker-reported ratio.
  Three divergences: (1) session boundary — startup upload may be 0 after restart while tracker is
  cumulative; (2) denominator — aria2 counts selected files, tracker may count full torrent /
  overhead; (3) announce-snapshot lag and rejected events — tracker view lags or misses announces.
- manual_check: `RatioLedgerRow.LocalRatioLabel=true`; F16 UI shows "Local ratio: X.XX" with
  forward note; no tracker-ratio claim.
- decision: CONFIRMED. F16 forward note must remain in the UI.
